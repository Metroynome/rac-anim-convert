using System.Numerics;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

// Retail Deadlocked Ratchet skin 0x251c -> UYA multiplayer 0x171c.
// Slots 50, 88 and 104 plant both feet. Slot 90 steps out before the hip sway.
static class DeadlockedSquat
{
	static int word(byte[] b, int p) => ReadInt32LittleEndian(b.AsSpan(p, 4));
	static int half(byte[] b, int p) => ReadInt16LittleEndian(b.AsSpan(p, 2));
	static void check(bool ok, string error)
	{
		if (!ok) throw new InvalidDataException(error);
	}

	static int skeleton(byte[] b, int count, string fingerprint)
	{
		check(b.Length >= 72 && b[8] == count, "Wrong joint count.");
		int p = word(b, 24);
		check(p >= 72 && p <= b.Length - 16 * count &&
			Convert.ToHexStringLower(SHA256.HashData(b.AsSpan(p, 16 * count))) == fingerprint,
			"Unrecognized Ratchet joint translations or parents.");
		return p;
	}

	static Quaternion[] decode(byte[] b, int block, int key, out Vector3 pelvis)
	{
		// Two queues of eight signed shorts share the base stream. A third
		// selector takes an absolute short from the current key instead.
		int shared = block + 16, selectors = shared + b[block + 3] * 16;
		int start = block + 16 * (b[block + 1] + key * b[block + 2]);
		int absolute = start, split = start + b[block + 5] * 16, delta = split;
		int[] cursor = new int[2], remaining = new int[2];
		int channel(int index)
		{
			int mode = b[selectors + index] & 3;
			if (mode == 2)
			{
				check(absolute < split, "Short absolute channel stream.");
				absolute += 2;
				return half(b, absolute - 2);
			}
			check(mode < 2, "Unknown Deadlocked rotation selector.");
			if (remaining[mode] == 0)
			{
				check(shared + 16 <= selectors, "Short rotation base stream.");
				cursor[mode] = shared;
				shared += 16;
				remaining[mode] = 8;
			}
			int v = half(b, cursor[mode]);
			cursor[mode] += 2;
			remaining[mode]--;
			if (mode == 0) return v;
			check(delta < start + b[block + 2] * 16, "Short delta stream.");
			return v + 4 * (sbyte)b[delta++];
		}
		var q = new Quaternion[b[block + 7]];
		for (int i = 0; i < q.Length; i++)
		{
			int j = 4 * i;
			var r = new Quaternion(channel(j), channel(j + 1), channel(j + 2), channel(j + 3));
			check(r.Length() is >= 23160 and <= 46350, "Bad Deadlocked rotation.");
			q[i] = Quaternion.Normalize(r);
		}
		pelvis = default;
		if (q.Length == 107)
		{
			// Campaign joints 13 through 50 form the additional head subtree.
			return [.. q[..13], .. q[51..]];
		}
		if (b[block + 9] == 1)
		{
			// Skip padding and the two scale records. Record IDs replace selectors.
			for (int j = 276; j < 292; j++)
				if (j < 280 || j % 4 != 3) channel(j);
			check(b[selectors + 295] == 4, "Missing pelvis translation.");
			pelvis = new(channel(292), channel(293), channel(294));
		}
		return q;
	}

