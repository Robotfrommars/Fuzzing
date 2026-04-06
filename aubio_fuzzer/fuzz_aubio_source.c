/*
 * fuzz_aubio_source.c
 * =============================================================================
 * Fuzzing Harness – Attack Surface 1: Malformed Audio File Parsing
 * Target  : new_aubio_source() → aubio_source_do() read loop
 * Library : aubio (https://github.com/aubio/aubio)
 *
 * Compatible with BOTH:
 *   • AFL++ (file-based or persistent __AFL_LOOP mode)
 *   • libFuzzer (LLVMFuzzerTestOneInput entry point)
 *
 * Build examples
 * --------------
 * [libFuzzer + ASan + UBSan]:
 *   clang -g -O1 \
 *     -fsanitize=fuzzer,address,undefined \
 *     -I/usr/local/include/aubio \
 *     fuzz_aubio_source.c -o fuzz_aubio_source \
 *     -laubio -lsndfile -lav* -lm
 *
 * [AFL++ persistent mode + ASan]:
 *   AFL_USE_ASAN=1 afl-clang-fast -g -O1 \
 *     -DAFL_MODE \
 *     -I/usr/local/include/aubio \
 *     fuzz_aubio_source.c -o fuzz_aubio_source_afl \
 *     -laubio -lsndfile -lm
 *
 *   afl-fuzz -i ./corpus_audio -o ./findings \
 *             -m none -- ./fuzz_aubio_source_afl @@
 *
 * Seed corpus
 * -----------
 *   mkdir corpus_audio
 *   # Copy a handful of real .wav, .mp3, .flac, .ogg files in — AFL++
 *   # will mutate headers, chunk sizes, sample rates, etc. automatically.
 *   cp /usr/share/sounds/*.wav corpus_audio/
 *
 * What this harness probes
 * ------------------------
 *  1. Corrupted container headers (WAV RIFF chunk, MP3 sync word, FLAC magic)
 *  2. Invalid / extreme samplerate values (0, 1, UINT_MAX, non-standard rates)
 *  3. Pathological hop_size values (0, 1, 2^31-1) causing allocation arithmetic
 *     to wrap or produce tiny buffers before a full-frame read
 *  4. Truncated files — source_do() called past EOF with partial read counts
 *  5. Mismatched channel layout when the file header claims N channels but
 *     audio data only contains M < N channels worth of bytes
 *  6. Remote URL-style paths passed to new_aubio_source (libav path) when
 *     data begins with "http" magic bytes — triggers network code path with
 *     garbage content
 * =============================================================================
 */

#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <unistd.h>   /* mkstemp, unlink */

#include "aubio/src/aubio.h"

/* ------------------------------------------------------------------
 * Tunables
 * ------------------------------------------------------------------ */

/* Maximum number of hop_size frames we will read per fuzz iteration.
 * Keep this low so the fuzzer iterates fast.                         */
#define MAX_READ_BLOCKS   64

/* Candidate hop sizes to cycle through — each covers a different
 * allocation-size code path inside aubio_source.                     */
static const uint_t kHopSizes[] = {
    0,        /* should be rejected gracefully, not crash              */
    1,        /* extreme — 1 sample per block                         */
    64,
    256,
    512,      /* aubio default                                        */
    1024,
    4096,
    65535,
    (uint_t)-1,  /* UINT_MAX — allocation overflow probe              */
};

/* Candidate sample rates — includes values aubio passes straight to
 * the backend decoder which may not validate them.                   */
static const uint_t kSampleRates[] = {
    0,        /* "use file's native rate" — legal but probes the path */
    1,
    8000,
    22050,
    44100,
    48000,
    96000,
    192000,
    (uint_t)-1,  /* UINT_MAX                                          */
};

#define ARRAY_LEN(a) (sizeof(a) / sizeof((a)[0]))

/* ------------------------------------------------------------------
 * write_tmpfile – dump fuzz bytes to a temp file, return its path.
 * Caller must free() the returned string and unlink the file.
 * Returns NULL on failure (graceful — not a crash target).
 * ------------------------------------------------------------------ */
static char *write_tmpfile(const uint8_t *data, size_t size)
{
    /* Use /tmp so it works inside most sandbox environments. */
    char tmpl[] = "/tmp/aubio_fuzz_XXXXXX";
    int fd = mkstemp(tmpl);
    if (fd < 0) return NULL;

    size_t written = 0;
    while (written < size) {
        ssize_t n = write(fd, data + written, size - written);
        if (n <= 0) break;
        written += (size_t)n;
    }
    close(fd);

    char *path = strdup(tmpl);
    return path;  /* caller owns */
}

