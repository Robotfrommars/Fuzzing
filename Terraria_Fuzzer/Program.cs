using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Runtime.CompilerServices;
using SharpFuzz;
using Terraria;
using HarmonyLib;

// ============================================================
// Terraria .plr fuzzer
//
// Build:
//   dotnet build
//   (do NOT run sharpfuzz on anything)
//
// Manual test:
//   dotnet bin/Debug/net8.0/Terraria_Fuzzer.dll Corpus/t.plr
//
// AFL++ run — persistent mode via SharpFuzz forkserver (no instrumentation):
//   afl-fuzz -n -i Corpus -o findings \
//     -- dotnet bin/Debug/net8.0/Terraria_Fuzzer.dll
//
// SharpFuzz.Fuzzer.Run implements the AFL++ forkserver protocol so the
// .NET runtime starts once and loops — ~100-300x faster than per-exec mode.
// ============================================================

public class Fuzzer_Program
{
    private static MethodInfo? s_loadFromStream;
    private static Type?       s_pfdType;
    private static object?     s_fakeRand;

    public static void Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        Environment.SetEnvironmentVariable("HOME",          baseDir);
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", baseDir);
        Environment.SetEnvironmentVariable("AppData",       baseDir);
        Directory.CreateDirectory(Path.Combine(baseDir, "Terraria"));

        // All patches and state init happen ONCE before the loop
        var harmony = new Harmony("terraria.fuzzer");
        PatchCritical(harmony);

        try { InitializeTerrariaMinimal(); }
        catch (Exception ex) { Console.Error.WriteLine($"[Init Error] {ex}"); return; }

        s_pfdType = typeof(Player).Assembly.GetType("Terraria.IO.PlayerFileData");
        s_loadFromStream = typeof(Player).GetMethod(
            "LoadPlayerFromStream",
            BindingFlags.Public | BindingFlags.Static,
            null,
            new Type[] { s_pfdType!, typeof(byte[]), typeof(byte[]) },
            null);

