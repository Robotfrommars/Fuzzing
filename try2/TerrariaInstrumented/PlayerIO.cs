// PlayerIO.cs — stub replacement for TerrariaInstrumented
// The real PlayerIO.cs pulls in GameContent, Graphics, ModLoader.Core/Default/Engine
// which are not available in the stub build. Since PlayerParser.cs passes
// tplrData=null, PlayerIO.Load is never called, so this stub is sufficient.

using System.IO;

namespace Terraria.ModLoader.IO;

internal static class PlayerIO
{
    internal static byte[] ReadDataBytes(string path, bool isCloudSave) => null;

    internal static void Save(TagCompound tag, string path, bool isCloudSave) { }

    internal static TagCompound SaveData(Terraria.Player player) => new TagCompound();

    internal static void Load(Terraria.Player player, TagCompound tag) { }

    internal static void LoadBackup(string path, bool cloudSave) { }

    internal static void MoveToCloud(string localPath, string cloudPath) { }

    internal static void MoveToLocal(string cloudPath, string localPath) { }

    internal static void ErasePlayer(string path, bool cloudSave) { }

    internal static void WriteVanillaHair(int hair, BinaryWriter writer)
        => writer.Write(hair);

    internal static void WriteByteVanillaHairDye(int hairDye, BinaryWriter writer)
        => writer.Write((byte)hairDye);
}
