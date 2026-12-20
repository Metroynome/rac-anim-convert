using System.Numerics;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

sealed class HeroRig
{
	internal readonly string name;
	internal readonly int count;
	internal readonly byte[] core;
	internal readonly Vector3[] rest;
	internal bool dl => name.StartsWith("rac4", StringComparison.Ordinal);
	internal bool packed => name is "rac2" or "rac3";
	internal bool embedded => dl || count == 86;

	internal static void check(bool ok, string error)
	{
		if (!ok) throw new InvalidDataException(error);
	}

	internal static int word(byte[] b, int p) => ReadInt32LittleEndian(b.AsSpan(p, 4));
	internal static int half(byte[] b, int p) => ReadUInt16LittleEndian(b.AsSpan(p, 2));
	internal static int signed(byte[] b, int p) => ReadInt16LittleEndian(b.AsSpan(p, 2));
	internal static short pack(float x) => checked((short)MathF.Round(x));
	internal static void align(BinaryWriter w)
	{
		while (w.BaseStream.Position % 16 != 0) w.Write((byte)0);
	}

	internal HeroRig(string name, byte[] core)
	{
		this.name = name;
		this.core = core;
		(count, string hash) = name switch
		{
			"rac1" or "rac2" or "rac3" => (111, "96f52cf1d8e4caf9dd4be8b16c441c6b17a5ac996086fbcb8fac1376ff7d8f1c"),
			"rac3mp" => (86, "015bc4ba807d3ae4f3607ee5ac1e2a54f660ce7612f1ed547e1fdc977ff1c7fb"),
			"rac4" => (107, "671e5f25768e5a1a89ef0760266f4b5c83642c1ce7561e02f97a4a9e13affe63"),
			"rac4mp" => (69, "4dc832c6f4941b566e2c2ec43b81a79ee773856b25742ccb7b4d1aaffff084ae"),
			_ => throw new InvalidDataException($"Unsupported hero rig {name}.")
		};
		check(core.Length >= 72 && core[8] == count, $"Expected {count} joints for {name}.");
		int p = word(core, 24);
		check(p >= 72 && p <= core.Length - 16 * count &&
			Convert.ToHexStringLower(SHA256.HashData(core.AsSpan(p, 16 * count))) == hash,
			$"Unrecognized {name} Ratchet hierarchy.");
		rest = new Vector3[count];
		for (int i = 0; i < count; i++, p += 16)
		{
			float axis(int a) => ReadSingleLittleEndian(core.AsSpan(p + a, 4));
			rest[i] = new(axis(0), axis(4), axis(8));
		}
	}

	internal byte[] input(string path)
	{
		if (!path.StartsWith('@')) return File.ReadAllBytes(path);
		if (!embedded || !int.TryParse(path.AsSpan(1), out int slot) || slot < 0)
			throw new InvalidDataException("Use @slot only for embedded hero sequences.");
		return new Native(core, dl ? "rac4" : "rac3").extract(slot);
	}

	internal HeroMotion read(byte[] b)
	{
		if (dl) return HeroDl.read(this, b);
		if (packed) b = UyaRatchet.expand(b);
		var clip = new Native(b, "rac3").standalone();
		check(clip.layout == "uya-frames", "Expected an expanded hero clip.");
		var motion = new HeroMotion(b);
		for (int k = 0; k < clip.frames; k++)
		{
			int p = word(b, 28 + 4 * k);
			float rate = ReadSingleLittleEndian(b.AsSpan(p, 4));
			int ticks = rate == 0 ? 0 : checked((int)MathF.Round(1 / rate));
			check(rate >= 0 && ticks <= 65535 && (rate == 0 || MathF.Abs(rate * ticks - 1) < 0.001f), "Invalid key rate.");
			var f = new HeroKey(count, ticks, half(b, p + 4));
			int scales = half(b, p + 10), total = scales + half(b, p + 14);
			check(half(b, p + 8) == 8 * count && half(b, p + 12) == (count + scales) * 8 &&
				(count + total) * 8 <= half(b, p + 6) * 16 && p + 16 + half(b, p + 6) * 16 <= b.Length, "Unexpected joint table.");
			for (int j = 0; j < count; j++)
			{
				int r = p + 16 + 8 * j;
				var q = new Quaternion(signed(b, r), signed(b, r + 2), signed(b, r + 4), signed(b, r + 6));
				check(Math.Abs(q.Length() - 32767) < 12, "Invalid hero quaternion.");
				f.rotation[j] = Quaternion.Normalize(q);
			}
			for (int j = 0; j < total; j++)
			{
				int r = p + 16 + 8 * (count + j), id = half(b, r + 6);
				f.add(j < scales, id, new(signed(b, r), signed(b, r + 2), signed(b, r + 4)));
			}
			motion.keys.Add(f);
		}
		return motion;
	}

	internal byte[] write(HeroMotion motion)
	{
		if (dl) return HeroDl.write(this, motion);
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		w.Write(motion.bounds);
		w.Write((byte)motion.keys.Count);
		w.Write(motion.loop);
		w.Write((ushort)(embedded ? 0xff00 : 0));
		w.Write(0);
		w.Write(name == "rac1" ? motion.keys[0].rate : 0f);
		w.Write(new byte[4 * motion.keys.Count]);
		align(w);
		for (int k = 0; k < motion.keys.Count; k++)
		{
			var f = motion.keys[k];
			WriteInt32LittleEndian(stream.GetBuffer().AsSpan(28 + 4 * k), (int)stream.Position);
			int scales = f.channels.Keys.Count(x => x.scale);
			w.Write(f.rate);
			w.Write((ushort)f.time);
			w.Write((ushort)((count + f.channels.Count + 1) / 2));
			w.Write((ushort)(8 * count));
			w.Write((ushort)scales);
			w.Write((ushort)(8 * (count + scales)));
			w.Write((ushort)(f.channels.Count - scales));
			foreach (var q in f.rotation)
			{
				w.Write(pack(q.X * 32767)); w.Write(pack(q.Y * 32767));
				w.Write(pack(q.Z * 32767)); w.Write(pack(q.W * 32767));
			}
			foreach (var pair in f.channels.OrderByDescending(x => x.Key.scale).ThenBy(x => x.Key.joint))
			{
				var v = pair.Value.value;
				w.Write(pack(v.X)); w.Write(pack(v.Y)); w.Write(pack(v.Z));
				w.Write((ushort)(pair.Key.joint | pair.Value.flag));
			}
			align(w);
		}
		var expanded = stream.ToArray();
		return packed ? Rac1Ratchet.pack(core, core, expanded) : expanded;
	}
}

sealed class HeroKey(int count, int ticks, int time)
{
	internal readonly int ticks = ticks, time = time;
	internal float rate => ticks == 0 ? 0 : 1f / ticks;
	internal readonly Quaternion[] rotation = Enumerable.Repeat(Quaternion.Identity, count).ToArray();
	internal readonly Dictionary<(bool scale, int joint), (Vector3 value, int flag)> channels = new();

	internal void add(bool scale, int id, Vector3 value)
	{
		int j = id & 32767;
		HeroRig.check(j < rotation.Length && channels.TryAdd((scale, j), (value, id & 32768)),
			$"Invalid or duplicate joint {j}.");
	}
}

sealed class HeroMotion(byte[] boundsData, byte loopValue)
{
	internal HeroMotion(byte[] data) : this(data[..16], data[17]) { }
	internal readonly byte[] bounds = boundsData;
	internal readonly byte loop = loopValue;
	internal readonly List<HeroKey> keys = new();
}
