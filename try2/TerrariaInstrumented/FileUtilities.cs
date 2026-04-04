// FileUtilities.cs — stub replacement for TerrariaInstrumented
// Real FileUtilities.cs needs ReLogic and Terraria.Social (Steam/cloud APIs).
// PlayerParser.cs calls FileMetadata.Read which uses only BinaryReader — no
// FileUtilities calls are on the parse hot path.

using System.IO;

namespace Terraria.IO;

public static class FileUtilities
{
    public static bool Exists(string path, bool cloud) =>
        !cloud && File.Exists(path);

    public static byte[] ReadAllBytes(string path, bool cloud) =>
        cloud ? null : File.ReadAllBytes(path);

    public static void WriteAllBytes(string path, byte[] data, bool cloud)
    {
        if (!cloud) File.WriteAllBytes(path, data);
    }

    public static void Copy(string src, string dst, bool cloud)
    {
        if (!cloud) File.Copy(src, dst, overwrite: true);
    }

    public static void Move(string src, string dst, bool cloud)
    {
        if (!cloud) File.Move(src, dst, overwrite: true);
    }

    public static void Delete(string path, bool cloud)
    {
        if (!cloud && File.Exists(path)) File.Delete(path);
    }

    public static bool MoveToCloud(string localPath, string cloudPath) => false;
    public static bool MoveToLocal(string cloudPath, string localPath) => false;

    public static void WriteTagCompound(string path, bool cloud, object tag) { }

    public static string GetFileName(string path) => Path.GetFileName(path);

    public static void ProtectedInvoke(System.Action action) { try { action(); } catch { } }
}
