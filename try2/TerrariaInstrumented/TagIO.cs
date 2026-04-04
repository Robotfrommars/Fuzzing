using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ionic.Zlib;

namespace Terraria.ModLoader.IO;

public static class TagIO
{
	private abstract class PayloadHandler
	{
		public abstract Type PayloadType { get; }

		public abstract object Default();

		public abstract object Read(BinaryReader r);

		public abstract void Write(BinaryWriter w, object v);

		public abstract IList ReadList(BinaryReader r, int size);

		public abstract void WriteList(BinaryWriter w, IList list);

		public abstract object Clone(object o);

		public abstract IList CloneList(IList list);
	}

	private class PayloadHandler<T> : PayloadHandler where T : notnull
	{
		internal Func<BinaryReader, T> reader;

		internal Action<BinaryWriter, T> writer;

		public override Type PayloadType => typeof(T);

		public PayloadHandler(Func<BinaryReader, T> reader, Action<BinaryWriter, T> writer)
		{
			this.reader = reader;
			this.writer = writer;
		}

		public override object Read(BinaryReader r)
		{
			return reader(r);
		}

		public override void Write(BinaryWriter w, object v)
		{
			writer(w, (T)v);
		}

		public override IList ReadList(BinaryReader r, int size)
		{
			List<T> list = new List<T>(size);
			for (int i = 0; i < size; i++)
			{
				list.Add(reader(r));
			}
			return list;
		}

		public override void WriteList(BinaryWriter w, IList list)
		{
			foreach (T item in (IEnumerable<T>)list)
			{
				writer(w, item);
			}
		}

		public override object Clone(object o)
		{
			return o;
		}

		public override IList CloneList(IList list)
		{
			return CloneList((IList<T>)list);
		}

		public virtual IList CloneList(IList<T> list)
		{
			return new List<T>(list);
		}

		public override object Default()
		{
			return default(T);
		}
	}

	private class ClassPayloadHandler<T> : PayloadHandler<T> where T : class
	{
		private Func<T, T> clone;

		private Func<T>? makeDefault;

		public ClassPayloadHandler(Func<BinaryReader, T> reader, Action<BinaryWriter, T> writer, Func<T, T> clone, Func<T>? makeDefault = null)
			: base(reader, writer)
		{
			this.clone = clone;
			this.makeDefault = makeDefault;
		}

		public override object Clone(object o)
		{
			return clone((T)o);
		}

		public override IList CloneList(IList<T> list)
		{
			return list.Select(clone).ToList();
		}

		public override object Default()
		{
			return makeDefault();
		}
	}

