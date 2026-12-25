using System.Numerics;
using static HeroRig;

static class HeroTransfer
{
	// Multiplayer indices into the matching campaign hierarchy.
	static readonly int[] uya = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 18, 21, 22, 23, 24, 29, 30, 32, 41, 42, 43, 44, 45, 46, 49, 50, .. Enumerable.Range(52, 59)];
	internal static int joint(HeroRig r, int j) => r.count switch
	{
		111 => uya[j],
		107 when j >= 13 => j + 38,
		_ => j
	};

	// Put collapsed rotations on the primary joint and leave extra pivots neutral.
	internal static int toDl(int i)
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

	static void fromDl(HeroRig source, HeroKey frame, Quaternion[] t)
	{
		var s = Enumerable.Range(0, 69).Select(i => frame.rotation[joint(source, i)]).ToArray();
		// Stored rotations are inverse local rotations, so children multiply first.
		t[0] = s[0];
		t[1] = s[4] * s[3] * s[2] * s[1];
		t[2] = s[6] * s[5];
		for (int i = 3; i <= 8; i++) t[i] = s[i + 4];
		void arm(int a, int b)
		{
			t[b] = s[a];
			t[b + 1] = s[a + 2] * s[a + 1];
			for (int j = 2; j <= 4; j++) t[b + j] = s[a + j + 1];
			for (int j = 0; j < 12; j++)
				t[b + 5 + j] = j % 3 == 0 ? s[a + 7 + j] * s[a + 6] : s[a + 7 + j];
			t[b + 17] = s[a + 19];
			t[b + 18] = s[a + 21] * s[a + 20];
			t[b + 19] = Quaternion.Identity;
		}
		arm(13, 47);
		arm(35, 27);
		Array.Copy(s, 59, t, 73, 5);
		Array.Copy(s, 64, t, 67, 5);
		t[72] = t[78] = Quaternion.Identity;
	}

	static Vector3 position(HeroRig r, HeroKey f, int j) =>
		f.channels.TryGetValue((false, j), out var entry) ? entry.value : r.rest[j];

	static Vector3 ankle(HeroRig r, HeroKey f, int side) =>
		jointPosition(r, f, joint(r, r.dl ? 67 - 5 * side : 70 + 6 * side));

	static Vector3 jointPosition(HeroRig r, HeroKey f, int j, bool bindOffsets = false)
	{
		var v = Vector3.Zero;
		while (j > 0)
		{
			v = (bindOffsets ? r.rest[j] : position(r, f, j)) + Vector3.Transform(v, Quaternion.Conjugate(f.rotation[j]));
			int parent = word(r.core, word(r.core, 24) + 16 * j + 12);
			int next = r.dl ? parent & 127 : (parent >> 6) & 255;
			check(next < j, "Unexpected joint hierarchy.");
			j = next;
		}
		return v;
	}

	// Compatibility presets use UYA's idle bounds and face, with planted
	// feet or a scaled foot path for actions that take a step.
	internal static byte[] uyaPreset(HeroRig source, HeroRig target, int slot, bool followSteps = false)
	{
		var motion = source.read(source.input($"@{slot}"));
		var idle = target.read(target.input("@0"));
		var reference = idle.keys[0];
		var result = new HeroMotion(idle.bounds, 255);
		var anchors = new Vector3[2];
		var correction = new Vector3[2];
		var pelvis = target.rest[1];
		foreach (var frame in motion.keys)
		{
			check(frame.ticks > 0, "Invalid key duration.");
			var key = new HeroKey(target.count, frame.ticks, frame.time);
			var rotations = key.rotation;
			reference.rotation.CopyTo(rotations, 0);
			fromDl(source, frame, rotations);
			foreach (var (channel, value) in reference.channels)
				if (channel.joint is >= 9 and <= 26) key.channels.Add(channel, value);

			pelvis.Z = target.rest[1].Z;
			key.channels[(false, 1)] = (pelvis, 0);
			for (int side = 0; side < 2; side++)
			{
				var foot = ankle(target, key, side);
				var path = Vector3.Zero;
				if (followSteps)
				{
					var offset = frame.channels.GetValueOrDefault((false, 4)).value;
					path = (jointPosition(source, frame, joint(source, 67 - 5 * side), true) + offset) * 1.4f;
				}
				if (result.keys.Count == 0) anchors[side] = new Vector3(foot.X, foot.Y, 10) - path;
				var desired = anchors[side] + path;
				desired.Z = MathF.Max(10, desired.Z);
				correction[side] = desired - foot;
			}
			var shift = (correction[0] + correction[1]) / 2;
			pelvis += shift;
			key.channels[(false, 1)] = (pelvis, 0);
			for (int side = 0; side < 2; side++)
			{
				int hip = 67 + 6 * side;
				key.add(false, hip, target.rest[hip] + Vector3.Transform(correction[side] - shift, rotations[1]));
			}
			liftTail(target, key);
			for (int i = 0; i < rotations.Length; i++) rotations[i] = Quaternion.Normalize(rotations[i]);
			result.keys.Add(key);
		}
		var data = target.write(result);
		target.read(data);
		return data;
	}

	static void liftTail(HeroRig target, HeroKey key)
	{
		// Deadlocked has no tail. Find the smallest lift that clears the ground.
		var tail = key.rotation[79];
		float low = 0, high = 1.2f;
		for (int pass = 0; pass < 12; pass++)
		{
			float angle = (low + high) / 2;
			key.rotation[79] = tail * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -angle);
			if (Enumerable.Range(79, 7).Min(j => jointPosition(target, key, j).Z) < 320) low = angle;
			else high = angle;
		}
		key.rotation[79] = tail * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -high);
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
				var q = Enumerable.Repeat(Quaternion.Identity, 86).ToArray();
				fromDl(a, f, q);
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
		if (output == "-") return;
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
