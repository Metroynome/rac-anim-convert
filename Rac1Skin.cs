using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;
using static HeroRig;

static class Rac1Skin
{
	// Test bundle layout: 23 relative packet entries followed by VIF and
	// vertex streams, then the indexed image and palette in USK1 order.
	const int packetCount = 23;

	internal static int build(string source, string target, string output)
	{
		var b = File.ReadAllBytes(source);
		check(Convert.ToHexStringLower(SHA256.HashData(b)) == "eee3e41c5f283edf2d5165df8c04abae63b95882107f67db61f49218c6e56c72",
			"Expected the verified USK1 test bundle.");
		var rig = new HeroRig("rac1", File.ReadAllBytes(target));
		check(word(rig.core, 36) == 0x3e155555, "Unexpected RAC1 vertex scale.");
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		stream.Position = packetCount * 16;
		for (int i = 0; i < packetCount; i++)
		{
			int p = 32 + i * 16, a = word(b, p), q = half(b, p + 4);
			int v = word(b, p + 8), flags = word(b, p + 12);
			int n = half(b, v), two = half(b, v + 2), three = half(b, v + 4);
			int count = two + three + half(b, v + 6);
			int total = half(b, v + 10), offset = half(b, v + 12);
			int size = (flags & 255) * 16;
			int length = size / 16 + 1 + (total + 3) / 4;
			check(length < 256 && total == (flags >>> 24) && count + half(b, v + 8) == total,
				"Invalid vertex counts.");
			int start = (int)stream.Position;
			stream.Position = i * 16;
			w.Write(start);
			w.Write(q);
			w.Write(start + q * 16);
			w.Write((flags & ~255) | length);
			stream.Position = start;
			w.Write(b, a, q * 16);

			// RAC1 uses eight 32-bit fields and a separate vertex color stream.
			for (int j = 0; j < 6; j++) w.Write((int)half(b, v + 2 * j));
			w.Write(offset + 16);
			w.Write(size + 16);
			for (int k = 0; k < n; k++)
			{
				int index = v + 16 + 2 * k;
				b[index] = (byte)HeroTransfer.joint(rig, b[index]);
			}
			for (int k = 0; k < count; k++)
			{
				if (k >= two && k < two + three) continue;
				int index = v + offset + k * 16 + 1;
				b[index] = (byte)((b[index] & 1) | (HeroTransfer.joint(rig, b[index] >> 1) << 1));
			}
			w.Write(b, v + 16, size - 16);
			for (int k = 0; k < total; k++) w.Write(0x80808080);
			align(w);
		}
		Console.WriteLine($"RAC1 base mesh: {stream.Length} bytes, {packetCount} packets.");
		w.Write(b, b.Length - 0x4400, 0x4400);
		if (output != "-")
		{
			using var file = File.Open(output, FileMode.CreateNew);
			stream.WriteTo(file);
		}
		return 0;
	}
}
