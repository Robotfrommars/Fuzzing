// PlayerParser.cs — FuzzTarget project
// Zero Terraria dependencies. Zero static initializers.
// Only BCL types: System.IO, System.Security.Cryptography.
// This is the ONLY file that gets instrumented by sharpfuzz.

using System;
using System.IO;
using System.Security.Cryptography;

public static class FuzzTarget
{
    // Pre-computed bytes of new UnicodeEncoding().GetBytes("h3y_gUyZ")
    // Hardcoded to avoid a static initializer that would crash under instrumentation
    private static readonly byte[] KEY = {
        0x68, 0x00, 0x33, 0x00, 0x79, 0x00, 0x5F, 0x00,
        0x67, 0x00, 0x55, 0x00, 0x79, 0x00, 0x5A, 0x00
    };

    public static void Run(byte[] data)
    {
        if (data == null || data.Length < 4) return;
        try
        {
            using var aes    = Aes.Create();
            aes.Key          = KEY;
            aes.IV           = KEY;
            aes.Padding      = PaddingMode.None;
            aes.Mode         = CipherMode.CBC;

            using var ms     = new MemoryStream(data);
            using var crypto = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read);
            using var r      = new BinaryReader(crypto);

            Parse(r);
        }
        catch (Exception ex) when (IsBenign(ex)) { }
    }

    static bool IsBenign(Exception ex) =>
        ex is EndOfStreamException
        or IOException
        or FormatException
        or CryptographicException
        or InvalidDataException
        or OverflowException
        or ArgumentException;

    static void Parse(BinaryReader r)
    {
        int release = r.ReadInt32();

        // FileMetadata — 20 bytes (release >= 135)
        if (release >= 135)
        {
            r.ReadUInt64(); // magic + file type
            r.ReadUInt32(); // revision
            r.ReadUInt64(); // flags
        }

        // Future version — name only
        if (release > 279) { r.ReadString(); return; }

        // name
        r.ReadString();

        // difficulty
        if (release >= 10)
        {
            if (release >= 17) r.ReadByte();
            else if (r.ReadBoolean()) { }
        }

        // play time
        if (release >= 138) r.ReadInt64();

        // hair + dye
        r.ReadInt32();
        if (release >= 82) r.ReadByte();

        // accessory visibility flags
        if (release >= 124) { r.ReadByte(); r.ReadByte(); }
        else if (release >= 83) r.ReadByte();

        if (release >= 119) r.ReadByte(); // hideMisc
        if (release >= 107) r.ReadByte(); // skinVariant

        // stats
        if (release >= 1)
        {
            r.ReadInt32(); r.ReadInt32(); // statLife, statLifeMax
            r.ReadInt32(); r.ReadInt32(); // statMana, statManaMax
        }

        if (release >= 224) r.ReadBoolean(); // extraAccessory
        if (release >= 270) r.ReadBoolean(); // unlockedBiomeTorches
        if (release >= 272) r.ReadBoolean(); // ateArtisanBread
        if (release >= 273)
        {
            r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
            r.ReadBoolean(); r.ReadBoolean(); r.ReadBoolean();
        }
        if (release >= 128) r.ReadBoolean(); // downedDD2
        if (release >= 109) r.ReadInt32();   // taxMoney

        // colors — 7 x RGB
        for (int i = 0; i < 7; i++) { r.ReadByte(); r.ReadByte(); r.ReadByte(); }

        // equipment slots
        int armorCount = release >= 81 ? 20 : release >= 47 ? 16 : 11;
        ReadItems(r, armorCount, release);
        if (release >= 47) ReadItems(r, release >= 81 ? 10 : 8, release);
        ReadItems(r, 58, release); // inventory
        if (release >= 58) { ReadItems(r, 5, release); ReadItems(r, 5, release); }

        // banks
        ReadItems(r, 40, release);
        if (release >= 182) ReadItems(r, 40, release);
        if (release >= 198) ReadItems(r, 40, release);
        if (release >= 246) ReadItems(r, 40, release);

        if (release >= 117) r.ReadByte(); // voidVaultInfo

        // buffs
        int buffCount = release >= 74 ? 22 : 10;
        for (int i = 0; i < buffCount; i++)
        {
            if (release >= 46) { r.ReadInt32(); r.ReadInt32(); }
            else               { r.ReadByte();  r.ReadInt32(); }
        }

        // spawnpoints — variable length list terminated by x == -1
        while (true)
        {
            if (r.ReadInt32() == -1) break;
            r.ReadInt32();
            if (release >= 16)  r.ReadString();
            if (release >= 199) r.ReadInt32();
        }

        if (release >= 49)  r.ReadBoolean();
        if (release >= 182) for (int i = 0; i < 10; i++) r.ReadBoolean();
        if (release >= 102) r.ReadInt32();   // anglerQuestsFinished
        if (release >= 218) for (int i = 0; i < 4;  i++) r.ReadBoolean();
        if (release >= 200) for (int i = 0; i < 13; i++) r.ReadBoolean();
        if (release >= 210) r.ReadInt32();   // bartenderQuestLog
        if (release >= 211) r.ReadBoolean(); // dead

        // death reason
        if (release >= 212) ReadDeathReason(r);

        // journey mode powers
        if (release >= 220) ReadCreativePowers(r);

        if (release >= 256) r.ReadBoolean(); // isPolyglot
        if (release >= 260) { r.ReadBoolean(); r.ReadBoolean(); }
        if (release >= 261) r.ReadInt32();   // golferScore

        // equipment loadouts
        if (release >= 262)
            for (int i = 0; i < 3; i++)
            {
                ReadItems(r, 20, release); // armor
                ReadItems(r, 10, release); // dye
            }

        if (release >= 268) r.ReadByte(); // currentLoadoutIndex
    }

    static void ReadItems(BinaryReader r, int count, int release)
    {
        for (int i = 0; i < count; i++)
        {
            if (release >= 58) r.ReadInt32(); else r.ReadByte(); // type
            if (release >= 58) r.ReadInt32(); else r.ReadByte(); // stack
            if (release >= 36) r.ReadByte();                     // prefix
            if (release >= 170) r.ReadBoolean();                 // favorited
        }
    }

    static void ReadDeathReason(BinaryReader r)
    {
        byte flags = r.ReadByte();
        if ((flags & 0x01) != 0) r.ReadInt16(); // sourcePlayerIndex
        if ((flags & 0x02) != 0) r.ReadInt16(); // sourceNPCIndex
        if ((flags & 0x04) != 0) r.ReadInt16(); // sourceProjectileLocalIndex
        if ((flags & 0x08) != 0) r.ReadByte();  // sourceOtherIndex
        if ((flags & 0x10) != 0) r.ReadInt16(); // sourceProjectileType
        if ((flags & 0x20) != 0)                // sourceItem
        {
            r.Read7BitEncodedInt(); // netID
            r.Read7BitEncodedInt(); // prefix
            int len = r.Read7BitEncodedInt();
            if (len > 0) r.ReadBytes(len);
        }
        if ((flags & 0x40) != 0)                // customReason (NetworkText)
        {
            byte mode = r.ReadByte();
            r.ReadString(); // text
            if (mode != 0)  // Formattable or LocalizationKey — read substitutions
            {
                int count = r.ReadByte();
                for (int i = 0; i < count; i++)
                    ReadNetworkText(r);
            }
        }
        if ((flags & 0x80) != 0) r.ReadString(); // sourceCustomReason
    }

    static void ReadNetworkText(BinaryReader r)
    {
        byte mode = r.ReadByte();
        r.ReadString();
        if (mode != 0)
        {
            int count = r.ReadByte();
            for (int i = 0; i < count; i++)
                ReadNetworkText(r); // recursive substitutions
        }
    }

    static void ReadCreativePowers(BinaryReader r)
    {
        while (r.ReadBoolean())
        {
            r.ReadUInt16(); // power id — variable payload follows but format unknown
            break;
        }
    }
}
