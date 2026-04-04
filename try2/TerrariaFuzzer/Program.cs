using System;
using System.IO;
using System.Runtime.CompilerServices;
using SharpFuzz;

public class Fuzzer_Program
{
    // Main is kept empty so SharpFuzz's instrumentation probe in Main
    // doesn't fire before Fuzzer.Run maps the AFL++ shared memory region.
    public static void Main(string[] args) => Run(args);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        // Manual single-file test — run without AFL++
        if (args.Length > 0 && File.Exists(args[0]))
        {
            Console.Error.WriteLine($"[Manual] {args[0]}");
            FuzzTarget.Run(File.ReadAllBytes(args[0]));
            Console.Error.WriteLine("[Manual] Done — no crash");
            return;
        }

        // AFL++ persistent loop via SharpFuzz forkserver.
        // FuzzTarget.dll is instrumented — coverage edges come from there.
        // This file (TerrariaFuzzer.dll) is NOT instrumented.
        Fuzzer.Run(stream =>
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            FuzzTarget.Run(ms.ToArray());
        });
    }
}
