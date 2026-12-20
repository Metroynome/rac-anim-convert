using System.Numerics;
using static HeroRig;

static class HeroTransfer
{
	// Multiplayer indices into the matching campaign hierarchy.
	static readonly int[] uya = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 18, 21, 22, 23, 24, 29, 30, 32, 41, 42, 43, 44, 45, 46, 49, 50, .. Enumerable.Range(52, 59)];
	static int joint(HeroRig r, int j) => r.count switch
	{
		111 => uya[j],
		107 when j >= 13 => j + 38,
		_ => j
	};

	// Put collapsed rotations on the primary joint and leave extra pivots neutral.
	static int toDl(int i)
	{
		if (i == 0) return 0;
		if (i == 1) return 4;
		if (i <= 8) return i + 4;
		if (i is >= 67 and <= 71) return i - 3;
		if (i is >= 73 and <= 77) return i - 14;
		if (i < 27 || i >= 67) return -1;
		int j = (i - 27) % 20;
		return j == 19 ? -1 : (i < 47 ? 35 : 13) + j + (j < 2 ? 0 : j < 5 ? 1 : 2);
	}

	static Vector3 position(HeroRig r, HeroKey f, int j) =>
		f.channels.TryGetValue((false, j), out var entry) ? entry.value : r.rest[j];

	static Vector3 ankle(HeroRig r, HeroKey f, int side)
	{
		int j = joint(r, r.dl ? 67 - 5 * side : 70 + 6 * side);
		var v = Vector3.Zero;
		while (j > 0)
		{
			v = position(r, f, j) + Vector3.Transform(v, Quaternion.Conjugate(f.rotation[j]));
			int parent = word(r.core, word(r.core, 24) + 16 * j + 12);
			int next = r.dl ? parent & 127 : (parent >> 6) & 255;
			check(next < j, "Unexpected leg hierarchy.");
			j = next;
		}
		return v;
	}

	static HeroMotion transfer(HeroRig a, HeroMotion motion, HeroRig b, HeroKey? reference)
	{
		if (a.count == b.count) return motion;
		bool cross = a.dl != b.dl;
		float ratio = cross ? b.rest[0].Z / a.rest[0].Z : 1;
		var map = new Dictionary<int, int>();
		for (int i = 0; i < (cross || !a.dl ? 86 : 69); i++)
		{
			int d = cross ? toDl(i) : i;
			if (d >= 0) map.Add(joint(a, a.dl ? d : i), joint(b, b.dl ? d : i));
		}
		var result = new HeroMotion(new byte[16], motion.loop);
		for (int i = 0; i < 16; i += 4)
			System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(result.bounds.AsSpan(i), System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(motion.bounds.AsSpan(i)) * ratio);
		reference ??= cross && b.name == "rac3mp" ? b.read(b.input("@0")).keys[0] : null;
		var matched = map.Values.ToHashSet();
		foreach (var f in motion.keys)
		{
			var t = new HeroKey(b.count, f.ticks, f.time);
			foreach (var (src, dst) in map) t.rotation[dst] = f.rotation[src];
			if (cross && a.dl)
			{
				var s = Enumerable.Range(0, 69).Select(i => f.rotation[joint(a, i)]).ToArray();
				var q = Enumerable.Repeat(Quaternion.Identity, 86).ToArray();
				DeadlockedSquat.pose(s, q);
				for (int i = 0; i < 86; i++) t.rotation[joint(b, i)] = Quaternion.Normalize(q[i]);
			}
			if (reference != null)
			{
				for (int j = 0; j < b.count; j++)
					if (!matched.Contains(j)) t.rotation[j] = reference.rotation[j];
				foreach (var (key, value) in reference.channels)
					if (!matched.Contains(key.joint)) t.channels.Add(key, value);
			}
			foreach (var ((scale, j), (v, flag)) in f.channels)
			{
				if (map.TryGetValue(j, out int dst))
					t.add(scale, dst | flag, scale ? v : b.rest[dst] + (v - a.rest[j]) * ratio);
			}
			if (cross)
			{
				// Move the pelvis to preserve the ankle midpoint without stretching either leg.
				Vector3 delta(int side) => ankle(a, f, side) * ratio - ankle(b, t, side);
				int hip = b.dl ? 4 : 1;
				t.channels[(false, hip)] = (position(b, t, hip) + (delta(0) + delta(1)) / 2, 0);
			}
			result.keys.Add(t);
		}
		return result;
	}

	static byte[] encode(HeroRig a, HeroMotion source, HeroRig b, HeroKey? reference = null)
	{
		var expected = transfer(a, source, b, reference);
		var data = b.write(expected);
		var actual = b.read(data);
		check(expected.keys.Count == actual.keys.Count && expected.loop == actual.loop, "Sequence mismatch.");
		for (int i = 0; i < expected.keys.Count; i++)
		{
			var x = expected.keys[i];
			var y = actual.keys[i];
			check(x.time == y.time && x.ticks == y.ticks, "Timing mismatch.");
			for (int j = 0; j < b.count; j++)
				check(Math.Abs(Quaternion.Dot(x.rotation[j], y.rotation[j])) > 0.9998f, "Rotation mismatch.");
			foreach (var (key, value) in x.channels)
				check(y.channels.TryGetValue(key, out var v) && Vector3.Distance(value.value, v.value) <= 1, "Channel mismatch.");
		}
		return data;
	}

	internal static void convert(string from, string core, string clip, string to, string target, string output, string? reference)
	{
		var a = new HeroRig(from, File.ReadAllBytes(core));
		var b = new HeroRig(to, File.ReadAllBytes(target));
		var pose = reference == null ? null : b.read(b.input(reference)).keys[0];
		var data = encode(a, a.read(a.input(clip)), b, pose);
		using var file = File.Open(output, FileMode.CreateNew);
		file.Write(data);
	}

	internal static int test(string from, string core, string folder, string to, string target)
	{
		var a = new HeroRig(from, File.ReadAllBytes(core));
		var b = new HeroRig(to, File.ReadAllBytes(target));
		IEnumerable<string> files = folder == "@all" ?
			new Native(a.core, a.dl ? "rac4" : "rac3").model().sequences.Select(x => "@" + x.slot) :
			Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories)
				.Where(x => Path.GetFileName(Path.GetDirectoryName(x)) == "ratchet_seqs");
		int ok = 0, failed = 0;
		var errors = new HashSet<string>();
		foreach (var path in files)
		{
			try { encode(a, a.read(a.input(path)), b); ok++; }
			catch (Exception e) when (e is InvalidDataException or OverflowException or ArgumentException)
			{
				if (errors.Add(e.Message)) Console.Error.WriteLine($"{path} {e.Message}");
				failed++;
			}
		}
		Console.WriteLine($"{from} -> {to}  {ok} passed, {failed} failed");
		return failed == 0 && ok > 0 ? 0 : 2;
	}
}
