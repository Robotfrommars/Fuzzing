// MoreStubs.cs — add to TerrariaStub project
// Covers: NetworkText, Lang, Localization, Utilities,
// TagIO helpers (BigEndianReader/Writer, TagPrinter, TagSerializer),
// and extension methods (ToInt, IndexInRange, ReadByteSpan)

#nullable disable
using System;
using System.IO;
using System.Text;

// -----------------------------------------------------------------------
// Extension methods
// -----------------------------------------------------------------------
public static class BoolExtensions
{
    // Used by FileMetadata.Write: IsFavorite.ToInt()
    public static int ToInt(this bool b) => b ? 1 : 0;
}

public static class ArrayExtensions
{
    // Used by PlayerDeathReason: Main.npc.IndexInRange(i)
    public static bool IndexInRange<T>(this T[] arr, int index) =>
        arr != null && index >= 0 && index < arr.Length;
}

public static class StreamExtensions
{
    // Used by TagIO string handler: r.BaseStream.ReadByteSpan(n)
    public static ReadOnlySpan<byte> ReadByteSpan(this Stream stream, int count)
    {
        var buf = new byte[count];
        stream.Read(buf, 0, count);
        return buf;
    }
}

// -----------------------------------------------------------------------
namespace Terraria
{
    // Main — only the static fields PlayerDeathReason touches
    public static class Main
    {
        public static int          myPlayer   = 0;
        public static Player[]     player     = new Player[256];   // null entries ok
        public static NPC[]        npc        = new NPC[201];       // null entries ok
        public static Projectile[] projectile = new Projectile[1000]; // null entries ok
        // No static constructor — null array entries are safe since
        // PlayerParser never indexes into these arrays
    }
}

// -----------------------------------------------------------------------
namespace Terraria.Localization
{
    public class NetworkText
    {
        private string _text;
        private NetworkText(string text) { _text = text; }

        public static NetworkText FromLiteral(string text)                          => new NetworkText(text);
        public static NetworkText FromKey(string key, params object[] args)         => new NetworkText(key);
        public static NetworkText FromFormattable(string text, params object[] args) => new NetworkText(text);

        public void Serialize(BinaryWriter writer)
        {
            writer.Write((byte)0);   // Literal mode
            writer.Write(_text ?? "");
        }

        public static NetworkText Deserialize(BinaryReader reader)
        {
            byte mode  = reader.ReadByte();
            string text = reader.ReadString();
            if (mode != 0)
            {
                int count = reader.ReadByte();
                for (int i = 0; i < count; i++)
                    Deserialize(reader);
            }
            return new NetworkText(text);
        }

        public override string ToString() => _text ?? "";
    }

    public class LocalizedText
    {
        public string Value { get; }
        public LocalizedText(string value) { Value = value; }
        public NetworkText ToNetworkText() => NetworkText.FromLiteral(Value);
    }

    public static class Language
    {
        public static string        GetTextValue(string key, params object[] args) => key;
        public static LocalizedText GetText(string key)                            => new LocalizedText(key);
    }

    // Used by PlayerDeathReason.GetDeathText
    public static class Lang
    {
        public static NetworkText CreateDeathMessage(string name,
            int playerIdx, int npcIdx, int projIdx, int otherIdx,
            int projType, int itemType)
            => NetworkText.FromLiteral($"{name} died.");
    }
}

// -----------------------------------------------------------------------
namespace Terraria.Utilities
{
    public class UnifiedRandom
    {
        private Random _rng;
        public UnifiedRandom()         { _rng = new Random(); }
        public UnifiedRandom(int seed) { _rng = new Random(seed); }
        public int    Next(int max)          => _rng.Next(max);
        public int    Next(int min, int max) => _rng.Next(min, max);
        public double NextDouble()           => _rng.NextDouble();
        public float  NextFloat()            => (float)_rng.NextDouble();
    }
}

// -----------------------------------------------------------------------
namespace Terraria.ModLoader.IO
{
    public class BigEndianReader : BinaryReader
    {
        public BigEndianReader(Stream stream) : base(stream, Encoding.UTF8, true) { }

        public override short ReadInt16()
        {
            var b = ReadBytes(2);
            return (short)((b[0] << 8) | b[1]);
        }

        public override int ReadInt32()
        {
            var b = ReadBytes(4);
            return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
        }
    }

    public class BigEndianWriter : BinaryWriter
    {
        public BigEndianWriter(Stream stream) : base(stream, Encoding.UTF8, true) { }

        public override void Write(short value)
        {
            Write((byte)(value >> 8));
            Write((byte)(value & 0xFF));
        }

        public override void Write(int value)
        {
            Write((byte)((value >> 24) & 0xFF));
            Write((byte)((value >> 16) & 0xFF));
            Write((byte)((value >>  8) & 0xFF));
            Write((byte)( value        & 0xFF));
        }
    }

    public static class TagPrinter
    {
        public static string Print(object tag) => tag?.ToString() ?? "null";
        public static string Print(System.Collections.Generic.KeyValuePair<string, object> entry)
            => $"{entry.Key}: {entry.Value}";
    }

    public abstract class TagSerializer
    {
        public abstract Type   TagType { get; }
        public abstract object Serialize(object value);
        public abstract object Deserialize(object tag);
        public virtual  object SerializeList(System.Collections.IList list)   => list;
        public virtual  object DeserializeList(System.Collections.IList list) => list;

        public static bool TryGetSerializer(Type type, out TagSerializer serializer)
        {
            serializer = null;
            return false;
        }
    }
}
