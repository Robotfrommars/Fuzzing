/*
 * fuzz_aubio_notes.c  (fixed)
 * =============================================================================
 * Fuzzing Harness – Attack Surface 5: MIDI Notes State Machine Corruption
 *
 * FIX: Removed the deliberately mismatched output vector probes (out_short /
 * out_long).  Those were intentional stress tests but they triggered ASan
 * abort *inside the harness* on every single input, before AFL++ could
 * establish a baseline.  The mismatched-length probe is a valid test but must
 * be done without -fno-sanitize-recover=all, or in a separate dedicated
 * harness.  This version is clean for AFL++ persistent mode.
 *
 * Build:
 *   AFL_USE_ASAN=1 AFL_USE_UBSAN=1 \
 *   afl-clang-fast \
 *     -g -O1 -fno-omit-frame-pointer \
 *     -fsanitize=address,undefined,float-divide-by-zero \
 *     -fno-sanitize-recover=all \
 *     -DAFL_MODE \
 *     -I ./aubio/src \
 *     fuzz_aubio_notes.c -o fuzz_aubio_notes_afl \
 *     -L ./aubio/build_afl/src \
 *     -Wl,-rpath,$(pwd)/aubio/build_afl/src \
 *     -laubio -lm
 *
 * Run:
 *   ASAN_OPTIONS=abort_on_error=1:halt_on_error=1:detect_leaks=0:symbolize=0 \
 *   UBSAN_OPTIONS=halt_on_error=1:print_stacktrace=1 \
 *   AFL_SKIP_CPUFREQ=1 \
 *   afl-fuzz -i corpus_frames -o findings_notes -m none \
 *     -- ./fuzz_aubio_notes_afl
 * =============================================================================
 */

#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <math.h>

#include "aubio/src/aubio.h"

/* ------------------------------------------------------------------
 * Constants
 * ------------------------------------------------------------------ */
#define SAMPLERATE    44100u
#define BUF_SIZE      1024u
#define HOP_SIZE      512u
#define MAX_FRAMES    32

/* ------------------------------------------------------------------
 * fill_fvec_from_bytes
 *
 * Reinterpret raw fuzz bytes as IEEE 754 float32 samples directly —
 * NaN/Inf bit patterns flow through unchanged.  Pads with zeros if
 * the input is shorter than the vector.
 * ------------------------------------------------------------------ */
static void fill_fvec_from_bytes(fvec_t        *vec,
                                  const uint8_t *data,
                                  size_t         size,
                                  size_t        *offset)
{
    for (uint_t i = 0; i < vec->length; i++) {
        float sample = 0.0f;
        if (*offset + 4 <= size) {
            /* Direct bit reinterpretation — preserves NaN/Inf patterns. */
            memcpy(&sample, data + *offset, 4);
            *offset += 4;
        }
        fvec_set_sample(vec, sample, i);
    }
}

/* ------------------------------------------------------------------
 * run_notes
 *
 * Core exercise: create aubio_notes, feed MAX_FRAMES of audio from
 * the fuzz input, exercise parameter-mutation mid-stream.
 *
 * Key fixes vs original harness:
 *  - Only ONE output vector, correctly sized at 3 elements.
 *  - Guard hop_size before allocating fvec (0 or huge -> skip).
 *  - Check new_aubio_notes / new_fvec return values before use.
 *  - Removed out_short / out_long probes that caused immediate ASan
 *    abort on every input.
 * ------------------------------------------------------------------ */
