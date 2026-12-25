using static System.Buffers.Binary.BinaryPrimitives;
using static HeroRig;
using System.Text.Json;

static class NativeSkin
{
	static string corePath(string path) => Directory.Exists(path) ? Path.Combine(path, "core.bin") : path;

	static HeroRig rig(string profile, string path)
	{
		var b = File.ReadAllBytes(corePath(path));
		check(b.Length >= 72, "Incomplete hero core.");
		return new HeroRig(profile, b);
	}

	static int[] joints(HeroRig source, HeroRig target)
	{
		if (source.count == target.count) return Enumerable.Range(0, source.count).ToArray();
		var map = Enumerable.Repeat(-1, source.count).ToArray();
		int count = source.dl && target.dl ? 69 : 86;
		for (int i = 0; i < count; i++)
		{
			int d = source.dl == target.dl ? i : HeroTransfer.toDl(i);
			if (d < 0) continue;
			map[HeroTransfer.joint(source, source.dl ? d : i)] = HeroTransfer.joint(target, target.dl ? d : i);
		}
		if (source.dl && !target.dl)
		{
			var mp = UyaSkin.jointMap();
			for (int i = 0; i < mp.Length; i++)
				if (mp[i] >= 0) map[HeroTransfer.joint(source, i)] = HeroTransfer.joint(target, mp[i]);
		}
		// Only collapse unmatched joints onto an already mapped ancestor.
		for (int i = 1; i < map.Length; i++)
		{
			if (map[i] >= 0) continue;
			int flags = word(source.core, word(source.core, 24) + 16 * i + 12);
			int parent = source.dl ? flags & 127 : (flags >> 6) & 255;
			check(parent < i, $"Invalid parent for joint {i}.");
			map[i] = map[parent];
		}
		return map;
	}

	internal static int inspectCustom(byte[] core)
	{
		check(core.Length >= 72, "Incomplete character core.");
		int count = core[8], offset = word(core, 24), table = word(core, 0);
		check(count is > 0 and <= 128 && offset >= 72 && offset <= core.Length - count * 16,
			"Missing character bind pose or unsupported joint count.");
		check(core[4] > 0 && table >= 72 && table <= core.Length - 16 * core[4], "Invalid character mesh table.");
		for (int i = 0; i < count; i++)
		{
			int p = offset + 16 * i;
			for (int k = 0; k < 12; k += 4)
				check(float.IsFinite(ReadSingleLittleEndian(core.AsSpan(p + k))), $"Invalid bind pose at joint {i}.");
		}
		return count;
	}

	static int[] customMap(string path, byte[] core, HeroRig dst)
	{
		int count = inspectCustom(core);
		var map = Enumerable.Repeat(-1, count).ToArray();
		using var json = JsonDocument.Parse(File.ReadAllBytes(path));
		check(json.RootElement.ValueKind == JsonValueKind.Object, "Expected a source-to-target joint dictionary.");
		foreach (var entry in json.RootElement.EnumerateObject())
		{
			check(int.TryParse(entry.Name, out int i) && i >= 0 && i < count, $"Invalid source joint {entry.Name}.");
			check(map[i] == -1, $"Duplicate source joint {i}.");
			check(entry.Value.TryGetInt32(out int j) && j >= 0 && j < dst.count, $"Invalid target for source joint {i}.");
			map[i] = j;
		}
		return map;
	}

