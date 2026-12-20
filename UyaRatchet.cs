using static System.Buffers.Binary.BinaryPrimitives;

// Going Commando and UYA Ratchet. SP uses a packed base pose and MP uses expanded DMA frames.
sealed class UyaRatchet
{
	const int sourceCount = 111, targetCount = 86;
	readonly int[] target = Enumerable.Repeat(-1, sourceCount).ToArray();
	readonly int[] parent = new int[sourceCount];
	readonly byte[] model;

	static int word(byte[] b, int p) => ReadInt32LittleEndian(b.AsSpan(p, 4));
	static int half(byte[] b, int p) => ReadUInt16LittleEndian(b.AsSpan(p, 2));
	static void check(bool ok, string reason)
	{
		if (!ok) throw new InvalidDataException(reason);
	}

	static int table(byte[] b, int field, int size)
	{
		int pos = word(b, field);
		check(pos >= 72 && pos <= b.Length - size, "Invalid skeleton table.");
		return pos;
	}

	static int parentIndex(byte[] b, int record, int index)
	{
		int link = word(b, record + 12);
		if (index == 0 && link == 0) return -1;
		check((link & ~0x3fc0) == 0x70000000 && (link & 0x3fc0) / 64 < index, "Unexpected parent link.");
		return (link & 0x3fc0) / 64;
	}

	public UyaRatchet(byte[] source, byte[] destination)
	{
		model = destination;
		check(source.Length >= 72 && model.Length >= 72 && source[8] == sourceCount && model[8] == targetCount,
			"Expected RAC2 or RAC3 campaign Ratchet and UYA multiplayer Ratchet.");
		int s = table(source, 24, sourceCount * 16), d = table(model, 24, targetCount * 16);
		int sm = table(source, 20, sourceCount * 64), dm = table(model, 20, targetCount * 64);
		for (int i = 0; i < sourceCount; i++) parent[i] = parentIndex(source, s + i * 16, i);
		for (int j = 0; j < targetCount; j++)
		{
			int match = -1;
			for (int i = 0; i < sourceCount; i++)
			{
				if (!source.AsSpan(s + i * 16, 12).SequenceEqual(model.AsSpan(d + j * 16, 12))) continue;
				check(match == -1, "Ambiguous local translation.");
				match = i;
			}
			check(match >= 0 && target[match] == -1, "Missing or duplicate joint.");
			// RAC2 joints 100–103 differ from UYA by roughly 1e-14 in the rotation basis.
			for (int n = 0; n < (j == 0 ? 44 : 60); n += 4)
			{
				float a = ReadSingleLittleEndian(source.AsSpan(sm + match * 64 + n, 4));
				float b = ReadSingleLittleEndian(model.AsSpan(dm + j * 64 + n, 4));
				check(float.IsFinite(a) && float.IsFinite(b) &&
					(a == b || (n < 48 && n % 16 != 12 && MathF.Abs(a - b) <= 1e-12f)),
					"Bind matrix mismatch.");
			}
			int ancestor = parentIndex(model, d + j * 16, j);
			check(ancestor < 0 ? parent[match] == -1 : parent[match] >= 0 && target[parent[match]] == ancestor,
				"Joint hierarchy mismatch.");
			target[match] = j;
		}
	}

	public void map()
	{
		Console.WriteLine("Campaign,Multiplayer,CampaignParent,MultiplayerParent");
		for (int i = 0; i < sourceCount; i++)
		{
			int p = parent[i];
			Console.WriteLine($"{i},{(target[i] < 0 ? "" : target[i].ToString())},{p},{(target[i] < 0 ? "" : (p < 0 ? -1 : target[p]).ToString())}");
		}
	}

	static void align(BinaryWriter writer)
	{
		while (writer.BaseStream.Position % 16 != 0) writer.Write((byte)0);
	}

