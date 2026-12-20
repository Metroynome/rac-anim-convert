using System.Numerics;
using static HeroRig;

static class HeroDl
{
	// Each selector indexes one of three streams. The schedule after the
	// selectors gives the order in which groups of eight values are loaded.
	static readonly byte[] load = [0, 48, 24];

	internal static HeroMotion read(HeroRig rig, byte[] b)
	{
		var clip = new Native(b, "rac4").standalone();
		int h = word(b, 28), start = h + 16;
		check(start <= b.Length, "Truncated Deadlocked header.");
		int shared = start + 16 * b[h + 3];
		int groups = b[h + 4], schedule = shared + 8 * groups;
		int first = h + 16 * b[h + 1], stride = 16 * b[h + 2], split = 16 * b[h + 5];
		int n = b[h + 8], scales = b[h + 9];
		check(b[h] == 2 && b[h + 7] == rig.count && n == (rig.count + 1) / 2 &&
			groups == n + scales + b[h + 10] && schedule + groups <= first, "Unsupported Deadlocked block.");
		int[] used = new int[3], cursor = new int[3];
		var channels = new (int mode, int offset, int index)[groups * 8];
		int source = start, next = schedule;
		for (int j = 0; j < channels.Length; j++)
		{
			int selector = b[shared + j];
			bool id = j >= n * 8 && j % 4 == 3;
			int mode = id ? 0 : selector & 3;
			check(mode < 3 && (id ? selector < rig.count : selector == (128 | ((used[mode] % 32) << 2) | mode)),
				"Invalid Deadlocked selector.");
			if (used[mode] % 8 == 0)
			{
				check(next < first && b[next++] == load[mode], "Invalid channel load order.");
				if (mode != 2)
				{
					cursor[mode] = source;
					source += 16;
				}
			}
			channels[j] = (mode, cursor[mode], used[mode]++);
			cursor[mode] += 2;
		}
		check(source == shared && (used[2] + 7) / 8 * 16 == split &&
			split + (used[1] + 15) / 16 * 16 == stride, "Deadlocked stream size mismatch.");
		var result = new HeroMotion(b);
		for (int k = 0; k < clip.frames; k++)
		{
			int frame = first + stride * k;
			int channel(int j)
			{
				var (mode, offset, index) = channels[j];
				if (mode == 2) return signed(b, frame + 2 * index);
				return signed(b, offset) + (mode == 1 ? 4 * (sbyte)b[frame + split + index] : 0);
			}
			var key = new HeroKey(rig.count, half(b, 32 + 4 * k), half(b, 34 + 4 * k));
			for (int i = 0; i < rig.count; i++)
			{
				int j = i * 4;
				var q = new Quaternion(channel(j), channel(j + 1), channel(j + 2), channel(j + 3));
				check(q.Length() is >= 23100 and <= 46400, "Invalid Deadlocked rotation.");
				key.rotation[i] = Quaternion.Normalize(q);
			}
			for (int j = n * 8; j < channels.Length; j += 4)
			{
				var v = new Vector3(channel(j), channel(j + 1), channel(j + 2));
				// Each sparse list ends on a pair boundary. An odd list
				// starts with a zero record bearing the following joint ID.
				if (v == Vector3.Zero && j % 8 == 0 && b[shared + j + 3] == b[shared + j + 7]) continue;
				bool scale = j < (n + scales) * 8;
				key.add(scale, b[shared + j + 3] | (scale ? 32768 : 0), v);
			}
			result.keys.Add(key);
		}
		return result;
	}

	internal static byte[] write(HeroRig rig, HeroMotion motion)
	{
		int n = (rig.count + 1) / 2;
		int[] ids(bool scale) => motion.keys.SelectMany(f => f.channels.Keys)
			.Where(x => x.scale == scale).Select(x => x.joint).Distinct().Order().ToArray();
		int[] scales = ids(true), translations = ids(false);
		int groups = n + (scales.Length + 1) / 2 + (translations.Length + 1) / 2;
		var selectors = new byte[groups * 8];
		short[] flatten(HeroKey key)
		{
			short[] values = new short[groups * 8];
			int at = 0;
			foreach (var q in key.rotation)
			{
				float factor = 23170 / MathF.Max(MathF.Max(MathF.Abs(q.X), MathF.Abs(q.Y)), MathF.Max(MathF.Abs(q.Z), MathF.Abs(q.W)));
				values[at++] = pack(q.X * factor); values[at++] = pack(q.Y * factor);
				values[at++] = pack(q.Z * factor); values[at++] = pack(q.W * factor);
			}
			at = n * 8;
			void sparse(int[] list, bool scale)
			{
				if (list.Length % 2 != 0)
				{
					selectors[at + 3] = (byte)list[0];
					at += 4;
				}
				foreach (int id in list)
				{
					Vector3 v = key.channels.TryGetValue((scale, id), out var entry) ? entry.value :
						scale ? new Vector3(4096) : rig.rest[id];
					values[at++] = pack(v.X); values[at++] = pack(v.Y); values[at++] = pack(v.Z);
					selectors[at++] = (byte)id;
				}
			}
			sparse(scales, true);
			sparse(translations, false);
			return values;
		}
		var rows = motion.keys.Select(flatten).ToArray();
		var schedule = new List<byte>();
		var shared = new List<short>();
		var varying = new List<int>();
		int constant = 0, chunk = 0;
		// Absolute shorts for changing components avoid lossy byte deltas.
		for (int j = 0; j < selectors.Length; j++)
		{
			bool id = j >= n * 8 && j % 4 == 3;
			bool changes = !id && rows.Any(row => row[j] != rows[0][j]);
			int index = changes ? varying.Count : constant++;
			if (!id) selectors[j] = (byte)(128 | ((index % 32) << 2) | (changes ? 2 : 0));
			if (index % 8 == 0)
			{
				schedule.Add(load[changes ? 2 : 0]);
				if (!changes)
				{
					chunk = shared.Count;
					shared.AddRange(new short[8]);
				}
			}
			if (changes) varying.Add(j);
			else shared[chunk + index % 8] = rows[0][j];
		}
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		w.Write(motion.bounds);
		w.Write((byte)rows.Length); w.Write(motion.loop); w.Write((ushort)0);
		w.Write(0); w.Write(0); w.Write((32 + 4 * rows.Length + 15) & ~15);
		foreach (var f in motion.keys) { w.Write((ushort)f.ticks); w.Write((ushort)f.time); }
		align(w);
		int block = (int)stream.Position;
		int stride = (varying.Count + 7) / 8;
		w.Write(new byte[]{2,0,(byte)stride,(byte)(shared.Count/8),(byte)groups,(byte)stride,0,
			(byte)rig.count,(byte)n,(byte)((scales.Length+1)/2),(byte)((translations.Length+1)/2),0,0,0,0,0});
		foreach (short v in shared) w.Write(v);
		w.Write(selectors);
		w.Write(schedule.ToArray());
		align(w);
		stream.GetBuffer()[block + 1] = checked((byte)((stream.Position - block) / 16));
		foreach (var row in rows)
		{
			foreach (int j in varying) w.Write(row[j]);
			align(w);
		}
		return stream.ToArray();
	}
}
