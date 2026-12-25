using System.IO.Compression;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;
using static HeroRig;

static class UyaSkin
{
	// Only the retail multiplayer Ratchet layout has been checked.
	const int packets = 30;
	const int start = 0x9d880;
	const int end = 0xaaf70;

	// Forge preserves the PS2 palette order and alpha range. Wrench normalizes both.
	static byte swapClut(int i) => (byte)((i & ~24) | ((i & 8) << 1) | ((i & 16) >> 1));

	static byte[] texture(string path)
	{
		var b = File.ReadAllBytes(path);
		string hash = Convert.ToHexStringLower(SHA256.HashData(b));
		bool forge = hash == "44b2c60705f5ed0e71e77ed455e853d84ac11aac3464e9df7f1d7e61003a607a";
		check(forge || hash == "02fea131aa5b79b08ec5a7409b0a6eb3f3455a49dab1a6c2b488935c6071b2d2",
			"Expected the indexed 256x256 Wrench or Forge export of Deadlocked skin 9500.");
		var output = new byte[1024 + 128 * 128];
		using var stream = new MemoryStream();
		for (int i = 3; i < 1024; i += 4) output[i] = 128;
		for (int p = 8; p < b.Length;)
		{
			int n = ReadInt32BigEndian(b.AsSpan(p));
			var tag = b.AsSpan(p + 4, 4);
			var data = b.AsSpan(p + 8, n);
			if (tag.SequenceEqual("IDAT"u8)) stream.Write(data);
			if (tag.SequenceEqual("PLTE"u8) || tag.SequenceEqual("tRNS"u8))
			{
				bool alpha = tag[0] == 't';
				for (int i = 0; i < (alpha ? n : n / 3); i++)
				{
					int slot = forge ? i : swapClut(i);
					if (alpha) output[4 * slot + 3] = forge ? data[i] : (byte)((data[i] + 1) / 2);
					else data.Slice(i * 3, 3).CopyTo(output.AsSpan(slot * 4));
				}
			}
			p += n + 12;
		}
		stream.Position = 0;
		using var z = new ZLibStream(stream, CompressionMode.Decompress);
		var row = new byte[257];
		for (int y = 0; y < 256; y++)
		{
			z.ReadExactly(row);
			check(row[0] == 0, "Unexpected PNG filter.");
			if ((y & 1) == 0)
				for (int x = 0; x < 128; x++) output[1024 + y * 64 + x] = forge ? swapClut(row[1 + x * 2]) : row[1 + x * 2];
		}
		return output;
	}

	internal static int[] jointMap()
	{
		var map = new int[69];
		Array.Fill(map, -1);
		for (int i = 0; i < 86; i++)
		{
			int joint = HeroTransfer.toDl(i);
			if (joint >= 0) map[joint] = i;
		}
		// Collapsed spine, forearm and palm pivots follow the closest UYA joint.
		foreach (var (j, parent) in new (int, int)[]{(1,0),(2,0),(3,4),(5,6),(15,14),(19,18),(34,33),
			(37,36),(41,40),(56,55),(57,0),(58,0)}) map[j] = map[parent];
		return map;
	}

	internal static int build(string folder, string target, string output)
	{
		var b = File.ReadAllBytes(Path.Combine(folder, "core.bin"));
		check(b.Length < 9 || b[8] != 86, "This is an 86-joint source. For a RAC1 target use skin-rac1. For other targets use skin-convert.");
		var source = new HeroRig("rac4mp", b);
		var dest = new HeroRig("rac3mp", File.ReadAllBytes(target));
		check(Convert.ToHexStringLower(SHA256.HashData(b)) is "eea8cac528cf2e1699d5377acf58acd66755d598e4b9ed46129f49921ea35a0e" or "27b92a42707e746c85ad12a95fd913dd89e9991d5f976ee009507591c2fd29a7",
			"Unsupported packet layout. Expected retail multiplayer 9500.");
		// USK1 keeps all packets for relocation but only draws the base range.
		check(b[4] == 23 && b[5] == 0 && b[6] == 0 && b[7] == 23,
			"Unexpected base, low detail or metal packet range.");
		var map = jointMap();
		int remap(int j)
		{
			check(j < map.Length && map[j] >= 0, $"Unmapped joint {j}.");
			return map[j];
		}

		float ratio = ReadSingleLittleEndian(b.AsSpan(36)) / ReadSingleLittleEndian(dest.core.AsSpan(36));
		using var result = new MemoryStream();
		using var w = new BinaryWriter(result);
		int offset = 32 + packets * 16;
		w.Write("USK1"u8);
		w.Write(packets);
		for (int i = 0; i < 6; i++)
		{
			int gif = word(b, word(b, 32) + 16 * i + 12) & int.MaxValue;
			w.Write(gif + 0x30 - start + offset);
			// Runtime GIF layout stores the material index before the original tag.
			WriteInt32LittleEndian(b.AsSpan(gif + 20), word(b, gif + 16));
			WriteInt32LittleEndian(b.AsSpan(gif + 16), -1);
			WriteInt32LittleEndian(b.AsSpan(gif + 32), 0x0c000000);
		}
		for (int i = 0; i < packets; i++)
		{
			int p = word(b, 0) + 16 * i, v = word(b, p + 8);
			w.Write(word(b, p) - start + offset);
			w.Write(half(b, p + 4));
			w.Write(v - start + offset);
			w.Write(word(b, p + 12));
			for (int k = 0; k < half(b, v); k++)
			{
				int index = v + 16 + k * 2;
				b[index] = (byte)remap(b[index]);
			}
			int two = half(b, v + 2), three = half(b, v + 4), count = two + three + half(b, v + 6);
			for (int k = 0; k < count; k++)
			{
				int at = v + half(b, v + 12) + 16 * k;
				// Three-way vertices store a VU address in the same bits.
				if (k < two || k >= two + three)
					b[at + 1] = (byte)((b[at + 1] & 1) | (remap(b[at + 1] >> 1) << 1));
				for (int c = at + 10; c < at + 16; c += 2)
					WriteInt16LittleEndian(b.AsSpan(c), pack(signed(b, c) * ratio));
			}
		}
		w.Write(b, start, end - start);
		string png = Path.Combine(folder, "0.png");
		w.Write(texture(File.Exists(png) ? png : Path.Combine(folder, "Textures", "9500-0.png")));
		var data = result.ToArray();
		uint hash = 2166136261;
		foreach (byte x in data) hash = unchecked((hash ^ x) * 16777619);
		Console.WriteLine($"Skin {data.Length} bytes, checksum 0x{hash:x8}");
		if (output != "-")
		{
			using var file = File.Open(output, FileMode.CreateNew);
			file.Write(data);
		}
		return 0;
	}
}
