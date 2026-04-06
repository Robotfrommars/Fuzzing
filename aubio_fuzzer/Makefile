# =============================================================================
# Makefile – aubio fuzzing harnesses
# Targets: fuzz_aubio_source, fuzz_aubio_notes (libFuzzer + AFL++ variants)
#
# Usage:
#   make libfuzzer          # build both libFuzzer binaries
#   make afl                # build both AFL++ binaries
#   make all                # build everything
#   make run_source         # quick libFuzzer smoke-test (30s)
#   make run_notes          # quick libFuzzer smoke-test (30s)
#   make corpus             # generate minimal seed corpora
#   make clean
# =============================================================================

AUBIO_INC   ?= /usr/local/include/aubio
AUBIO_LIB   ?= /usr/local/lib

CC_LF        = clang
CC_AFL       = afl-clang-fast

# Sanitizer flags shared by both modes
SAN_FLAGS    = -fsanitize=address,undefined,float-divide-by-zero \
               -fno-sanitize-recover=all

# Common compile flags
CFLAGS_COMMON = -g -O1 -I$(AUBIO_INC) -L$(AUBIO_LIB)
LIBS          = -laubio -lsndfile -lm

# ------------------------------------------------------------------
# libFuzzer targets
# ------------------------------------------------------------------
LFUZZ_FLAGS  = $(CFLAGS_COMMON) $(SAN_FLAGS) -fsanitize=fuzzer

fuzz_aubio_source: fuzz_aubio_source.c
	$(CC_LF) $(LFUZZ_FLAGS) $< -o $@ $(LIBS)

fuzz_aubio_notes: fuzz_aubio_notes.c
	$(CC_LF) $(LFUZZ_FLAGS) $< -o $@ $(LIBS)

libfuzzer: fuzz_aubio_source fuzz_aubio_notes

# ------------------------------------------------------------------
# AFL++ targets (persistent mode)
# ------------------------------------------------------------------
AFL_FLAGS    = $(CFLAGS_COMMON) $(SAN_FLAGS) -DAFL_MODE

fuzz_aubio_source_afl: fuzz_aubio_source.c
	AFL_USE_ASAN=1 AFL_USE_UBSAN=1 \
	$(CC_AFL) $(AFL_FLAGS) $< -o $@ $(LIBS)

fuzz_aubio_notes_afl: fuzz_aubio_notes.c
	AFL_USE_ASAN=1 AFL_USE_UBSAN=1 \
	$(CC_AFL) $(AFL_FLAGS) $< -o $@ $(LIBS)

afl: fuzz_aubio_source_afl fuzz_aubio_notes_afl

all: libfuzzer afl

# ------------------------------------------------------------------
# Seed corpus generation
# ------------------------------------------------------------------
corpus:
	mkdir -p corpus_audio corpus_frames
	# Source corpus: copy any available .wav files as seeds
	-find /usr/share/sounds /usr/share/audio \
	    -name "*.wav" -size -1M 2>/dev/null \
	    | head -20 | xargs -I{} cp {} corpus_audio/ 2>/dev/null || true
	# If no wavs found, generate a minimal WAV header seed
	python3 -c "\
import struct; \
hdr = b'RIFF' + struct.pack('<I',36) + b'WAVEfmt ' + \
      struct.pack('<IHHIIHH',16,1,1,44100,88200,2,16) + \
      b'data' + struct.pack('<I',0); \
open('corpus_audio/minimal.wav','wb').write(hdr)"
	# Notes corpus: sine wave float32 frames
	python3 -c "\
import struct, math; \
s=[math.sin(2*math.pi*440*i/44100) for i in range(514)]; \
open('corpus_frames/sine_512.raw','wb').write(struct.pack('<514f',*s))"
	# Notes corpus: silence
	python3 -c "\
open('corpus_frames/silence.raw','wb').write(b'\x00'*2058)"
	# Notes corpus: NaN frame
	python3 -c "\
open('corpus_frames/nan_frame.raw','wb').write(b'\x00\x00\xc0\x7f'*514)"
	@echo "Corpus ready: corpus_audio/ and corpus_frames/"

# ------------------------------------------------------------------
# Quick smoke-tests (30 seconds each, stop on first crash)
# ------------------------------------------------------------------
run_source: fuzz_aubio_source corpus
	./fuzz_aubio_source \
	    -max_total_time=30 \
	    -print_final_stats=1 \
	    -artifact_prefix=crash_source_ \
	    corpus_audio/

run_notes: fuzz_aubio_notes corpus
	./fuzz_aubio_notes \
	    -max_total_time=30 \
	    -print_final_stats=1 \
	    -artifact_prefix=crash_notes_ \
	    corpus_frames/

# Run AFL++ for Surface 1 (requires two terminals or tmux)
run_afl_source: fuzz_aubio_source_afl corpus
	mkdir -p findings_source
	afl-fuzz -i corpus_audio -o findings_source \
	         -m none -x audio_formats.dict \
	         -- ./fuzz_aubio_source_afl @@

# Run AFL++ for Surface 5
run_afl_notes: fuzz_aubio_notes_afl corpus
	mkdir -p findings_notes
	afl-fuzz -i corpus_frames -o findings_notes \
	         -m none \
	         -- ./fuzz_aubio_notes_afl

clean:
	rm -f fuzz_aubio_source fuzz_aubio_notes \
	      fuzz_aubio_source_afl fuzz_aubio_notes_afl
	rm -rf corpus_audio corpus_frames findings_source findings_notes

.PHONY: all libfuzzer afl corpus run_source run_notes \
        run_afl_source run_afl_notes clean
