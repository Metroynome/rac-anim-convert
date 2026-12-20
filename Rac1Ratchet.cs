using static System.Buffers.Binary.BinaryPrimitives;

// Translate expanded RAC1 Ratchet frames into the packed UYA campaign format.
// Use absolute channels to avoid introducing quantization beyond the source.
static class Rac1Ratchet
{
	static int word(byte[] b, int p) => ReadInt32LittleEndian(b.AsSpan(p, 4));
	static int half(byte[] b, int p) => ReadUInt16LittleEndian(b.AsSpan(p, 2));
	static void check(bool ok, string message)
	{
		if (!ok) throw new InvalidDataException(message);
	}

	public static byte[] pack(byte[] source, byte[] campaign, byte[] b)
	{
		const int joints = 111;
		foreach (var core in new[] { source, campaign })
		{
			check(core.Length >= 72 && core[8] == joints, "Expected two 111-joint campaign Ratchet cores.");
			check(word(core, 24) >= 72 && word(core, 24) <= core.Length - 16 * joints &&
				word(core, 20) >= 72 && word(core, 20) <= core.Length - 64 * joints, "Invalid skeleton.");
		}
		int table = word(campaign, 24);
		check(source.AsSpan(word(source, 24), 16 * joints).SequenceEqual(campaign.AsSpan(table, 16 * joints)),
			"Campaign translation or parent mismatch.");
		for (int i = 0; i < joints; i++)
			for (int a = 0; a < (i == 0 ? 44 : 60); a += 4)
			{
				float entry(byte[] core) => ReadSingleLittleEndian(core.AsSpan(word(core, 20) + 64 * i + a, 4));
				check(MathF.Abs(entry(source) - entry(campaign)) <= (a < 48 ? 1e-7f : 0.0005f), "Campaign bind mismatch.");
			}
		var clip = new Native(b, "rac3").standalone();
		check(clip.layout == "uya-frames", "Expected expanded RAC1 Ratchet frames.");
		var channels = new SortedDictionary<(int kind, int joint), int>();
		var records = new Dictionary<(int kind, int joint), int>[clip.frames];
		int frame(int k) => word(b, 28 + 4 * k);
		for (int k = 0; k < clip.frames; k++)
		{
			int p = frame(k), scales = half(b, p + 10), count = scales + half(b, p + 14);
			check(half(b, p + 8) == joints * 8 && half(b, p + 12) == (joints + scales) * 8 &&
				(joints + count) * 8 <= half(b, p + 6) * 16 && p + 16 + half(b, p + 6) * 16 <= b.Length, "Invalid RAC1 channel table.");
			records[k] = new();
			for (int i = 0; i < count; i++)
			{
				int pos = p + 16 + 8 * (joints + i), id = half(b, pos + 6);
				var key = (i < scales ? 0 : 1, id & 32767);
				check(key.Item2 < joints && records[k].TryAdd(key, pos), "Invalid or duplicate sparse channel.");
				check(!channels.TryGetValue(key, out int old) || old == id, "Inconsistent channel flags.");
				channels[key] = id;
			}
		}
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		// Drop game-specific events. The UYA header has no cached frame rate.
		w.Write(b, 0, 18);
		w.Write(new byte[10 + 4 * clip.frames]);
		const int absoluteBytes = 6 * joints;
		w.Write((absoluteBytes << 10) | (absoluteBytes << 21));
		for (int i = 0; i < joints * 3; i++) w.Write((short)3);
		int scaleCount = channels.Keys.Count(key => key.kind == 0);
		w.Write((byte)scaleCount);
		w.Write((byte)(channels.Count - scaleCount));
		foreach (int id in channels.Values)
		{
			w.Write(new byte[6]);
			w.Write((ushort)id);
		}
		for (int k = 0; k < clip.frames; k++)
		{
			int p = frame(k);
			WriteUInt32LittleEndian(stream.GetBuffer().AsSpan(28 + 4 * k), 0xf0000000 | (uint)stream.Position);
			float rate = ReadSingleLittleEndian(b.AsSpan(p, 4));
			int ticks = rate == 0 ? 0 : checked((int)MathF.Round(1 / rate));
			check(rate >= 0 && ticks <= 65535 && (rate == 0 || MathF.Abs(rate * ticks - 1) < 0.0001f), "Unsupported key rate.");
			w.Write((ushort)ticks);
			w.Write((ushort)half(b, p + 4));
			byte[] signs = new byte[14];
			for (int i = 0; i < joints; i++)
			{
				int r = p + 16 + i * 8;
				w.Write(b, r, 6);
				if (half(b, r + 6) >= 32768) signs[i / 8] |= (byte)(1 << (i % 8));
			}
			w.Write(signs);
			foreach (var key in channels.Keys)
			{
				w.Write((byte)0x2a);
				if (records[k].TryGetValue(key, out int pos)) w.Write(b, pos, 6);
				else for (int axis = 0; axis < 3; axis++)
					{
						float rest = ReadSingleLittleEndian(campaign.AsSpan(table + 16 * key.joint + 4 * axis, 4));
						w.Write(checked((short)(key.kind == 0 ? 4096 : MathF.Round(rest))));
					}
			}
			while (stream.Position % 4 != 0) w.Write((byte)0);
		}
		while (stream.Position % 16 != 0) w.Write((byte)0);
		return stream.ToArray();
	}
}
