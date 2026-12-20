using System.Buffers.Binary;

// Layout references: Horizon DL.Level MobyClass, MobySeqUYA and MobySeqDL.
sealed class Native(byte[] data, string game)
{
	public record Sequence(int slot, int offset, int frames, int triggers, string layout, int length);
	public record Model(string game, int joints, int skeletonOffset, int slots, List<Sequence> sequences);

	void require(int start, int size)
	{
		if (start < 0 || size < 0 || start > data.Length - size)
			throw new InvalidDataException($"Invalid range at 0x{start:x} ({size} bytes).");
	}

	int word(int pos) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos, 4));

	Sequence sequence(int slot, int start, int limit)
	{
		require(start, 32);
		int count = data[start + 16];
		int triggers = data[start + 18];
		int table = start + (game == "rac3" ? 28 : 32);
		int end = table + count * 4;
		if (count == 0 || end > limit) throw new InvalidDataException($"Invalid frame table in slot {slot}.");
		string layout;
		if (game == "rac4")
		{
			layout = "dl-block";
			int block = checked(start + word(start + 28));
			if (block < end || block > limit - 3) throw new InvalidDataException("Invalid DL block offset.");
			int metadata(int relative, int bytes)
			{
				int pos = checked(start + relative);
				if (pos < end || pos > block - bytes)
					throw new InvalidDataException($"Invalid DL metadata in slot {slot}.");
				return pos;
			}
			if (triggers > 0) metadata(word(start + 20), triggers * 4);
			if (word(start + 24) != 0)
			{
				int info = metadata(word(start + 24), 8);
				foreach (int relative in new[] { word(info), word(info + 4) })
					if (relative != 0) metadata(relative, 32);
			}
			int shared = data[block + 1] * 16;
			int stride = data[block + 2] * 16;
			if (shared == 0) throw new InvalidDataException("Invalid DL shared block.");
			end = checked(block + shared + stride * count);
		}
		else
		{
			const uint tag = 0xf0000000;
			bool packed = ((uint)word(table) & tag) == tag;
			layout = packed ? "uya-packed" : "uya-frames";
			int first = checked(end + triggers * 4);
			for (int i = 0; i < count; i++)
			{
				uint raw = (uint)word(table + i * 4);
				if (packed && (raw & tag) != tag) throw new InvalidDataException("Mixed frame encodings.");
				int frame = packed ? checked(start + (int)(raw & ~tag)) : (int)raw;
				if (frame < first || frame > limit - 16) throw new InvalidDataException($"Invalid slot {slot}, frame {i}.");
				if (packed)
				{
					// The last packed frame has no independent size field here.
					if (frame < end) throw new InvalidDataException("Unordered packed frames.");
					end = frame;
				}
				else
					end = Math.Max(end, checked(frame + 16 + data[frame + 6] * 16));
			}
			if (packed) end = limit;
		}
		if (end > limit) throw new InvalidDataException($"Truncated slot {slot}.");
		return new(slot, start, count, triggers, layout, end - start);
	}

	public Sequence standalone() => sequence(0, 0, data.Length);

	public Model model()
	{
		require(0, 72);
		int joints = data[8], slots = data[12], skeleton = word(20);
		int minimum = 72 + 4 * slots;
		require(72, 4 * slots);
		if (skeleton != 0)
		{
			if (skeleton < minimum) throw new InvalidDataException("Invalid skeleton offset.");
			require(skeleton, joints * (game == "rac3" ? 64 : 48));
		}
		var offsets = Enumerable.Range(0, slots).Select(i => word(72 + i * 4)).ToArray();
		int[] sections = [.. offsets, word(0), word(16), skeleton, word(24), word(28), word(32), word(40), data.Length];
		var sequences = new List<Sequence>();
		for (int i = 0; i < slots; i++)
		{
			int start = offsets[i];
			if (start == 0) continue;
			if (start < minimum || start >= data.Length) throw new InvalidDataException($"Invalid slot {i} offset.");
			sequences.Add(sequence(i, start, sections.Where(x => x > start).Min()));
		}
		return new(game, joints, skeleton, slots, sequences);
	}

	public byte[] extract(int slot)
	{
		var seq = model().sequences.Find(s => s.slot == slot)
			?? throw new InvalidDataException($"No embedded sequence in slot {slot}.");
		if (seq.layout == "uya-packed")
			throw new InvalidDataException("Packed UYA sequence extent is uncertain. Extraction disabled.");
		byte[] result = data.AsSpan(seq.offset, seq.length).ToArray();
		if (game == "rac3")
		{
			if (word(seq.offset + 20) != 0 || word(seq.offset + 24) is not (0 or 0x3f000000))
				throw new InvalidDataException("UYA auxiliary offsets cannot yet be relocated.");
			for (int i = 0; i < seq.frames; i++)
			{
				int p = 28 + i * 4;
				BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(p), word(seq.offset + p) - seq.offset);
			}
		}
		new Native(result, game).standalone();
		return result;
	}
}
