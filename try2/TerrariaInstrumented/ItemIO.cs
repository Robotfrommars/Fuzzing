// ItemIO.cs — stub replacement for TerrariaInstrumented
// Real ItemIO.cs needs Terraria.ID, ModLoader.Core, ModLoader.Default.
// PlayerParser reads item data as raw ints — it does not call ItemIO methods
// on the hot path (tplrData=null means LoadInventory is never called).
// This stub satisfies compilation of PlayerDeathReason.cs which calls
// ItemIO.Receive/Send for the death item field.

using System.IO;

namespace Terraria.ModLoader.IO;

public static class ItemIO
{
    public static void Send(Terraria.Item item, BinaryWriter writer,
        bool writeStack = false, bool writeFavorite = false)
    {
        writer.Write7BitEncodedInt(item?.netID ?? 0);
        writer.Write7BitEncodedInt(item?.prefix ?? 0);
        if (writeStack)   writer.Write7BitEncodedInt(item?.stack ?? 1);
        if (writeFavorite) writer.Write(item?.favorited ?? false);
        // No mod data in stub
        writer.Write7BitEncodedInt(0);
    }

    public static Terraria.Item Receive(BinaryReader reader,
        bool readStack = false, bool readFavorite = false)
    {
        var item = new Terraria.Item();
        item.netID  = reader.Read7BitEncodedInt();
        item.type   = item.netID;
        item.prefix = reader.Read7BitEncodedInt();
        if (readStack)    item.stack     = reader.Read7BitEncodedInt();
        if (readFavorite) item.favorited = reader.ReadBoolean();
        // Consume mod data length-prefixed block
        int modDataLen = reader.Read7BitEncodedInt();
        if (modDataLen > 0) reader.ReadBytes(modDataLen);
        return item;
    }

    public static void Receive(Terraria.Item item, BinaryReader reader,
        bool readStack = false, bool readFavorite = false)
    {
        var tmp = Receive(reader, readStack, readFavorite);
        item.netID     = tmp.netID;
        item.type      = tmp.type;
        item.prefix    = tmp.prefix;
        item.stack     = tmp.stack;
        item.favorited = tmp.favorited;
    }

    public static TagCompound Save(Terraria.Item item) => new TagCompound();
    public static TagCompound Save(Terraria.Item item,
        System.Collections.Generic.List<TagCompound> globalData) => new TagCompound();
    public static void Load(Terraria.Item item, TagCompound tag) { }
    public static Terraria.Item Load(TagCompound tag) => new Terraria.Item();

    internal static System.Collections.Generic.List<TagCompound> SaveGlobals(
        Terraria.Item item) => null;

    internal static void LoadGlobals(Terraria.Item item,
        System.Collections.Generic.IList<TagCompound> list) { }

    internal static byte[] LegacyModData(int type, BinaryReader reader,
        bool hasGlobalSaving = true) => System.Array.Empty<byte>();
}