        if (s_loadFromStream == null)
        {
            Console.Error.WriteLine("[Fatal] LoadPlayerFromStream not found");
            foreach (var m in typeof(Player).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (m.Name.Contains("Load"))
                    Console.Error.WriteLine($"  {m}");
            return;
        }
        Console.Error.WriteLine($"[OK] Target: {s_loadFromStream}");

        // Manual single-file test
        if (args.Length > 0 && File.Exists(args[0]))
        {
            Console.Error.WriteLine($"[Manual] {args[0]}");
            RunTarget(File.ReadAllBytes(args[0]));
            Console.Error.WriteLine("[Manual] Done — no crash");
            return;
        }

        // Fuzzer.Run implements the AFL++ forkserver + persistent loop.
        // The process starts once, handshakes with AFL++, then loops over
        // mutated inputs without restarting — fixing the 1-3 exec/sec problem.
        // No instrumentation needed; run with afl-fuzz -n (dumb/non-instrumented).
        Fuzzer.Run(stream =>
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            RunTarget(ms.ToArray());
        });
    }

    // -----------------------------------------------------------------------
    // Fuzz target — called in a tight loop by Fuzzer.Run
    // -----------------------------------------------------------------------
    static void RunTarget(byte[] data)
    {
        if (data.Length < 4) return;

        object pfd = RuntimeHelpers.GetUninitializedObject(s_pfdType!);
        SetField(pfd, "_path",        "fuzz.plr");
        SetField(pfd, "_isCloudSave", false);

        object?[] parameters = { pfd, data, (byte[]?)null };

        try
        {
            s_loadFromStream!.Invoke(null, parameters);
        }
        catch (TargetInvocationException tex)
        {
            var inner = tex.InnerException;
            // Benign parse failures — swallow
            if (inner is EndOfStreamException)     return;
            if (inner is IOException)              return;
            if (inner is FormatException)          return;
            if (inner is InvalidDataException)     return;
            if (inner is OverflowException)        return;
            if (inner is ArgumentException)        return;
            if (inner is DecoderFallbackException) return;
            // Real bugs — rethrow so AFL++ records the crash
            if (inner is OutOfMemoryException)     throw inner!;
            if (inner is NullReferenceException)   throw inner!;
            if (inner is IndexOutOfRangeException) throw inner!;
            if (inner is AccessViolationException) throw inner!;
        }
        catch { }
    }

    // -----------------------------------------------------------------------
    // Harmony patches
    // -----------------------------------------------------------------------
    static void PatchCritical(Harmony harmony)
    {
        PatchCtorAndCctor(harmony, typeof(Main),   "Main");
        PatchCtorAndCctor(harmony, typeof(Player), "Player");
        PatchCtorAndCctor(harmony, typeof(Item),   "Item");
        PatchCtorAndCctor(harmony, typeof(NPC),    "NPC");

        PatchTypeByName(harmony, "Terraria.IO.PlayerFileData",       "PlayerFileData");
        PatchTypeByName(harmony, "Terraria.Chest",                   "Chest");
        PatchTypeByName(harmony, "Terraria.Utilities.UnifiedRandom", "UnifiedRandom");
        PatchTypeByName(harmony, "Terraria.ModLoader.IO.TagCompound","TagCompound");

        PatchMethodByName(harmony, typeof(Item), "SetDefaults",
            new[] { typeof(int) }, nameof(SetDefaultsPrefix));
        PatchMethodByName(harmony, typeof(Item), "netDefaults",
            new[] { typeof(int) }, nameof(SetDefaultsPrefix));

        var randGetter = typeof(Main)
            .GetProperty("rand", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetGetMethod(nonPublic: true);
        if (randGetter != null)
        {
            harmony.Patch(randGetter, prefix: new HarmonyMethod(
                typeof(Fuzzer_Program).GetMethod(nameof(RandGetterPrefix))));
            Console.Error.WriteLine("[Patch] Suppressed Main.get_rand()");
        }
    }

    static void PatchCtorAndCctor(Harmony harmony, Type type, string label)
    {
        var ctor = type.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, Type.EmptyTypes, null);
        if (ctor != null)
        {
            harmony.Patch(ctor, prefix: new HarmonyMethod(
                typeof(Fuzzer_Program).GetMethod(nameof(Skip))));
            Console.Error.WriteLine($"[Patch] Suppressed {label}..ctor()");
        }
        var cctor = type.TypeInitializer;
        if (cctor != null)
        {
            harmony.Patch(cctor, prefix: new HarmonyMethod(
                typeof(Fuzzer_Program).GetMethod(nameof(Skip))));
            Console.Error.WriteLine($"[Patch] Suppressed {label}..cctor()");
        }
    }

    static void PatchTypeByName(Harmony harmony, string typeName, string label)
    {
        var type = typeof(Player).Assembly.GetType(typeName);
        if (type == null) { Console.Error.WriteLine($"[Warn] Not found: {typeName}"); return; }
        PatchCtorAndCctor(harmony, type, label);
    }

    static void PatchMethodByName(Harmony harmony, Type type, string name,
        Type[] paramTypes, string prefixName)
    {
        var method = type.GetMethod(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, paramTypes, null);
        if (method == null) { Console.Error.WriteLine($"[Warn] {type.Name}.{name} not found"); return; }
        harmony.Patch(method, prefix: new HarmonyMethod(
            typeof(Fuzzer_Program).GetMethod(prefixName)));
        Console.Error.WriteLine($"[Patch] Suppressed {type.Name}.{name}()");
    }

    public static bool Skip() => false;

    public static bool SetDefaultsPrefix(Item __instance, object[] __args)
    {
        if (__args?.Length > 0 && __args[0] is int t)
        {
            __instance.type  = t;
            __instance.netID = t;
        }
        return false;
    }

    public static bool RandGetterPrefix(ref object __result)
    {
        if (s_fakeRand == null)
        {
            var t = typeof(Player).Assembly.GetType("Terraria.Utilities.UnifiedRandom");
            s_fakeRand = RuntimeHelpers.GetUninitializedObject(t!);
        }
        __result = s_fakeRand!;
        return false;
    }

    // -----------------------------------------------------------------------
    // Minimal Terraria state
    // -----------------------------------------------------------------------
    static void InitializeTerrariaMinimal()
    {
        var flags    = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var mainType = typeof(Main);

        mainType.GetField("dedServ",   flags)?.SetValue(null, true);
        mainType.GetField("netMode",   flags)?.SetValue(null, 0);
        mainType.GetField("maxTilesX", flags)?.SetValue(null, 8400);
        mainType.GetField("maxTilesY", flags)?.SetValue(null, 2400);

        var players = new Player[256];
        for (int i = 0; i < players.Length; i++)
            players[i] = (Player)RuntimeHelpers.GetUninitializedObject(typeof(Player));
        mainType.GetField("player", flags)?.SetValue(null, players);

        mainType.GetField("npc", flags)?.SetValue(null, new NPC[201]);

        var projType = typeof(Player).Assembly.GetType("Terraria.Projectile");
        if (projType != null)
            mainType.GetField("projectile", flags)
                ?.SetValue(null, Array.CreateInstance(projType, 1000));

        var urType = typeof(Player).Assembly.GetType("Terraria.Utilities.UnifiedRandom");
        if (urType != null)
            mainType.GetField("rand", flags)
                ?.SetValue(null, RuntimeHelpers.GetUninitializedObject(urType));

        Console.Error.WriteLine("[Init] Minimal Terraria state ready");
    }

    static void SetField(object obj, string name, object? value)
    {
        obj.GetType()
           .GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.SetValue(obj, value);
    }
}
