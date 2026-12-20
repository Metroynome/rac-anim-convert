using System.Numerics;
using static System.Buffers.Binary.BinaryPrimitives;

// Reconstructed prop motion for Deadlocked campaign slot 104.
// Both input and output animation tables use standalone UYA frame offsets.
static class WrenchFlip
{
	static int word(byte[] b, int p) => ReadInt32LittleEndian(b.AsSpan(p, 4));
	static short half(byte[] b, int p) => ReadInt16LittleEndian(b.AsSpan(p, 2));
	static Quaternion rotation(byte[] b, int p) => Quaternion.Normalize(
		new Quaternion(half(b, p), half(b, p + 2), half(b, p + 4), half(b, p + 6)));
	static Vector3 rest(byte[] b, int j)
	{
		int p = word(b, 24) + 16 * j;
		float axis(int i) => ReadSingleLittleEndian(b.AsSpan(p + i, 4));
		return new(axis(0), axis(4), axis(8));
	}

	static (Vector3 position, Quaternion basis) hand(byte[] hero, byte[] body, int key)
	{
		int f = word(body, 28 + key * 4);
		Vector3 point = default;
		Quaternion basis = Quaternion.Identity;
		for (int j = 31; j > 0; j = (word(hero, word(hero, 24) + 16 * j + 12) >> 6) & 255)
		{
			Vector3 v = rest(hero, j);
			for (int i = 0; i < half(body, f + 14); i++)
			{
				int t = f + 16 + half(body, f + 12) + 8 * i;
				if ((half(body, t + 6) & 32767) == j)
					v = new(half(body, t), half(body, t + 2), half(body, t + 4));
			}
			var r = Quaternion.Conjugate(rotation(body, f + 16 + 8 * j));
			point = v + Vector3.Transform(point, r);
			basis = r * basis;
		}
		return (point, basis);
	}

	public static byte[] convert(byte[] hero, byte[] body, byte[] wrench)
	{
		var model = new Native(wrench, "rac3").model();
		var idle = model.sequences.Single(s => s.slot == 1);
		int frame = word(wrench, idle.offset + 28);
		if (model.joints != 13 || idle.frames != 1 || half(wrench, frame + 8) != 104 ||
			half(wrench, frame + 10) != 0 || half(wrench, frame + 14) != 0 || body[16] != 51)
			throw new InvalidDataException("Expected UYA wrench 0x18ab and slot 104 body motion.");
		const int release = 11, caught = 29;
		var root = Quaternion.Conjugate(rotation(wrench, frame + 16));
		var grip = rest(wrench, 1);
		float ratio = rest(wrench, 0).Z / rest(hero, 0).Z;
		var pivot = new Vector3(0, 0, 1100);
		(Vector3 center, Quaternion basis) attached(int k)
		{
			var wrist = hand(hero, body, k);
			var basis = wrist.basis * root;
			return (wrist.position * ratio + Vector3.Transform(grip + pivot, basis), basis);
		}
		var from = attached(release);
		var to = attached(caught);
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);
		writer.Write(wrench, idle.offset, 16);
		writer.Write(body, 16, 12);
		writer.Write(new byte[51 * 4]);
		while (stream.Position % 16 != 0) writer.Write((byte)0);
		short pack(float v) => checked((short)MathF.Round(v));
		for (int k = 0; k < 51; k++)
		{
			Vector3 offset = grip;
			Quaternion local = Quaternion.Identity;
			if (k > release && k < caught)
			{
				float t = (k - release) / (float)(caught - release);
				var center = Vector3.Lerp(from.center, to.center, t) + Vector3.UnitZ * (4 * t * (1 - t) * 5400);
				var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Tau * t);
				var world = spin * Quaternion.Slerp(from.basis, to.basis, t);
				var wrist = hand(hero, body, k);
				var inverse = Quaternion.Inverse(wrist.basis * root);
				local = Quaternion.Normalize(inverse * world);
				offset = Vector3.Transform(center - wrist.position * ratio, inverse) - Vector3.Transform(pivot, local);
			}
			int pos = (int)stream.Position;
			WriteInt32LittleEndian(stream.GetBuffer().AsSpan(28 + 4 * k), pos);
			writer.Write(body, word(body, 28 + 4 * k), 6);
			writer.Write(wrench, frame + 6, 8);
			writer.Write((ushort)1);
			writer.Write(wrench, frame + 16, 8);
			var r = Quaternion.Conjugate(local);
			writer.Write(pack(r.X * 32767)); writer.Write(pack(r.Y * 32767));
			writer.Write(pack(r.Z * 32767)); writer.Write(pack(r.W * 32767));
			writer.Write(wrench, frame + 32, 88);
			writer.Write(pack(offset.X)); writer.Write(pack(offset.Y)); writer.Write(pack(offset.Z));
			writer.Write((ushort)1);
		}
		var result = stream.ToArray();
		new Native(result, "rac3").standalone();
		return result;
	}
}