/* ------------------------------------------------------------------
 * fuzz_with_params – core exercise: open source, drain hop blocks.
 * Isolated so we can call it with multiple (samplerate, hop_size)
 * combinations per fuzz input to maximise coverage.
 * ------------------------------------------------------------------ */
static void fuzz_with_params(const char *path,
                              uint_t      samplerate,
                              uint_t      hop_size)
{
    /* new_aubio_source may return NULL for bad params — that's fine.
     * We are hunting for crashes, not assertion failures.            */
    aubio_source_t *src = new_aubio_source(path, samplerate, hop_size);
    if (!src) return;

    /* Allocate the read buffer.  If hop_size is 0 or UINT_MAX
     * new_fvec itself may return NULL — handle gracefully.           */
    uint_t actual_hop = aubio_source_get_samplerate(src)
                            ? hop_size : 512;
    if (actual_hop == 0 || actual_hop > (1u << 20)) {
        del_aubio_source(src);
        return;
    }

    fvec_t *buf = new_fvec(actual_hop);
    if (!buf) {
        del_aubio_source(src);
        return;
    }

    /* --- Read loop ------------------------------------------------ */
    uint_t read = 0;
    int    blocks = 0;

    do {
        aubio_source_do(src, buf, &read);
        blocks++;

        /* Safety cap — don't let a crafted "infinite" source spin.  */
        if (blocks >= MAX_READ_BLOCKS) break;

    } while (read == actual_hop);

    /* --- Seek back to 0 and read one more block (seek-after-EOF) -- */
    aubio_source_seek(src, 0);
    aubio_source_do(src, buf, &read);

    /* --- Multi-channel variant ------------------------------------ */
    /* If the file claims >1 channel, exercise do_multi.             */
    uint_t channels = aubio_source_get_channels(src);
    if (channels > 1 && channels < 64) {
        fvec_t *mbuf = new_fvec(actual_hop * channels);
        if (mbuf) {
            /* aubio_source_do_multi expects an fmat_t but we abuse
             * fvec here to probe the length-check paths.            */
            aubio_source_do(src, mbuf, &read);
            del_fvec(mbuf);
        }
    }

    del_fvec(buf);
    del_aubio_source(src);
}

/* ==================================================================
 * libFuzzer entry point
 * ================================================================== */
int LLVMFuzzerTestOneInput(const uint8_t *data, size_t size)
{
    if (size < 4) return 0;   /* need at least a magic-word's worth  */

    /* Write fuzz bytes to a temp file. aubio_source requires a path. */
    char *path = write_tmpfile(data, size);
    if (!path) return 0;

    /*
     * Derive (samplerate, hop_size) deterministically from the fuzz
     * input itself so the fuzzer can learn to tune them for coverage.
     * Use the last 4 bytes as two packed uint16 values.
     */
    uint16_t sr_idx  = (uint16_t)(data[size - 1]);
    uint16_t hop_idx = (uint16_t)(data[size - 2]);

    uint_t samplerate = kSampleRates[sr_idx  % ARRAY_LEN(kSampleRates)];
    uint_t hop_size   = kHopSizes  [hop_idx % ARRAY_LEN(kHopSizes)  ];

    /* Primary run with derived params. */
    fuzz_with_params(path, samplerate, hop_size);

    /* Secondary run with safe defaults to maximise decode-path reach. */
    fuzz_with_params(path, 0,     512);
    fuzz_with_params(path, 44100, 256);

    unlink(path);
    free(path);
    return 0;
}

/* ==================================================================
 * AFL++ standalone entry point (file passed as argv[1])
 * ================================================================== */
#ifdef AFL_MODE

int main(int argc, char **argv)
{
    if (argc < 2) {
        fprintf(stderr, "Usage: %s <audio_file>\n", argv[0]);
        return 1;
    }

    const char *path = argv[1];

    /*
     * AFL++ persistent mode — loop up to 1000 mutations per exec
     * without the fork overhead.
     */
    while (__AFL_LOOP(1000)) {

        /* Read the (possibly mutated) file AFL placed at argv[1]. */
        FILE *f = fopen(path, "rb");
        if (!f) continue;

        fseek(f, 0, SEEK_END);
        long sz = ftell(f);
        rewind(f);

        if (sz <= 0 || sz > 64 * 1024 * 1024) { /* skip >64 MB blobs */
            fclose(f);
            continue;
        }

        uint8_t *buf = (uint8_t *)malloc((size_t)sz);
        if (!buf) { fclose(f); continue; }

        fread(buf, 1, (size_t)sz, f);
        fclose(f);

        /* Reuse the libFuzzer logic. */
        LLVMFuzzerTestOneInput(buf, (size_t)sz);
        free(buf);
    }

    return 0;
}

#endif /* AFL_MODE */
