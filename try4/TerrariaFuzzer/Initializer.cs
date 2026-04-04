// Initializer.cs — TerrariaFuzzer project (NOT instrumented)
// Contains all Harmony patching and Terraria state setup.
// Called from Program.cs before Fuzzer.Run().

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Terraria;

public static class Initializer
{
    private static object _fakeRand;

    public static void Run()
    {
        string baseDir = AppContext.BaseDirectory;
        Environment.SetEnvironmentVariable("HOME",          baseDir);
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", baseDir);
        Environment.SetEnvironmentVariable("AppData",       baseDir);
        Directory.CreateDirectory(Path.Combine(baseDir, "Terraria"));

        var harmony = new Harmony("terraria.fuzzer");
        ApplyPatches(harmony);
        InitTerrariaState();

        // Resolve LoadPlayerFromStream and set it on FuzzTarget
        FuzzTarget.PfdType = typeof(Player).Assembly
            .GetType("Terraria.IO.PlayerFileData");

        FuzzTarget.LoadMethod = typeof(Player).GetMethod(
            "LoadPlayerFromStream",
            BindingFlags.Public | BindingFlags.Static,
            null,
            new[] { FuzzTarget.PfdType, typeof(byte[]), typeof(byte[]) },
            null);

        if (FuzzTarget.LoadMethod == null)
            throw new Exception("[Initializer] LoadPlayerFromStream not found");

        Console.Error.WriteLine($"[Initializer] Ready: {FuzzTarget.LoadMethod}");
    }

    static void ApplyPatches(Harmony harmony)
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
            .GetProperty("rand",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?.GetGetMethod(nonPublic: true);
        if (randGetter != null)
        {
            harmony.Patch(randGetter, prefix: new HarmonyMethod(
                typeof(Initializer).GetMethod(nameof(RandGetterPrefix))));
            Console.Error.WriteLine("[Patch] Suppressed Main.get_rand()");
        }
        // Patch FuzzTarget's own cctor — it gets instrumented and crashes
        // before SHM is mapped if we don't suppress it
        var fuzzTargetType = typeof(FuzzTarget);
        var fuzzCctor = fuzzTargetType.TypeInitializer;
        if (fuzzCctor != null)
        {
            harmony.Patch(fuzzCctor, prefix: new HarmonyMethod(
                typeof(Initializer).GetMethod(nameof(Skip))));
            Console.Error.WriteLine("[Patch] Suppressed FuzzTarget..cctor()");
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
                typeof(Initializer).GetMethod(nameof(Skip))));
            Console.Error.WriteLine($"[Patch] Suppressed {label}..ctor()");
        }
        var cctor = type.TypeInitializer;
        if (cctor != null)
        {
            harmony.Patch(cctor, prefix: new HarmonyMethod(
                typeof(Initializer).GetMethod(nameof(Skip))));
            Console.Error.WriteLine($"[Patch] Suppressed {label}..cctor()");
        }
    }

    static void PatchTypeByName(Harmony harmony, string typeName, string label)
    {
        var type = typeof(Player).Assembly.GetType(typeName);
        if (type == null)
        {
            Console.Error.WriteLine($"[Warn] Type not found: {typeName}");
            return;
        }
        PatchCtorAndCctor(harmony, type, label);
    }

    static void PatchMethodByName(Harmony harmony, Type type, string name,
        Type[] paramTypes, string prefixName)
    {
        var method = type.GetMethod(name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            null, paramTypes, null);
        if (method == null)
        {
            Console.Error.WriteLine($"[Warn] {type.Name}.{name} not found");
            return;
        }
        harmony.Patch(method, prefix: new HarmonyMethod(
            typeof(Initializer).GetMethod(prefixName)));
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
        if (_fakeRand == null)
        {
            var t = typeof(Player).Assembly
                .GetType("Terraria.Utilities.UnifiedRandom");
            _fakeRand = RuntimeHelpers.GetUninitializedObject(t);
        }
        __result = _fakeRand;
        return false;
    }

    static void InitTerrariaState()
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

        var urType = typeof(Player).Assembly
            .GetType("Terraria.Utilities.UnifiedRandom");
        if (urType != null)
            mainType.GetField("rand", flags)
                ?.SetValue(null, RuntimeHelpers.GetUninitializedObject(urType));

        Console.Error.WriteLine("[Initializer] Terraria state ready");
    }
}
