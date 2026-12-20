using System.Buffers.Binary;

static class Detection
{
	// Layouts from sm-asset-tools/animations.py and sac-asset-viewer/sac_animation.py.
	public static string detect(byte[] data)
	{
		int size = data.Length;
		long word(int p) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
		bool duration(int p) => BitConverter.Int32BitsToSingle((int)word(p)) is >= 0 and < 10000;
		if (size < 12) return "unknown";
		if (data.AsSpan().StartsWith("ANIM"u8))
		{
			if (size < 25 || word(4) + 4 != size || data[8] != 1) return "unknown";
			int[] strides = [8, 16, 20, 8, 48, 52, 14, 8, 4];
			long count = word(9);
			if (count is < 1 or > 10000) return "unknown";
			int p = 13;
			var tracks = new List<(int type, long keys)>();
			for (int i = 0; i < count; i++)
			{
				if (size - p < 8 || word(p) > 8 || word(p + 4) > 100000) return "unknown";
				int type = (int)word(p);
				tracks.Add((type, word(p + 4)));
				p += type == 6 ? 12 : 8;
			}
			if (size - p < 12 + count * 20 || !duration(p + 4) || word(p + 8) != count) return "unknown";
			p += 12;
			long end = p + count * 20;
			foreach (var (type, keys) in tracks)
			{
				if (word(p) != type || word(p + 16) != keys) return "unknown";
				end += keys * strides[type];
				p += 20;
			}
			return end <= size ? "rac6" : "unknown";
		}

		long table = word(0);
		if (word(4) != 0x41700000 || data[8] == 0 || table < 12 || table + data[8] * 64 > size)
			return "unknown";
		bool found = false;
		for (int i = 0; i < data[8]; i++)
		{
			int clip = (int)table + i * 64;
			long offset = word(clip + 12);
			int count = data[clip + 47];
			if (!duration(clip + 40) || offset + count * 16 > size) return "unknown";
			for (int j = 0; j < count; j++)
			{
				int track = (int)offset + j * 16;
				int flags = data[track + 5];
				long keys = word(track + 8);
				int stride = 2 + (flags & 1) * 5 + (flags & 2) * 3 + (flags & 4);
				if (flags > 7 || keys > 100000 || word(track + 12) + keys * stride > size) return "unknown";
				found |= keys > 0;
			}
		}
		return found ? "rac5" : "unknown";
	}
}
