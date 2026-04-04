
import argparse
import hashlib
import os
import random
import re
import shutil
import struct
import subprocess
import sys
import time
from concurrent.futures import ProcessPoolExecutor, as_completed
from dataclasses import dataclass, field
from pathlib import Path
from typing import Optional


# ---------------------------------------------------------------------------
# .wld format constants (verified against Terraria 1.4 source / community docs)
# ---------------------------------------------------------------------------

WLD_MAGIC = b"relogic"

# Byte offsets in the top-level file header (before section[0])
OFF_VERSION        = 0       # int32  – file format version
OFF_MAGIC          = 4       # 7 bytes
OFF_FILETYPE       = 11      # byte   – 2 = world
OFF_REVISION       = 12      # uint32
OFF_FAVORITES      = 16      # uint64
OFF_NUM_SECTIONS   = 24      # int16  – number of section-offset entries
OFF_SECTIONS_START = 26      # int32[num_sections] – file offsets for each section

# Within header section (section[0]):
#   .NET 7-bit-encoded string (world name)
#   .NET 7-bit-encoded string (seed)
#   int64  generator version
#   16 bytes GUID
#   int32  world id
#   int32[4] bounds (left, right, top, bottom)  ← in pixels (tile * 16)
#   int32  height (tile rows)
#   int32  width  (tile cols)
#   int32  game_mode   (0=Normal 1=Expert 2=Master 3=Journey)
#   bool   drunkWorld
#   bool   ftw
# ... many more fields follow

# .NET exception patterns that indicate a managed crash
EXCEPTION_PATTERNS = re.compile(
    r"Unhandled Exception|NullReferenceException|IndexOutOfRangeException"
    r"|ArgumentOutOfRangeException|OverflowException|StackOverflowException"
    r"|InvalidOperationException|ObjectDisposedException|DivideByZeroException"
    r"|AccessViolationException|OutOfMemoryException|System\.Exception",
    re.IGNORECASE,
)

# Exit codes that always mean crash regardless of stderr
CRASH_EXIT_CODES = {
    139,   # SIGSEGV
    134,   # SIGABRT
    137,   # SIGKILL from OOM killer
    -11,   # Python's representation of SIGSEGV
    -6,    # SIGABRT
    0xC0000005,  # Windows AV
}


# ---------------------------------------------------------------------------
# WLD parser — extracts just enough structure to enable targeted mutation
# ---------------------------------------------------------------------------

@dataclass
class WldLayout:
    """Parsed structural metadata from a .wld file."""
    version: int = 0
    num_sections: int = 0
    # File offsets of the num_sections int32 values in the section pointer table
    sections_table_offset: int = 0
    # Resolved section start positions [section_index] → file_offset
    sections: list = field(default_factory=list)
    # Offset of world width field inside header section
    width_offset: int = 0
    height_offset: int = 0
    game_mode_offset: int = 0
    # Tile section bounds (largest section, good for random corruption)
    tile_section_start: int = 0
    tile_section_end: int = 0
    valid: bool = False


def parse_wld(data: bytes) -> WldLayout:
    """
    Parse a .wld byte buffer and return structural offsets.
    Never raises — returns WldLayout(valid=False) on any parse error.
    """
    layout = WldLayout()
    try:
        if len(data) < 30:
            return layout
        if data[OFF_MAGIC: OFF_MAGIC + 7] != WLD_MAGIC:
            return layout

        layout.version = struct.unpack_from("<i", data, OFF_VERSION)[0]
        layout.num_sections = struct.unpack_from("<h", data, OFF_NUM_SECTIONS)[0]

        if layout.num_sections < 2 or layout.num_sections > 20:
            return layout

        layout.sections_table_offset = OFF_SECTIONS_START

        sections = []
        off = OFF_SECTIONS_START
        for _ in range(layout.num_sections):
            if off + 4 > len(data):
                return layout
            sec_off = struct.unpack_from("<i", data, off)[0]
            sections.append(sec_off)
            off += 4
        layout.sections = sections

        # ---- parse header section (sections[0]) for field offsets ----
        hdr = sections[0]
        if hdr >= len(data):
            return layout

        cur = hdr

        # skip world name (.NET length-prefixed UTF-8)
        name_len = data[cur]; cur += 1
        cur += name_len
        # skip seed
        seed_len = data[cur]; cur += 1
        cur += seed_len
        # skip generator version (int64)
        cur += 8
        # skip GUID (16 bytes)
        cur += 16
        # skip world id (int32)
        cur += 4
        # skip bounds int32 × 4
        cur += 16

        # height then width (int32 each)
        layout.height_offset = cur
        cur += 4
        layout.width_offset = cur
        cur += 4
        layout.game_mode_offset = cur

        # tile section = sections[1] .. sections[2]-1  (biggest chunk by far)
        if len(sections) >= 3:
            layout.tile_section_start = sections[1]
            layout.tile_section_end   = sections[2]

        layout.valid = True
    except Exception:
        pass

    return layout


