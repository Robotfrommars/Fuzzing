using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

namespace Terraria.ModLoader.IO;

public class TagCompound : IEnumerable<KeyValuePair<string, object>>, IEnumerable, ICloneable
{
	private Dictionary<string, object> dict = new Dictionary<string, object>();

	public object this[string key]
	{
		get
		{
			return Get<object>(key);
		}
		set
		{
			Set(key, value, replace: true);
		}
	}

	public int Count => dict.Count;

	public T Get<T>(string key)
	{
		if (!TryGet<T>(key, out var value) && value == null)
		{
			try
			{
				return TagIO.Deserialize<T>(null);
			}
			catch (Exception innerException)
			{
				throw new IOException($"NBT Deserialization (type={typeof(T)},entry={TagPrinter.Print(new KeyValuePair<string, object>(key, null))})", innerException);
			}
		}
		return value;
	}

	public bool TryGet<T>(string key, out T value)
	{
		if (!dict.TryGetValue(key, out var value2))
		{
			value = default(T);
			return false;
		}
		try
		{
			value = TagIO.Deserialize<T>(value2);
			return true;
		}
		catch (Exception innerException)
		{
			throw new IOException($"NBT Deserialization (type={typeof(T)},entry={TagPrinter.Print(new KeyValuePair<string, object>(key, value2))})", innerException);
		}
	}

	public void Set(string key, object value, bool replace = false)
	{
		if (value == null)
		{
			Remove(key);
			return;
		}
		object value2;
		try
		{
			value2 = TagIO.Serialize(value);
		}
		catch (IOException innerException)
		{
			string text = "value=" + value;
			if (value.GetType().ToString() != value.ToString())
			{
				text = "type=" + value.GetType()?.ToString() + "," + text;
			}
			throw new IOException($"NBT Serialization (key={key},{text})", innerException);
		}
		if (replace)
		{
			dict[key] = value2;
		}
		else
		{
			dict.Add(key, value2);
		}
	}

	public bool ContainsKey(string key)
	{
		return dict.ContainsKey(key);
	}

	public bool Remove(string key)
	{
		return dict.Remove(key);
	}

	public byte GetByte(string key)
	{
		return Get<byte>(key);
	}

	public short GetShort(string key)
	{
		return Get<short>(key);
	}

	public int GetInt(string key)
	{
		return Get<int>(key);
	}

	public long GetLong(string key)
	{
		return Get<long>(key);
	}

	public float GetFloat(string key)
	{
		return Get<float>(key);
	}

	public double GetDouble(string key)
	{
		return Get<double>(key);
	}

	public byte[] GetByteArray(string key)
	{
		return Get<byte[]>(key);
	}

	public int[] GetIntArray(string key)
	{
		return Get<int[]>(key);
	}

	public string GetString(string key)
	{
		return Get<string>(key);
	}

	public IList<T> GetList<T>(string key)
	{
		return Get<List<T>>(key);
	}

	public TagCompound GetCompound(string key)
	{
		return Get<TagCompound>(key);
	}

	public bool GetBool(string key)
	{
		return Get<bool>(key);
	}

	public short GetAsShort(string key)
	{
		object obj = Get<object>(key);
		return (obj as short?) ?? (obj as byte?).GetValueOrDefault();
	}

	public int GetAsInt(string key)
	{
		object obj = Get<object>(key);
		return (obj as int?) ?? (obj as short?) ?? (obj as byte?).GetValueOrDefault();
	}

	public long GetAsLong(string key)
	{
		object obj = Get<object>(key);
		return (obj as long?) ?? (obj as int?) ?? (obj as short?) ?? (obj as byte?).GetValueOrDefault();
	}

	public double GetAsDouble(string key)
	{
		object obj = Get<object>(key);
		return (obj as double?) ?? ((double)(obj as float?).GetValueOrDefault());
	}

	public object Clone()
	{
		TagCompound tagCompound = new TagCompound();
		using IEnumerator<KeyValuePair<string, object>> enumerator = GetEnumerator();
		while (enumerator.MoveNext())
		{
			KeyValuePair<string, object> current = enumerator.Current;
			tagCompound.Set(current.Key, TagIO.Clone(current.Value));
		}
		return tagCompound;
	}

	public override string ToString()
	{
		return TagPrinter.Print(this);
	}

	public void Add(string key, object value)
	{
		Set(key, value);
	}

	public void Add(KeyValuePair<string, object> entry)
	{
		Set(entry.Key, entry.Value);
	}

	public void Clear()
	{
		dict.Clear();
	}

	public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
	{
		return dict.GetEnumerator();
	}

	IEnumerator IEnumerable.GetEnumerator()
	{
		return GetEnumerator();
	}
}