	internal static void pose(Quaternion[] s, Quaternion[] t)
	{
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

	public static byte[] convert(byte[] dl, byte[] uya, int slot = 88)
	{
		int source = slot == 104
			? skeleton(dl, 107, "671e5f25768e5a1a89ef0760266f4b5c83642c1ce7561e02f97a4a9e13affe63")
			: skeleton(dl, 69, "4dc832c6f4941b566e2c2ec43b81a79ee773856b25742ccb7b4d1aaffff084ae");
		int table = skeleton(uya, 86, "015bc4ba807d3ae4f3607ee5ac1e2a54f660ce7612f1ed547e1fdc977ff1c7fb");
		var clip = new Native(dl, "rac4").model().sequences.Single(s => s.slot == slot);
		int p = clip.offset, block = p + word(dl, p + 28);
		byte[] header = slot switch
		{
			104 => [2, 76, 19, 42, 57, 16, 0, 107, 54, 0, 3],
			50 => [2, 56, 10, 33, 38, 6, 0, 69, 35, 0, 3],
			88 => [2, 58, 6, 35, 38, 4, 0, 69, 35, 0, 3],
			90 => [2, 55, 12, 31, 40, 10, 0, 69, 35, 1, 4],
			_ => throw new InvalidDataException("Supported slots are 50, 88, 90 and 104.")
		};
		check(clip.frames == (slot switch { 104 => 51, 50 => 16, 88 => 17, _ => 61 }) && clip.triggers == 0 &&
			dl.AsSpan(block, 11).SequenceEqual(header), "Unexpected retail animation layout.");
		var idle = new Native(uya, "rac3").model().sequences.Single(s => s.slot == 0);
		int rest = word(uya, idle.offset + 28);
		check(idle.layout == "uya-frames" && half(uya, rest + 8) == 688, "Unexpected UYA idle.");
		var t = new Quaternion[86];
		var local = new Vector3[86];
		for (int i = 0; i < 86; i++)
		{
			int r = rest + 16 + i * 8, v = table + 16 * i;
			t[i] = Quaternion.Normalize(new Quaternion(half(uya, r), half(uya, r + 2), half(uya, r + 4), half(uya, r + 6)));
			float axis(int n) => ReadSingleLittleEndian(uya.AsSpan(v + n, 4));
			local[i] = new(axis(0), axis(4), axis(8));
		}
		Vector3 position(int j)
		{
			Vector3 v = default;
			while (j > 0)
			{
				v = local[j] + Vector3.Transform(v, Quaternion.Conjugate(t[j]));
				j = (word(uya, table + 16 * j + 12) >> 6) & 255;
			}
			return v;
		}
		short pack(float f) => checked((short)MathF.Round(f));
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		w.Write(uya, idle.offset, 16);
		w.Write(new byte[] { (byte)clip.frames, 255, 0, 255 });
		w.Write(new byte[8 + clip.frames * 4]);
		Vector3[] anchors = new Vector3[2];
		float height = local[1].Z;
		var tail = t[79];
		// Keep UYA's face and ear corrections from the reference pose.
		var face = new List<byte>();
		int scales = half(uya, rest + 10), translations = half(uya, rest + 14);
		int keptScales = 0;
		for (int i = 0; i < scales + translations; i++)
		{
			int record = rest + 704 + 8 * i;
			int joint = half(uya, record + 6) & 32767;
			if (joint < 9 || joint > 26) continue;
			face.AddRange(uya.AsSpan(record, 8).ToArray());
			if (i < scales) keptScales++;
		}
		for (int k = 0; k < clip.frames; k++)
		{
			var rotations = decode(dl, block, k, out var pelvis);
			pose(rotations, t);
			// Recompute pelvis height from target leg lengths. Compensate
			// for residual foot drift at the two hip sockets.
			local[1] = new(local[1].X, local[1].Y, height);
			Vector3[] correction = new Vector3[2];
			for (int side = 0; side < 2; side++)
			{
				int hip = 67 + 6 * side;
				Vector3 foot = position(hip + 3);
				if (k == 0) anchors[side] = new(foot.X, foot.Y, 10);
				if (slot == 90)
				{
					Vector3 v = default;
					for (int j = side == 0 ? 67 : 62; j > 0; j = dl[source + 16 * j + 12] & 127)
					{
						int offset = source + 16 * j;
						float axis(int n) => ReadSingleLittleEndian(dl.AsSpan(offset + n, 4));
						v = new Vector3(axis(0), axis(4), axis(8)) + Vector3.Transform(v, Quaternion.Conjugate(rotations[j]));
					}
					v += pelvis;
					if (k == 0) anchors[side] = new Vector3(foot.X, foot.Y, 10) - v * 1.4f;
					Vector3 desired = anchors[side] + v * 1.4f;
					desired.Z = MathF.Max(10, desired.Z);
					correction[side] = desired - foot;
				}
				else correction[side] = anchors[side] - foot;
			}
			Vector3 shift = (correction[0] + correction[1]) / 2;
			// Deadlocked has no tail chain. Lift the UYA idle tail just
			// enough to keep its joints above the ground during the squat.
			local[1] += shift;
			float low = 0, high = 1.2f;
			for (int pass = 0; pass < 12; pass++)
			{
				float angle = (low + high) / 2;
				t[79] = tail * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -angle);
				if (Enumerable.Range(79, 7).Min(j => position(j).Z) < 320) low = angle;
				else high = angle;
			}
			t[79] = tail * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -high);
			WriteInt32LittleEndian(stream.GetBuffer().AsSpan(28 + 4 * k), checked((int)stream.Position));
			int timing = p + 32 + 4 * k;
			check(half(dl, timing) > 0, "Invalid key duration.");
			w.Write(1f / half(dl, timing));
			w.Write((ushort)half(dl, timing + 2));
			w.Write((ushort)((688 + face.Count + 24 + 15) / 16));
			w.Write((ushort)688);
			w.Write((ushort)keptScales);
			w.Write((ushort)(688 + 8 * keptScales));
			w.Write((ushort)(face.Count / 8 - keptScales + 3));
			foreach (var rotation in t)
			{
				var r = Quaternion.Normalize(rotation);
				w.Write(pack(32767 * r.X)); w.Write(pack(32767 * r.Y));
				w.Write(pack(32767 * r.Z)); w.Write(pack(32767 * r.W));
			}
			void translation(int id, Vector3 v)
			{
				w.Write(pack(v.X)); w.Write(pack(v.Y)); w.Write(pack(v.Z)); w.Write((ushort)id);
			}
			w.Write(face.ToArray(), 0, 8 * keptScales);
			translation(1, local[1]);
			w.Write(face.ToArray(), 8 * keptScales, face.Count - 8 * keptScales);
			for (int side = 0; side < 2; side++)
			{
				int hip = 67 + 6 * side;
				translation(hip, local[hip] + Vector3.Transform(correction[side] - shift, t[1]));
			}
			while (stream.Position % 16 != 0) w.Write((byte)0);
		}
		byte[] result = stream.ToArray();
		new Native(result, "rac3").standalone();
		return result;
	}
}