	static byte[] frame(byte[] b, int pose, int start, int stop, int[] target, int targetCount)
	{
		int h = word(b, pose);
		int packed = start + 4, absolute = packed + (h & 1023);
		int small = packed + ((h >> 10) & 2047), signs = packed + (h >>> 21);
		int bitIndex = 0, absPos = absolute, deltaPos = small;
		check(packed <= absolute && absolute <= small && small <= signs && signs + 14 <= stop, "Bad rotation streams.");
		short[] rotations = new short[targetCount * 4];
		for (int i = 0; i < sourceCount; i++)
		{
			int j = target[i];
			long squared = 0;
			for (int axis = 0; axis < 3; axis++)
			{
				int v = ReadInt16LittleEndian(b.AsSpan(pose + 4 + 6 * i + 2 * axis));
				int mode = v & 3;
				v &= ~3;
				switch (mode)
				{
					case 1:
						check(deltaPos < signs, "Short byte delta stream.");
						v += (sbyte)b[deltaPos++] * 4;
						break;
					case 2:
						int offset = packed + 4 * (bitIndex / 3);
						check(offset + 4 <= absolute, "Short 10-bit stream.");
						int bits = (word(b, offset) >> (10 * (bitIndex++ % 3))) & 1023;
						v += ((bits ^ 512) - 512) * 4;
						break;
					case 3:
						check(absPos + 2 <= small, "Short absolute stream.");
						v = ReadInt16LittleEndian(b.AsSpan(absPos));
						absPos += 2;
						break;
				}
				squared += (long)v * v;
				if (j >= 0) rotations[4 * j + axis] = checked((short)v);
			}
			if (j < 0) continue;
			check(squared <= 32776L * 32776, "Invalid quaternion magnitude.");
			int w = (int)Math.Sqrt(Math.Max(0, 32767L * 32767 - squared));
			rotations[4 * j + 3] = (short)(((b[signs + i / 8] >> (i % 8)) & 1) == 0 ? w : -w);
		}
		check(absPos == small && deltaPos == signs, "Unexpected rotation stream length.");

		int scales = b[pose + 670], translations = b[pose + 671], cursor = signs + 14;
		var records = new List<short>();
		int keptScales = 0;
		for (int i = 0; i < scales + translations; i++)
		{
			int record = pose + 672 + i * 8;
			int id = half(b, record + 6);
			// The counts partition the two lists. Scale records can have either high bit.
			check((id & 0x7fff) < sourceCount, "Invalid sparse joint.");
			int j = target[id & 0x7fff];
			check(cursor < stop, "Missing sparse channel flags.");
			int flags = b[cursor++];
			check(flags < 64, "Unknown channel flags.");
			for (int axis = 0; axis < 3; axis++)
			{
				int v = ReadInt16LittleEndian(b.AsSpan(record + axis * 2));
				int mode = (flags >> (2 * axis)) & 3;
				check(mode < 3 && cursor + mode <= stop, "Invalid sparse channel.");
				if (mode == 1) v += (sbyte)b[cursor] * 4;
				if (mode == 2) v = ReadInt16LittleEndian(b.AsSpan(cursor));
				cursor += mode;
				if (j >= 0) records.Add(checked((short)v));
			}
			if (j < 0) continue;
			if (i < scales) keptScales++;
			records.Add((short)((id & 0x8000) | j));
		}
		check(stop - cursor < 16, "Unconsumed packed data.");
		using var ms = new MemoryStream();
		using var writer = new BinaryWriter(ms);
		int ticks = half(b, start);
		writer.Write(ticks == 0 ? 0f : 1f / ticks);
		writer.Write((ushort)half(b, start + 2));
		writer.Write((ushort)((targetCount * 8 + records.Count * 2 + 15) / 16));
		writer.Write((ushort)(targetCount * 8));
		writer.Write((ushort)keptScales);
		writer.Write((ushort)((targetCount + keptScales) * 8));
		writer.Write((ushort)(records.Count / 4 - keptScales));
		foreach (short v in rotations) writer.Write(v);
		foreach (short v in records) writer.Write(v);
		align(writer);
		return ms.ToArray();
	}

	public byte[] convert(byte[] b) => expand(b, target, targetCount);

	internal static byte[] expand(byte[] b) => expand(b, Enumerable.Range(0, sourceCount).ToArray(), sourceCount);