	private static readonly PayloadHandler[] PayloadHandlers = new PayloadHandler[12]
	{
		null,
		new PayloadHandler<byte>((BinaryReader r) => r.ReadByte(), delegate(BinaryWriter w, byte v)
		{
			w.Write(v);
		}),
		new PayloadHandler<short>((BinaryReader r) => r.ReadInt16(), delegate(BinaryWriter w, short v)
		{
			w.Write(v);
		}),
		new PayloadHandler<int>((BinaryReader r) => r.ReadInt32(), delegate(BinaryWriter w, int v)
		{
			w.Write(v);
		}),
		new PayloadHandler<long>((BinaryReader r) => r.ReadInt64(), delegate(BinaryWriter w, long v)
		{
			w.Write(v);
		}),
		new PayloadHandler<float>((BinaryReader r) => r.ReadSingle(), delegate(BinaryWriter w, float v)
		{
			w.Write(v);
		}),
		new PayloadHandler<double>((BinaryReader r) => r.ReadDouble(), delegate(BinaryWriter w, double v)
		{
			w.Write(v);
		}),
		new ClassPayloadHandler<byte[]>((BinaryReader r) => r.ReadBytes(r.ReadInt32()), delegate(BinaryWriter w, byte[] v)
		{
			w.Write(v.Length);
			w.Write(v);
		}, (byte[] v) => (byte[])v.Clone(), () => Array.Empty<byte>()),
		new ClassPayloadHandler<string>((BinaryReader r) => Encoding.UTF8.GetString(r.BaseStream.ReadByteSpan(r.ReadInt16())), delegate(BinaryWriter w, string v)
		{
			byte[] bytes = Encoding.UTF8.GetBytes(v);
			w.Write((short)bytes.Length);
			w.Write(bytes);
		}, (string v) => v, () => ""),
		new ClassPayloadHandler<IList>((BinaryReader r) => GetHandler(r.ReadByte()).ReadList(r, r.ReadInt32()), delegate(BinaryWriter w, IList v)
		{
			int payloadId;
			try
			{
				payloadId = GetPayloadId(GetListElementType(v.GetType()));
			}
			catch (IOException)
			{
				throw new IOException("Invalid NBT list type: " + v.GetType());
			}
			w.Write((byte)payloadId);
			w.Write(v.Count);
			PayloadHandlers[payloadId].WriteList(w, v);
		}, delegate(IList v)
		{
			try
			{
				return GetHandler(GetPayloadId(GetListElementType(v.GetType()))).CloneList(v);
			}
			catch (IOException)
			{
				throw new IOException("Invalid NBT list type: " + v.GetType());
			}
		}),
		new ClassPayloadHandler<TagCompound>(delegate(BinaryReader r)
		{
			TagCompound tagCompound = new TagCompound();
			object value;
			string name;
			while ((value = ReadTag(r, out name)) != null)
			{
				tagCompound.Set(name, value);
			}
			return tagCompound;
		}, delegate(BinaryWriter w, TagCompound v)
		{
			foreach (KeyValuePair<string, object> item in v)
			{
				if (item.Value != null)
				{
					WriteTag(item.Key, item.Value, w);
				}
			}
			w.Write((byte)0);
		}, (TagCompound v) => (TagCompound)v.Clone(), () => new TagCompound()),
		new ClassPayloadHandler<int[]>(delegate(BinaryReader r)
		{
			int[] array = new int[r.ReadInt32()];
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = r.ReadInt32();
			}
			return array;
		}, delegate(BinaryWriter w, int[] v)
		{
			w.Write(v.Length);
			foreach (int value in v)
			{
				w.Write(value);
			}
		}, (int[] v) => (int[])v.Clone(), () => Array.Empty<int>())
	};

	private static readonly Dictionary<Type, int> PayloadIDs = Enumerable.Range(1, PayloadHandlers.Length - 1).ToDictionary((int i) => PayloadHandlers[i].PayloadType);

	private static readonly PayloadHandler<string> StringHandler = (PayloadHandler<string>)PayloadHandlers[8];

	private static PayloadHandler GetHandler(int id)
	{
		if (id < 1 || id >= PayloadHandlers.Length)
		{
			throw new IOException("Invalid NBT payload id: " + id);
		}
		return PayloadHandlers[id];
	}

	private static int GetPayloadId(Type t)
	{
		if (PayloadIDs.TryGetValue(t, out var value))
		{
			return value;
		}
		if (typeof(IList).IsAssignableFrom(t))
		{
			return 9;
		}
		throw new IOException($"Invalid NBT payload type '{t}'");
	}

	private static Type GetListElementType(Type type)
	{
		Type elementType = type.GetElementType();
		if ((object)elementType != null)
		{
			return elementType;
		}
		while (true)
		{
			if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
			{
				return type.GetGenericArguments()[0];
			}
			if ((object)type.BaseType == null)
			{
				break;
			}
			type = type.BaseType;
		}
		throw new IOException($"Invalid NBT payload type '{type}'");
	}

	public static object Serialize(object value)
	{
		ArgumentNullException.ThrowIfNull(value, "value");
		if ((value is string || value is int || value is TagCompound || value is List<TagCompound>) ? true : false)
		{
			return value;
		}
		Type type = value.GetType();
		if (TagSerializer.TryGetSerializer(type, out TagSerializer serializer))
		{
			return serializer.Serialize(value);
		}
		if (GetPayloadId(type) != 9)
		{
			return value;
		}
		IList list = (IList)value;
		Type listElementType = GetListElementType(type);
		if (TagSerializer.TryGetSerializer(listElementType, out serializer))
		{
			return serializer.SerializeList(list);
		}
		if (GetPayloadId(listElementType) != 9)
		{
			return list;
		}
		List<IList> list2 = new List<IList>(list.Count);
		foreach (object item in list)
		{
			list2.Add((IList)Serialize(item));
		}
		return list2;
	}

	public static T Deserialize<T>(object? tag)
	{
		if (tag is T)
		{
			return (T)tag;
		}
		return (T)Deserialize(typeof(T), tag);
	}

	public static object Deserialize(Type type, object? tag)
	{
		ArgumentNullException.ThrowIfNull(type, "type");
		if (type.IsInstanceOfType(tag))
		{
			return tag;
		}
		if (TagSerializer.TryGetSerializer(type, out TagSerializer serializer))
		{
			if (tag == null)
			{
				tag = Deserialize(serializer.TagType, null);
			}
			return serializer.Deserialize(tag);
		}
		if (tag == null && !type.IsArray)
		{
			if (type.GetGenericArguments().Length == 0)
			{
				return GetHandler(GetPayloadId(type)).Default();
			}
			if (type.GetGenericTypeDefinition() == typeof(Nullable<>))
			{
				return Activator.CreateInstance(type);
			}
		}
		if (tag == null || tag is IList || type.IsArray)
		{
			if (type.IsArray)
			{
				Type elementType = type.GetElementType();
				if (tag == null)
				{
					return Array.CreateInstance(elementType, 0);
				}
				IList list = (IList)tag;
				if (TagSerializer.TryGetSerializer(elementType, out serializer))
				{
					IList list2 = Array.CreateInstance(elementType, list.Count);
					for (int i = 0; i < list.Count; i++)
					{
						list2[i] = serializer.Deserialize(list[i]);
					}
					return list2;
				}
				IList list3 = Array.CreateInstance(elementType, list.Count);
				for (int j = 0; j < list.Count; j++)
				{
					list3[j] = Deserialize(elementType, list[j]);
				}
				return list3;
			}
			if (type.GetGenericArguments().Length == 1)
			{
				Type type2 = type.GetGenericArguments()[0];
				Type type3 = typeof(List<>).MakeGenericType(type2);
				if (type.IsAssignableFrom(type3))
				{
					if (tag == null)
					{
						return Activator.CreateInstance(type3);
					}
					if (TagSerializer.TryGetSerializer(type2, out serializer))
					{
						return serializer.DeserializeList((IList)tag);
					}
					IList list4 = (IList)tag;
					IList list5 = (IList)Activator.CreateInstance(type3, list4.Count);
					{
						foreach (object item in list4)
						{
							list5.Add(Deserialize(type2, item));
						}
						return list5;
					}
				}
			}
		}
		if (tag == null)
		{
			throw new IOException($"Invalid NBT payload type '{type}'");
		}
		throw new InvalidCastException($"Unable to cast object of type '{tag.GetType()}' to type '{type}'");
	}

	public static T Clone<T>(T o) where T : notnull
	{
		return (T)GetHandler(GetPayloadId(o.GetType())).Clone(o);
	}

	public static object? ReadTag(BinaryReader r, out string? name)
	{
		int num = r.ReadByte();
		if (num == 0)
		{
			name = null;
			return null;
		}
		name = StringHandler.reader(r);
		return ReadTagImpl(num, r);
	}

	public static object? ReadTagImpl(int id, BinaryReader r)
	{
		return PayloadHandlers[id].Read(r);
	}

	public static void WriteTag(string name, object tag, BinaryWriter w)
	{
		int payloadId = GetPayloadId(tag.GetType());
		w.Write((byte)payloadId);
		StringHandler.writer(w, name);
		PayloadHandlers[payloadId].Write(w, tag);
	}

	public static TagCompound FromFile(string path, bool compressed = true)
	{
		try
		{
			using Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read);
			return FromStream(stream, compressed);
		}
		catch (IOException innerException)
		{
			throw new IOException("Failed to read NBT file: " + path, innerException);
		}
	}

	public static TagCompound FromStream(Stream stream, bool compressed = true)
	{
		//IL_0005: Unknown result type (might be due to invalid IL or missing references)
		//IL_000c: Expected O, but got Unknown
		if (compressed)
		{
			stream = (Stream)new GZipStream(stream, (CompressionMode)1);
			MemoryStream memoryStream = new MemoryStream(1048576);
			stream.CopyTo(memoryStream);
			memoryStream.Position = 0L;
			stream = memoryStream;
		}
		return Read(new BigEndianReader(stream));
	}

	public static TagCompound Read(BinaryReader reader)
	{
		string name;
		return (ReadTag(reader, out name) as TagCompound) ?? throw new IOException("Root tag not a TagCompound");
	}

	public static void ToFile(TagCompound root, string path, bool compress = true)
	{
		try
		{
			using Stream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write);
			ToStream(root, stream, compress);
		}
		catch (IOException innerException)
		{
			throw new IOException("Failed to read NBT file: " + path, innerException);
		}
	}

	public static void ToStream(TagCompound root, Stream stream, bool compress = true)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_000d: Expected O, but got Unknown
		if (compress)
		{
			stream = (Stream)new GZipStream(stream, (CompressionMode)0, true);
		}
		Write(root, new BigEndianWriter(stream));
		if (compress)
		{
			stream.Close();
		}
	}

	public static void Write(TagCompound root, BinaryWriter writer)
	{
		WriteTag("", root, writer);
	}
}