	internal static int build(string from, string input, string to, string target, string output, string? sourceRig = null, string? mapping = null, bool estimate = false, string? saveMap = null)
	{
		string path = corePath(input);
		check(mapping == null || sourceRig == null, "Custom mappings require a complete character core.");
		check(mapping == null || from is "rac1" or "rac3" or "rac3mp" or "rac4" or "rac4mp", "Unsupported custom source layout.");
		var src = !estimate && mapping == null ? rig(from, sourceRig ?? path) : null;
		var dst = rig(to, target);
		var b = sourceRig == null && src != null ? src.core : File.ReadAllBytes(path);
		bool armor = sourceRig != null;
		check(!armor || from is "rac2" or "rac3", "Separate armor cores require a RAC2 or RAC3 campaign profile.");
		check(b.Length >= 16, "Incomplete skin header.");
		if (armor) check(word(b, 4) == 16, "Expected a mesh-only armor core.");
		int packets = b[armor ? 0 : 4], table = word(b, armor ? 4 : 0);
		check(packets > 0 && table >= 16 && table <= b.Length - packets * 16, "Missing base mesh. Supply an armor core and its hero rig.");
		var map = estimate ? JointMatcher.match(b, from.StartsWith("rac4"), dst)
			: mapping == null ? joints(src!, dst) : customMap(mapping, b, dst);
		if (saveMap != null) JointMatcher.save(saveMap,map);
		int joint(int i) => i < map.Length && map[i] >= 0 ? map[i] : throw new InvalidDataException($"Missing mapping for skin joint {i}.");
		float scale = ReadSingleLittleEndian((src?.core ?? b).AsSpan(36)) / ReadSingleLittleEndian(dst.core.AsSpan(36));
		check(float.IsFinite(scale) && scale > 0, "Invalid model scale.");
		var materials = new List<(int offset, int id)>();
		using var stream = new MemoryStream();
		using var w = new BinaryWriter(stream);
		stream.Position = 32 + packets * 16;
		for (int i = 0; i < packets; i++)
		{
			int p = table + i * 16, a = word(b, p), q = half(b, p + 4);
			int v = word(b, p + 8), flags = word(b, p + 12), size = (flags & 255) * 16;
			check(q > 0 && a >= 0 && a <= b.Length - q * 16 && v >= 0 && v <= b.Length - size && size >= 32, $"Invalid packet {i}.");
			bool wide = from == "rac1";
			int header = wide ? 32 : 16;
			int field(int k) => wide ? word(b, v + k * 4) : half(b, v + k * 2);
			int n = field(0), two = field(1), three = field(2), main = field(3), dup = field(4);
			int total = field(5), offset = field(6), end = wide ? field(7) : size;
			check(new[]{n,two,three,main,dup,total}.All(x => x is >= 0 and <= 255) &&
				total == (flags >>> 24) && total == two + three + main + dup &&
				offset >= header + 2 * (n + dup) && offset % 16 == 0 && end % 16 == 0 &&
				end <= size && offset <= end - 16 * (total - dup) && (!wide || size - end >= total * 4), $"Invalid vertex header in packet {i}.");
			int start = (int)stream.Position;
			w.Write(b, a, q * 16);
			int tags = half(b, p + 6);
			check(tags % 4 == 0 && tags <= q, "Invalid GIF material range.");
			for (int j = 0; j < tags; j += 4)
			{
				int tag = (q - tags + j) * 16;
				check(word(b,a + tag + 40) == 6, "Expected TEX0 register.");
				int id = word(b,a + tag + 32);
				check(id is >= 0 and < 255, "Unsupported texture ID.");
				materials.Add((start + tag, id));
			}
			int vertices = (int)stream.Position;
			int delta = (to == "rac1" ? 32 : 16) - header;
			for (int k = 0; k < 8; k++)
			{
				int value = k switch { 6 => offset + delta, 7 => to == "rac1" ? end + delta : wide ? 0 : field(7), _ => field(k) };
				if (to == "rac1") w.Write(value);
				else w.Write((ushort)value);
			}
			var data = b.AsSpan(v + header, end - header).ToArray();
			for (int k = 0; k < n; k++) data[2*k] = (byte)joint(data[2*k]);
			for (int k = 0; k < total - dup; k++)
			{
				int at = offset - header + k * 16;
				if (k < two || k >= two + three)
					data[at+1] = (byte)((data[at+1] & 1) | (joint(data[at+1] >> 1) << 1));
				if (scale != 1)
					for (int c = at + 10; c < at + 16; c += 2)
						WriteInt16LittleEndian(data.AsSpan(c), pack(signed(data,c) * scale));
			}
			w.Write(data);
			if (to == "rac1")
			{
				if (wide) w.Write(b, v + end, total * 4);
				else for (int k = 0; k < total; k++) w.Write(0x80808080);
				align(w);
			}
			int next = (int)stream.Position, length = (next - vertices) / 16;
			check(length < 256, "Expanded vertex packet exceeds one byte.");
			stream.Position = 32 + i * 16;
			w.Write(start);
			w.Write(word(b, p + 4));
			w.Write(vertices);
			w.Write((flags & ~255) | length);
			stream.Position = next;
		}
		int refs = (int)stream.Position;
		foreach (var m in materials) { w.Write(m.offset); w.Write(m.id); }
		align(w);
		var ids = materials.Select(m => m.id).Distinct().Order().ToArray();
		int textures = (int)stream.Position;
		foreach (int id in ids)
		{
			var png = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!, $"{id}.png"));
			check(png.Length >= 33 && png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) && png[24] == 8 && png[25] == 3, "Expected indexed Wrench PNG.");
			w.Write(id);
			w.Write(png.Length);
			w.Write(ReadInt32BigEndian(png.AsSpan(16)));
			w.Write(ReadInt32BigEndian(png.AsSpan(20)));
			w.Write(png);
			align(w);
		}
		stream.Position = 0;
		w.Write("RSK1"u8);
		w.Write(dst.count);
		w.Write(packets);
		w.Write(refs);
		w.Write(materials.Count);
		w.Write(textures);
		w.Write(ids.Length);
		w.Write(to == "rac1" ? 32 : 16);
		Console.WriteLine($"{from} -> {to}: {packets} packets, {materials.Count} material references, {ids.Length} textures, {stream.Length} bytes.");
		if (output != "-")
		{
			using var file = File.Open(output, FileMode.CreateNew);
			stream.WriteTo(file);
		}
		return 0;
	}
}
