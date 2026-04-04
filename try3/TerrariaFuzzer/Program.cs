using System;
using System.IO;
using System.Runtime.CompilerServices;
using SharpFuzz;

public class Fuzzer_Program
{
    public static void Main(string[] args) => Run(args);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        // All Harmony patches and Terraria state setup happen here —
        // in the uninstrumented TerrariaFuzzer.dll, before Fuzzer.Run()
        // maps the AFL++ shared memory region.
        Initializer.Run();

        // Manual test — run BEFORE instrumenting FuzzTarget.dll
        if (args.Length > 0 && File.Exists(args[0]))
        {
            Console.Error.WriteLine($"[Manual] {args[0]}");
            FuzzTarget.Run(File.ReadAllBytes(args[0]));
            Console.Error.WriteLine("[Manual] Done — no crash");
            return;
        }

        // AFL++ persistent loop.
        // FuzzTarget.dll IS instrumented — coverage comes from FuzzTarget.Run()
        // calling into Player.LoadPlayerFromStream -> Deserialize.
        // TerrariaFuzzer.dll is NOT instrumented.
        Fuzzer.Run(stream =>
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            FuzzTarget.Run(ms.ToArray());
        });
    }
}