# ---------------------------------------------------------------------------
# Mutation engine
# ---------------------------------------------------------------------------

STRATEGIES = [
    "SECTION_OFFSET_CORRUPT",
    "HEADER_FIELD_FLIP",
    "WORLD_SIZE_CORRUPT",
    "TILE_BLOCK_CORRUPT",
    "CHEST_CORRUPT",
    "SIGN_CORRUPT",
    "NPC_CORRUPT",
    "TRUNCATE",
    "EXTEND",
    "RANDOM_BYTE",
]

# Weight towards structure-aware strategies
WEIGHTS = [15, 12, 12, 20, 8, 6, 6, 8, 5, 8]


def _rand_int32() -> int:
    return random.choice([
        0, 1, -1,
        0x7FFFFFFF, -0x80000000,
        random.randint(-0x80000000, 0x7FFFFFFF),
    ])


def mutate(seed_data: bytes, layout: WldLayout, strategy: Optional[str] = None) -> bytes:
    """
    Return a mutated copy of seed_data using the given strategy
    (or a randomly chosen one if strategy is None).
    Falls back to RANDOM_BYTE if the chosen strategy cannot apply.
    """
    data = bytearray(seed_data)
    n = len(data)

    if strategy is None:
        strategy = random.choices(STRATEGIES, weights=WEIGHTS, k=1)[0]

    try:
        if strategy == "SECTION_OFFSET_CORRUPT" and layout.valid and layout.num_sections > 0:
            # Overwrite one entry in the section-pointer table with a garbage offset
            idx = random.randint(0, layout.num_sections - 1)
            tbl_off = layout.sections_table_offset + idx * 4
            new_val = _rand_int32()
            struct.pack_into("<i", data, tbl_off, new_val)

        elif strategy == "HEADER_FIELD_FLIP" and layout.valid and layout.game_mode_offset > 0:
            # Bit-flip a byte inside the parsed header region
            region_start = layout.sections[0]
            region_end   = min(layout.sections[1], n) if len(layout.sections) > 1 else n
            if region_end > region_start:
                idx = random.randint(region_start, region_end - 1)
                data[idx] ^= (1 << random.randint(0, 7))

        elif strategy == "WORLD_SIZE_CORRUPT" and layout.valid and layout.width_offset > 0:
            # Clobber width or height with an extreme value
            target = random.choice([layout.width_offset, layout.height_offset])
            if target + 4 <= n:
                struct.pack_into("<i", data, target, _rand_int32())

        elif strategy == "TILE_BLOCK_CORRUPT" and layout.valid and layout.tile_section_end > layout.tile_section_start:
            # Corrupt a random run of bytes inside the tile data blob
            ts = layout.tile_section_start
            te = min(layout.tile_section_end, n)
            if te > ts:
                run = random.randint(1, min(256, te - ts))
                start = random.randint(ts, te - run)
                for i in range(run):
                    data[start + i] = random.randint(0, 255)

        elif strategy == "CHEST_CORRUPT" and layout.valid and len(layout.sections) >= 4:
            # sections[3] = chests section (per community docs)
            sec_start = layout.sections[3]
            sec_end   = layout.sections[4] if len(layout.sections) > 4 else n
            sec_end   = min(sec_end, n)
            if sec_end > sec_start:
                run = random.randint(1, min(64, sec_end - sec_start))
                start = random.randint(sec_start, sec_end - run)
                for i in range(run):
                    data[start + i] = random.randint(0, 255)

        elif strategy == "SIGN_CORRUPT" and layout.valid and len(layout.sections) >= 5:
            sec_start = layout.sections[4]
            sec_end   = layout.sections[5] if len(layout.sections) > 5 else n
            sec_end   = min(sec_end, n)
            if sec_end > sec_start:
                run = random.randint(1, min(64, sec_end - sec_start))
                start = random.randint(sec_start, sec_end - run)
                for i in range(run):
                    data[start + i] = random.randint(0, 255)

        elif strategy == "NPC_CORRUPT" and layout.valid and len(layout.sections) >= 6:
            sec_start = layout.sections[5]
            sec_end   = layout.sections[6] if len(layout.sections) > 6 else n
            sec_end   = min(sec_end, n)
            if sec_end > sec_start:
                run = random.randint(1, min(64, sec_end - sec_start))
                start = random.randint(sec_start, sec_end - run)
                for i in range(run):
                    data[start + i] = random.randint(0, 255)

        elif strategy == "TRUNCATE":
            cut = random.randint(n // 4, n - 1)
            data = data[:cut]

        elif strategy == "EXTEND":
            extra = random.randint(1, 4096)
            data.extend(random.getrandbits(8) for _ in range(extra))

        else:
            # RANDOM_BYTE — always applicable
            num = max(1, n // 200)
            for _ in range(num):
                data[random.randint(0, n - 1)] = random.randint(0, 255)

    except Exception:
        # Fallback: at least flip one byte
        if n > 0:
            data[random.randint(0, n - 1)] = random.randint(0, 255)

    return bytes(data)


# ---------------------------------------------------------------------------
# Crash oracle
# ---------------------------------------------------------------------------

def is_crash(returncode: int, stderr_text: str) -> bool:
    """
    Decide whether a server run counts as a crash.

    Rules:
      1. Certain exit codes are always crashes.
      2. Any .NET exception pattern in stderr is a crash.
      3. Everything else (including timeout-killed runs) is NOT a crash.
    """
    if returncode in CRASH_EXIT_CODES:
        return True
    if returncode < 0 and returncode != -15:   # -15 = SIGTERM (we sent it)
        return True
    if EXCEPTION_PATTERNS.search(stderr_text):
        return True
    return False


def crash_signature(stderr_text: str, returncode: int) -> str:
    """
    Stable 8-char hash that groups identical-root-cause crashes together.
    Uses the first matching exception line (most unique part of the trace),
    falling back to the exit code.
    """
    match = EXCEPTION_PATTERNS.search(stderr_text)
    if match:
        # Take the line containing the match — it's the most stable identifier
        for line in stderr_text.splitlines():
            if EXCEPTION_PATTERNS.search(line):
                key = line.strip()[:200]
                break
        else:
            key = match.group(0)
    else:
        key = f"exit_{returncode}"
    return hashlib.md5(key.encode(errors="replace")).hexdigest()[:8]


# ---------------------------------------------------------------------------
# Worker (runs in a subprocess pool — must be a top-level function)
# ---------------------------------------------------------------------------

def _worker_run(args_tuple):
    """
    Execute one fuzz iteration. Designed to run inside ProcessPoolExecutor.
    Returns (strategy, fuzzed_path, crashed, returncode, stderr_text, elapsed)
    """
    server_cmd, world_path, timeout, iteration, strategy = args_tuple

    t0 = time.monotonic()
    try:
        proc = subprocess.Popen(
            server_cmd + ["-world", world_path],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
        )
        try:
            stdout, stderr = proc.communicate(timeout=timeout)
            returncode = proc.returncode
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.communicate()
            # Timeout means server ran fine — NOT a crash
            return (strategy, world_path, False, 0, "", time.monotonic() - t0)

        stderr_text = stderr.decode(errors="replace")
        crashed = is_crash(returncode, stderr_text)
        return (strategy, world_path, crashed, returncode, stderr_text, time.monotonic() - t0)

    except FileNotFoundError as e:
        return (strategy, world_path, False, -1, f"Server not found: {e}", time.monotonic() - t0)
    except Exception as e:
        return (strategy, world_path, False, -1, str(e), time.monotonic() - t0)


# ---------------------------------------------------------------------------
# Statistics tracker
# ---------------------------------------------------------------------------

@dataclass
class Stats:
    iterations: int = 0
    crashes: int = 0
    unique_crashes: int = 0
    start_time: float = field(default_factory=time.monotonic)
    strategy_counts: dict = field(default_factory=dict)
    strategy_crashes: dict = field(default_factory=dict)

    def record(self, strategy: str, crashed: bool, new_unique: bool):
        self.iterations += 1
        self.strategy_counts[strategy] = self.strategy_counts.get(strategy, 0) + 1
        if crashed:
            self.crashes += 1
            self.strategy_crashes[strategy] = self.strategy_crashes.get(strategy, 0) + 1
        if new_unique:
            self.unique_crashes += 1

    def report(self):
        elapsed = time.monotonic() - self.start_time
        rate = self.iterations / elapsed if elapsed > 0 else 0
        print(f"\n{'='*60}")
        print(f"  Iterations : {self.iterations}  ({rate:.1f}/s)")
        print(f"  Crashes    : {self.crashes}  (unique: {self.unique_crashes})")
        print(f"  Elapsed    : {elapsed:.0f}s")
        print(f"  Strategy breakdown:")
        for strat in STRATEGIES:
            cnt = self.strategy_counts.get(strat, 0)
            crsh = self.strategy_crashes.get(strat, 0)
            if cnt:
                rate_s = crsh / cnt * 100
                print(f"    {strat:<30s} {cnt:>6} runs  {crsh:>4} crashes  ({rate_s:.1f}%)")
        print(f"{'='*60}\n")


# ---------------------------------------------------------------------------
# Main fuzzer loop
# ---------------------------------------------------------------------------

def build_server_cmd(server_path: str, runner: str) -> list:
    """
    Build the command list to invoke TerrariaServer.
      runner=auto  → try mono on Linux, bare exe on Windows
      runner=wine  → wine TerrariaServer.exe
      runner=mono  → mono TerrariaServer.exe
      runner=native→ TerrariaServer.exe directly
    """
    if runner == "auto":
        if sys.platform == "win32":
            runner = "native"
        else:
            # Prefer mono over wine for .NET assemblies
            runner = "mono" if shutil.which("mono") else "wine"

    if runner == "native":
        return [server_path]
    elif runner == "mono":
        return ["mono", server_path]
    elif runner == "wine":
        return ["wine", server_path]
    else:
        return [runner, server_path]


def fuzz(
    server_path: str,
    seed_dir: str,
    output_dir: str,
    runner: str,
    timeout: int,
    workers: int,
    max_iterations: int,
    report_every: int,
):
    fuzz_dir   = os.path.join(output_dir, "fuzzed")
    crash_dir  = os.path.join(output_dir, "crashes")
    log_dir    = os.path.join(output_dir, "logs")
    for d in (fuzz_dir, crash_dir, log_dir):
        os.makedirs(d, exist_ok=True)

    seeds = [
        os.path.join(seed_dir, f)
        for f in os.listdir(seed_dir)
        if f.endswith(".wld")
    ]
    if not seeds:
        print(f"[!] No .wld seed files found in {seed_dir}")
        sys.exit(1)

    print(f"[+] Seeds       : {len(seeds)}")
    print(f"[+] Server      : {server_path}")
    print(f"[+] Runner      : {runner}")
    print(f"[+] Workers     : {workers}")
    print(f"[+] Timeout     : {timeout}s")
    print(f"[+] Output      : {output_dir}")
    print()

    server_cmd = build_server_cmd(server_path, runner)

    # Pre-parse seed layouts (done once, re-used every iteration)
    seed_layouts = {}
    for s in seeds:
        with open(s, "rb") as f:
            raw = f.read()
        seed_layouts[s] = (raw, parse_wld(raw))
        layout = seed_layouts[s][1]
        print(f"[+] Parsed {os.path.basename(s)}: valid={layout.valid}  "
              f"sections={layout.num_sections}  "
              f"tile_section={layout.tile_section_start}-{layout.tile_section_end}")

    seen_sigs: set = set()
    stats = Stats()

    # We'll batch up `workers` jobs at a time
    with ProcessPoolExecutor(max_workers=workers) as pool:
        iteration = 0
        while max_iterations == 0 or iteration < max_iterations:
            # Build a batch of mutations
            batch = []
            for w in range(workers):
                seed_path = random.choice(seeds)
                raw_data, layout = seed_layouts[seed_path]
                strategy = random.choices(STRATEGIES, weights=WEIGHTS, k=1)[0]

                fuzzed_bytes = mutate(raw_data, layout, strategy)
                fuzzed_name  = f"fuzzed_{iteration + w}.wld"
                fuzzed_path  = os.path.join(fuzz_dir, fuzzed_name)
                with open(fuzzed_path, "wb") as f:
                    f.write(fuzzed_bytes)

                batch.append((server_cmd, fuzzed_path, timeout, iteration + w, strategy))

            # Run the batch in parallel
            futures = [pool.submit(_worker_run, job) for job in batch]
            for future in as_completed(futures):
                try:
                    strategy, world_path, crashed, returncode, stderr_text, elapsed = future.result()
                except Exception as e:
                    print(f"[!] Worker error: {e}")
                    continue

                is_new_unique = False
                if crashed:
                    sig = crash_signature(stderr_text, returncode)
                    is_new_unique = sig not in seen_sigs
                    if is_new_unique:
                        seen_sigs.add(sig)
                        # Save the crashing world and its log
                        dest_wld = os.path.join(crash_dir, f"crash_{sig}.wld")
                        dest_log = os.path.join(log_dir,   f"crash_{sig}.log")
                        shutil.copy(world_path, dest_wld)
                        with open(dest_log, "w") as lf:
                            lf.write(f"Strategy : {strategy}\n")
                            lf.write(f"Returncode: {returncode}\n")
                            lf.write(f"Elapsed  : {elapsed:.2f}s\n")
                            lf.write(f"World    : {world_path}\n\n")
                            lf.write(stderr_text)
                        print(f"[★] NEW CRASH  sig={sig}  strategy={strategy}  "
                              f"rc={returncode}  saved to {dest_wld}")
                    else:
                        print(f"[!] Crash (dup sig={sig})  strategy={strategy}  rc={returncode}")

                stats.record(strategy, crashed, is_new_unique)

                # Clean up fuzzed file unless it was a unique crash (already saved)
                if os.path.exists(world_path):
                    os.remove(world_path)

            iteration += workers
            if iteration % report_every < workers:
                stats.report()


# ---------------------------------------------------------------------------
# CLI
# ---------------------------------------------------------------------------

def main():
    parser = argparse.ArgumentParser(
        description="Structure-aware fuzzer for TerrariaServer .wld world files"
    )
    parser.add_argument(
        "--server",
        default=r"C:\Program Files (x86)\Steam\steamapps\common\Terraria\TerrariaServer.exe",
        help="Path to TerrariaServer.exe",
    )
    parser.add_argument(
        "--seeds",
        default="seed_worlds",
        help="Directory containing .wld seed files (default: seed_worlds/)",
    )
    parser.add_argument(
        "--output",
        default="fuzz_out",
        help="Output directory (crashes/, logs/, fuzzed/ created inside)",
    )
    parser.add_argument(
        "--runner",
        default="auto",
        choices=["auto", "mono", "wine", "native"],
        help="How to invoke the server binary (default: auto-detect)",
    )
    parser.add_argument(
        "--timeout",
        type=int,
        default=20,
        help="Seconds to wait before killing a server instance (default: 20). "
             "Timeouts are NOT counted as crashes.",
    )
    parser.add_argument(
        "--workers",
        type=int,
        default=max(1, (os.cpu_count() or 2) - 1),
        help="Parallel worker processes (default: cpu_count - 1)",
    )
    parser.add_argument(
        "--iterations",
        type=int,
        default=0,
        help="Max iterations before stopping; 0 = run forever (default: 0)",
    )
    parser.add_argument(
        "--report-every",
        type=int,
        default=50,
        help="Print a stats report every N iterations (default: 50)",
    )
    parser.add_argument(
        "--strategy",
        choices=STRATEGIES + ["RANDOM"],
        default="RANDOM",
        help="Force a single mutation strategy; RANDOM picks weighted-randomly each time",
    )

    args = parser.parse_args()

    if not os.path.isfile(args.server):
        print(f"[!] Server binary not found: {args.server}")
        print(    "    Set --server to the correct path.")
        sys.exit(1)

    if not os.path.isdir(args.seeds):
        print(f"[!] Seed directory not found: {args.seeds}")
        print( "    Create it and drop .wld world files inside.")
        sys.exit(1)

    fuzz(
        server_path    = args.server,
        seed_dir       = args.seeds,
        output_dir     = args.output,
        runner         = args.runner,
        timeout        = args.timeout,
        workers        = args.workers,
        max_iterations = args.iterations,
        report_every   = args.report_every,
    )


if __name__ == "__main__":
    main()