	static byte[] expand(byte[] b, int[] target, int targetCount)
	{
		var clip = new Native(b, "rac3").standalone();
		// Both retail layouts use 0.0 or 0.5 at 0x18. Preserve this word.
		check(clip.layout == "uya-packed" && word(b, 20) == 0 && word(b, 24) is 0 or 0x3f000000, "Expected a packed RAC2 or RAC3 hero sequence.");
		int pose = 28 + 4 * (clip.frames + clip.triggers);
		int at(int k) => k == clip.frames ? b.Length : word(b, 28 + 4 * k) & 0x0fffffff;
		check(pose + 672 <= at(0) && pose + 672 + 8 * (b[pose + 670] + b[pose + 671]) == at(0), "Unexpected campaign base pose.");
		using var ms = new MemoryStream();
		using var writer = new BinaryWriter(ms);
		writer.Write(b, 0, pose);
		ms.GetBuffer()[19] = 0xff;
		align(writer);
		for (int k = 0; k < clip.frames; k++)
		{
			WriteInt32LittleEndian(ms.GetBuffer().AsSpan(28 + 4 * k), (int)ms.Position);
			writer.Write(frame(b, pose, at(k), at(k + 1), target, targetCount));
		}
		byte[] result = ms.ToArray();
		new Native(result, "rac3").standalone();
		return result;
	}

	public int checkLevels(string levels)
	{
		int folders = 0, passed = 0, frames = 0, failed = 0;
		foreach (string directory in Directory.EnumerateDirectories(levels, "ratchet_seqs", SearchOption.AllDirectories))
		{
			folders++;
			foreach (string path in Directory.EnumerateFiles(directory, "*.bin"))
			{
				try
				{
					byte[] input = File.ReadAllBytes(path);
					byte[] output = convert(input);
					for (int i = 0; i < output[16]; i++)
					{
						int p = word(output, 28 + 4 * i);
						int next = i + 1 == output[16] ? output.Length : word(output, 32 + 4 * i);
						check(p % 16 == 0 && p + 16 + 16 * half(output, p + 6) == next, "Bad frame bounds.");
						int scales = half(output, p + 10), translations = half(output, p + 14);
						check(half(output, p + 8) == 8 * targetCount && half(output, p + 12) == 8 * (targetCount + scales),
							"Bad sparse table offsets.");
						for (int j = 0; j < scales + translations; j++)
							check((half(output, p + 16 + 8 * (targetCount + j) + 6) & 0x7fff) < targetCount, "Invalid joint index.");
						for (int j = 0; j < targetCount; j++)
						{
							long norm = 0;
							for (int axis = 0; axis < 4; axis++)
							{
								long v = ReadInt16LittleEndian(output.AsSpan(p + 16 + 8 * j + axis * 2));
								norm += v * v;
							}
							check(Math.Abs(Math.Sqrt(norm) - 32767) < 10, "Non-unit rotation.");
						}
					}
					passed++;
					frames += output[16];
				}
				catch (Exception e) when (e is InvalidDataException or OverflowException or ArgumentException)
				{
					Console.Error.WriteLine($"{path} - {e.Message}");
					failed++;
				}
			}
		}
		Console.WriteLine($"{folders} folders, {passed} converted clips, {frames} frames, {failed} failures");
		return passed > 0 && failed == 0 ? 0 : 1;
	}

	// Preserve the original idle pointers, playback timing, events and frame capacities.
	public byte[] preview(byte[] sequence)
	{
		var idle = new Native(model, "rac3").model().sequences.Find(s => s.slot == 0);
		check(idle != null && idle.layout == "uya-frames" && idle.frames == sequence[16], "Preview needs the same frame count as slot 0.");
		byte[] copy = (byte[])model.Clone();
		for (int i = 0; i < sequence[16]; i++)
		{
			int src = word(sequence, 28 + i * 4), dst = word(model, idle!.offset + 28 + i * 4);
			int bytes = 16 + 16 * half(sequence, src + 6);
			check(bytes <= 16 + 16 * half(model, dst + 6), "Pose exceeds idle frame capacity.");
			sequence.AsSpan(src + 6, bytes - 6).CopyTo(copy.AsSpan(dst + 6));
		}
		return copy;
	}
}