static void run_notes(const uint8_t *data, size_t size,
                      uint_t buf_size, uint_t hop_size,
                      uint_t samplerate)
{
    /* Reject obviously bad sizes before passing them to aubio.
     * new_aubio_notes will also reject them, but guarding here
     * avoids feeding 0 into new_fvec which is undefined.         */
    if (hop_size == 0 || hop_size > (1u << 18)) return;
    if (buf_size == 0 || buf_size > (1u << 18)) return;
    if (samplerate == 0) samplerate = SAMPLERATE;

    aubio_notes_t *notes = new_aubio_notes("default",
                                            buf_size,
                                            hop_size,
                                            samplerate);
    if (!notes) return;

    /* Input audio frame — hop_size samples wide. */
    fvec_t *in = new_fvec(hop_size);
    if (!in) { del_aubio_notes(notes); return; }

    /*
     * Output MIDI vector — aubio_notes_do ALWAYS expects exactly 3:
     *   [0] = MIDI note number
     *   [1] = velocity
     *   [2] = duration
     * Using any other size causes an out-of-bounds write inside aubio.
     */
    fvec_t *out = new_fvec(3);
    if (!out) { del_fvec(in); del_aubio_notes(notes); return; }

    size_t offset = 0;

    for (int frame = 0; frame < MAX_FRAMES; frame++) {

        /* Fill input buffer from fuzz bytes (NaN/Inf flow through). */
        fill_fvec_from_bytes(in, data, size, &offset);

        /* Primary processing call. */
        aubio_notes_do(notes, in, out);

        /*
         * Probe: change silence threshold mid-stream.
         * Resets internal envelope state — combined with a corrupted
         * float frame this leaves NaN in the filter state.
         */
        if (frame == MAX_FRAMES / 4) {
            float silence_db = -10.0f - (float)(data[0 % size] % 190);
            aubio_notes_set_silence(notes, silence_db);
        }

        /*
         * Probe: change minimum inter-onset interval mid-stream.
         * Alters the note-on/note-off state machine timing while
         * audio is flowing.
         */
        if (frame == MAX_FRAMES / 2) {
            float minioi_ms = 1.0f + (float)(data[1 % size] % 200);
            aubio_notes_set_minioi_ms(notes, minioi_ms);
        }

        /*
         * Probe: silence frame immediately followed by full-scale.
         * Stresses onset detector hysteresis.
         */
        if (frame % 8 == 7) {
            fvec_zeros(in);
            aubio_notes_do(notes, in, out);

            for (uint_t s = 0; s < in->length; s++)
                fvec_set_sample(in, 1.0f, s);
            aubio_notes_do(notes, in, out);
        }

        /*
         * Read outputs into volatile locals so the compiler cannot
         * optimize the reads away — values stay visible in crash dumps.
         */
        volatile float note_out = fvec_get_sample(out, 0);
        volatile float vel_out  = fvec_get_sample(out, 1);
        volatile float dur_out  = fvec_get_sample(out, 2);
        (void)note_out; (void)vel_out; (void)dur_out;
    }

    del_fvec(out);
    del_fvec(in);
    del_aubio_notes(notes);
}

/* ==================================================================
 * libFuzzer entry point (also called by AFL++ main below)
 * ================================================================== */
int LLVMFuzzerTestOneInput(const uint8_t *data, size_t size)
{
    if (size < 2) return 0;

    /*
     * Derive hop_size and samplerate from first 2 bytes so AFL++ can
     * learn to tune them for deeper coverage.
     */
    static const uint_t kHops[]  = { 64, 128, 256, 512, 1024, 2048 };
    static const uint_t kRates[] = { 8000, 16000, 22050, 44100, 48000, 96000 };
    #define NHOPS  (sizeof(kHops) /sizeof(kHops[0]))
    #define NRATES (sizeof(kRates)/sizeof(kRates[0]))

    uint_t hop_size   = kHops [data[0] % NHOPS ];
    uint_t buf_size   = hop_size * 2;
    uint_t samplerate = kRates[data[1] % NRATES];

    /* Audio bytes start after the 2-byte param prefix. */
    const uint8_t *audio = data + 2;
    size_t         alen  = size - 2;

    run_notes(audio, alen, buf_size, hop_size, samplerate);

    /* Second pass with fixed defaults — always exercises the 1024/512
     * code path regardless of what the param bytes selected.          */
    run_notes(data, size, BUF_SIZE, HOP_SIZE, SAMPLERATE);

    return 0;
}

/* ==================================================================
 * AFL++ persistent mode entry point
 * ================================================================== */
#ifdef AFL_MODE

int main(int argc, char **argv)
{
    (void)argc; (void)argv;

    while (__AFL_LOOP(1000)) {

        uint8_t  tmp[4096];
        uint8_t *buf = NULL;
        size_t   cap = 0, len = 0, n;

        while ((n = fread(tmp, 1, sizeof(tmp), stdin)) > 0) {
            if (len + n > cap) {
                cap = (cap == 0) ? 8192 : cap * 2;
                if (len + n > cap) cap = len + n;
                buf = realloc(buf, cap);
                if (!buf) { len = 0; break; }
            }
            memcpy(buf + len, tmp, n);
            len += n;
        }

        if (buf && len >= 2)
            LLVMFuzzerTestOneInput(buf, len);

        free(buf);
        buf = NULL;
        cap = len = 0;
        clearerr(stdin);
    }

    return 0;
}

#endif /* AFL_MODE */
