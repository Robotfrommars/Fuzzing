// Target.cs — FuzzTarget project (gets instrumented by sharpfuzz)
// Two-phase approach:
// Phase 1: Parse the .plr format ourselves (instrumented — gives AFL++ coverage)
// Phase 2: Call real Player.LoadPlayerFromStream via the method set by Initializer
//          (not instrumented — but finds real Terraria crashes)
//
// This gives AFL++ real coverage guidance from Phase 1 to mutate inputs,
// while Phase 2 exercises the actual game code to find real bugs.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

public static class FuzzTarget
{
    // Set by Initializer before Fuzzer.Run()
    public static MethodInfo LoadMethod;
    public static Type       PfdType;


    public static void Run(byte[] data)
    {
        if (data == null || data.Length < 4) return;

        // Phase 1 — instrumented parse gives AFL++ coverage signal
        bool parseOk = TryParseFormat(data);

        // Phase 2 — real Terraria code, finds actual bugs
        // Only run if Phase 1 got through basic format validation
        // (avoids wasting time on obviously invalid inputs)
        if (parseOk && LoadMethod != null && PfdType != null)
            RunRealLoader(data);
    }

    // -----------------------------------------------------------------------
    // Phase 1 — instrumented BCL parser
    // AFL++ sees coverage through all these branches and mutates accordingly
    // -----------------------------------------------------------------------
    static bool TryParseFormat(byte[] data)
    {
        byte[] key = {
        0x68, 0x00, 0x33, 0x00, 0x79, 0x00, 0x5F, 0x00,
        0x67, 0x00, 0x55, 0x00, 0x79, 0x00, 0x5A, 0x00
        };
        try
        {
            using var aes    = Aes.Create();
            aes.Key          = key;
            aes.IV           = key;
            aes.Padding      = PaddingMode.None;
            aes.Mode         = CipherMode.CBC;
            using var ms     = new MemoryStream(data);
            using var crypto = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read);
            using var r      = new BinaryReader(crypto);

            int release = r.ReadInt32();
            if (release >= 135) { r.ReadUInt64(); r.ReadUInt32(); r.ReadUInt64(); }
            if (release > 279)  { r.ReadString(); return false; }

            r.ReadString(); // name

            if (release >= 10)
            {
                if (release >= 17) r.ReadByte();
                else if (r.ReadBoolean()) { }
            }

            if (release >= 138) r.ReadInt64();
            r.ReadInt32();
            if (release >= 82)  r.ReadByte();
            if (release >= 124) { r.ReadByte(); r.ReadByte(); }
            else if (release >= 83) r.ReadByte();
            if (release >= 119) r.ReadByte();
            if (release >= 107) r.ReadByte();

            if (release >= 1)
            {
                r.ReadInt32(); r.ReadInt32();
                r.ReadInt32(); r.ReadInt32();
            }

            if (release >= 224) r.ReadBoolean();
            if (release >= 270) r.ReadBoolean();
            if (release >= 272) r.ReadBoolean();
            if (release >= 273)
            {
                r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
                r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
            }
            if (release >= 128) r.ReadBoolean();
            if (release >= 109) r.ReadInt32();

            for (int i = 0; i < 7; i++) { r.ReadByte(); r.ReadByte(); r.ReadByte(); }

            int ac = release >= 81 ? 20 : release >= 47 ? 16 : 11;
            ReadItems(r, ac, release);
            if (release >= 47) ReadItems(r, release >= 81 ? 10 : 8, release);
            ReadItems(r, 58, release);
            if (release >= 58) { ReadItems(r, 5, release); ReadItems(r, 5, release); }
            ReadItems(r, 40, release);
            if (release >= 182) ReadItems(r, 40, release);
            if (release >= 198) ReadItems(r, 40, release);
            if (release >= 246) ReadItems(r, 40, release);

            if (release >= 117) r.ReadByte();

            int bc = release >= 74 ? 22 : 10;
            for (int i = 0; i < bc; i++)
            {
                if (release >= 46) { r.ReadInt32(); r.ReadInt32(); }
                else               { r.ReadByte();  r.ReadInt32(); }
            }

            while (true)
            {
                if (r.ReadInt32() == -1) break;
                r.ReadInt32();
                if (release >= 16)  r.ReadString();
                if (release >= 199) r.ReadInt32();
            }

            if (release >= 49)  r.ReadBoolean();
            if (release >= 182) for (int i = 0; i < 10; i++) r.ReadBoolean();
            if (release >= 102) r.ReadInt32();
            if (release >= 218) for (int i = 0; i < 4;  i++) r.ReadBoolean();
            if (release >= 200) for (int i = 0; i < 13; i++) r.ReadBoolean();
            if (release >= 210) r.ReadInt32();
            if (release >= 211) r.ReadBoolean();

            if (release >= 212) ReadDeathReason(r);
            if (release >= 220) ReadCreativePowers(r);

            if (release >= 256) r.ReadBoolean();
            if (release >= 260) { r.ReadBoolean(); r.ReadBoolean(); }
            if (release >= 261) r.ReadInt32();
            if (release >= 262)
                for (int i = 0; i < 3; i++)
                { ReadItems(r, 20, release); ReadItems(r, 10, release); }
            if (release >= 268) r.ReadByte();

            return true; // successfully parsed — pass to Phase 2
        }
        catch (Exception ex) when (IsBenign(ex)) { return false; }
    }

    static void ReadItems(BinaryReader r, int n, int v)
    {
        for (int i = 0; i < n; i++)
        {
            if (v >= 58) r.ReadInt32(); else r.ReadByte();
            if (v >= 58) r.ReadInt32(); else r.ReadByte();
            if (v >= 36) r.ReadByte();
            if (v >= 170) r.ReadBoolean();
        }
    }

    static void ReadDeathReason(BinaryReader r)
    {
        byte f = r.ReadByte();
        if ((f & 0x01) != 0) r.ReadInt16();
        if ((f & 0x02) != 0) r.ReadInt16();
        if ((f & 0x04) != 0) r.ReadInt16();
        if ((f & 0x08) != 0) r.ReadByte();
        if ((f & 0x10) != 0) r.ReadInt16();
        if ((f & 0x20) != 0)
        {
            r.Read7BitEncodedInt();
            r.Read7BitEncodedInt();
            int len = r.Read7BitEncodedInt();
            if (len > 0) r.ReadBytes(len);
        }
        if ((f & 0x40) != 0)
        {
            byte mode = r.ReadByte();
            r.ReadString();
            if (mode != 0) { int c = r.ReadByte(); for (int i = 0; i < c; i++) ReadNetworkText(r); }
        }
        if ((f & 0x80) != 0) r.ReadString();
    }

    static void ReadNetworkText(BinaryReader r)
    {
        byte mode = r.ReadByte();
        r.ReadString();
        if (mode != 0) { int c = r.ReadByte(); for (int i = 0; i < c; i++) ReadNetworkText(r); }
    }

    static void ReadCreativePowers(BinaryReader r)
    {
        while (r.ReadBoolean()) { r.ReadUInt16(); break; }
    }

    static bool IsBenign(Exception ex) =>
        ex is EndOfStreamException or IOException or FormatException
        or CryptographicException or InvalidDataException or OverflowException
        or ArgumentException;

    // -----------------------------------------------------------------------
    // Phase 2 — real Terraria LoadPlayerFromStream
    // -----------------------------------------------------------------------
    static void RunRealLoader(byte[] data)
    {
        try
        {
            object pfd = RuntimeHelpers.GetUninitializedObject(PfdType);
            SetField(pfd, "_path",        "fuzz.plr");
            SetField(pfd, "_isCloudSave", false);
            LoadMethod.Invoke(null, new object[] { pfd, data, (byte[])null });
        }
        catch (TargetInvocationException tex)
        {
            var inner = tex.InnerException;
            if (inner is EndOfStreamException)     return;
            if (inner is IOException)              return;
            if (inner is FormatException)          return;
            if (inner is InvalidDataException)     return;
            if (inner is OverflowException)        return;
            if (inner is ArgumentException)        return;
            // Interesting crashes — rethrow for AFL++
            if (inner is OutOfMemoryException)     throw inner;
            if (inner is NullReferenceException)   throw inner;
            if (inner is IndexOutOfRangeException) throw inner;
            if (inner is AccessViolationException) throw inner;
        }
        catch { }
    }

    static void SetField(object obj, string name, object value)
    {
        obj?.GetType()
           .GetField(name,
               BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.SetValue(obj, value);
    }
}
