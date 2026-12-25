using System.Xml.Linq;
using System.Globalization;
using System.Text.Json;
using static HeroRig;
using static System.Buffers.Binary.BinaryPrimitives;

static class Mesh
{
	record Part(float[][] positions, int[] indices, float[][]? uvs, int material, int lod,
		int part, int[]? joints, float[][]? weights, float[][]? normals, string? groupName = null, float[][]? colors = null, bool transparent = false)
	{
		public int[]? joints { get; set; } = joints;
	}
	record Model(Part[] meshes, int? defaultLod = null, string? game = null,
		string? upAxis = null, JsonElement? materials = null, JsonElement? skeleton = null, float? skeletonScale = null);

	static int detail(string? name) => name?.Contains("low_lod", StringComparison.OrdinalIgnoreCase) == true ? 1 : 0;

	static bool attachment(string? name) =>
		name?.StartsWith("bangle_", StringComparison.OrdinalIgnoreCase) == true ||
		name?.StartsWith("metal_", StringComparison.OrdinalIgnoreCase) == true ||
		name?.StartsWith("moby_metal", StringComparison.OrdinalIgnoreCase) == true;

	// Wrench exports each draw packet as a glTF primitive. Joint indices are
	// global, unlike the small palettes in the two handheld viewer formats.
	static Model wrench(byte[] b)
	{
		check(b.Length >= 28 && word(b, 0) == 0x46546c67 && word(b, 4) == 2 && word(b, 8) == b.Length &&
			word(b, 16) == 0x4e4f534a, "Expected a Wrench GLB.");
		int length = word(b, 12);
		using var doc = JsonDocument.Parse(b.AsMemory(20, length));
		var root = doc.RootElement;
		int start = checked(28 + length);
		check(word(b, start - 4) == 0x004e4942 && word(b, start - 8) == b.Length - start, "Invalid binary chunk.");
		static int opt(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetInt32() : 0;
		float[][] data(JsonElement id, string type, int dim)
		{
			var a = root.GetProperty("accessors")[id.GetInt32()];
			var view = root.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
			check(opt(view, "buffer") == 0 && !a.TryGetProperty("sparse", out _) &&
				a.GetProperty("type").GetString() == type, "Unsupported accessor.");
			int kind = opt(a, "componentType"), count = opt(a, "count");
			int size = kind switch { 5121 => 1, 5123 => 2, 5125 or 5126 => 4, _ => throw new InvalidDataException("Component type.") };
			int stride = opt(view, "byteStride");
			if (stride == 0) stride = dim * size;
			int offset = opt(a, "byteOffset"), baseOffset = opt(view, "byteOffset"), bytes = opt(view, "byteLength");
			check(count > 0 && count <= 1000000 && stride >= size * dim && offset >= 0 && baseOffset >= 0 &&
				(long)start + baseOffset + bytes <= b.Length && offset + (long)(count - 1) * stride + size * dim <= bytes, "Accessor outside buffer.");
			bool norm = a.TryGetProperty("normalized", out var n) && n.GetBoolean();
			float value(int p) => kind switch
			{
				5121 => b[p] / (norm ? 255f : 1),
				5123 => half(b, p) / (norm ? 65535f : 1),
				5125 => ReadUInt32LittleEndian(b.AsSpan(p)),
				_ => ReadSingleLittleEndian(b.AsSpan(p))
			};
			return Enumerable.Range(0, count).Select(i => Enumerable.Range(0, dim)
				.Select(j => value(start + baseOffset + offset + i * stride + j * size)).ToArray()).ToArray();
		}
		var parts = new List<Part>();
		int group = 0;
		foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
		{
			var label = mesh.TryGetProperty("name", out var name) ? name.GetString() : null;
			foreach (var p in mesh.GetProperty("primitives").EnumerateArray())
			{
				var a = p.GetProperty("attributes");
				var xyz = data(a.GetProperty("POSITION"), "VEC3", 3);
				var ix = data(p.GetProperty("indices"), "SCALAR", 1).Select(v => checked((int)v[0])).ToArray();
				int mode = p.TryGetProperty("mode", out var modeId) ? modeId.GetInt32() : 4;
				check(mode is 4 or 5, "Expected triangles or strips.");
				var triangles = new List<int>();
				for (int i = 2; i < ix.Length; i += mode == 5 ? 1 : 3)
				{
					int x = ix[i - 2], y = ix[i - 1], z = ix[i];
					if (mode == 5 && (i & 1) != 0) (x, y) = (y, x);
					if (x != y && y != z && z != x) triangles.AddRange([x, y, z]);
				}
				float[][]? attr(string k, int dim) => a.TryGetProperty(k, out var id) ? data(id, "VEC" + dim, dim) : null;
				var joints = attr("JOINTS_0", 4);
				var weights = attr("WEIGHTS_0", 4);
				int[]? palette = null;
				if (joints != null && weights != null)
				{
					check(joints.Length == weights.Length, "Joint count mismatch.");
					palette = joints.SelectMany(v => v).Select(v => checked((int)v)).Distinct().ToArray();
					for (int i = 0; i < weights.Length; i++)
					{
						var row = new float[palette.Length];
						for (int k = 0; k < 4; k++) row[Array.IndexOf(palette, (int)joints[i][k])] += weights[i][k];
						weights[i] = row;
					}
				}
				parts.Add(new(xyz, triangles.ToArray(), attr("TEXCOORD_0", 2), opt(p, "material"),
					detail(label),
					group, palette, weights, attr("NORMAL", 3), label));
			}
			group++;
		}
		return new(parts.ToArray());
	}

	// Older Wrench exports have one shared index for position, UV and normal.
	static Model collada(byte[] data)
	{
		var doc = XDocument.Load(new MemoryStream(data));
		var ns = doc.Root!.Name.Namespace;
		check(!doc.Descendants(ns + "skin").Any(), "Controller skins require a GLB export.");
		var parts = new List<Part>();
		int group = 0;
		foreach (var mesh in doc.Descendants(ns + "mesh"))
		{
			float[][] stream(string suffix, int dim)
			{
				var source = mesh.Elements(ns + "source").Single(e => ((string?)e.Attribute("id"))?.EndsWith("_" + suffix) == true);
				var values = source.Element(ns + "float_array")!.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				check(values.Length % dim == 0, "Incomplete attribute array.");
				return values.Select(x => float.Parse(x, CultureInfo.InvariantCulture)).Chunk(dim).ToArray();
			}
			var label = (string?)mesh.Parent?.Attribute("name") ?? (string?)mesh.Parent?.Attribute("id");
			var xyz = stream("positions", 3);
			var normals = stream("normals", 3);
			var uv = stream("texcoords", 2);
			foreach (var t in mesh.Elements(ns + "triangles"))
			{
				check(t.Elements(ns + "input").All(e => (int?)e.Attribute("offset") == 0), "Split COLLADA indices.");
				var ix = t.Elements(ns + "p").SelectMany(e => e.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
					.Select(int.Parse).ToArray();
				check(ix.Length == 3 * (int)t.Attribute("count")!, "Invalid triangle count.");
				if (ix.Length == 0) continue;
				int material = int.Parse(t.Attribute("material")!.Value.Split('_')[^1]);
				parts.Add(new(xyz, ix, uv, material, detail(label), group, null, null, normals, label));
			}
			group++;
		}
		return new(parts.ToArray());
	}

	internal static int convert(string from, string path, string to, string mapping, string output, bool allParts, byte[]? decoded = null)
	{
		check(Motion.games.Contains(from) && Motion.games.Contains(to), "Expected rac1 through rac6.");
		byte[]? input = decoded ?? (path == "-" ? null : File.ReadAllBytes(path));
		var model = path.EndsWith(".dae", StringComparison.OrdinalIgnoreCase) ? collada(input!) : path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) ? wrench(input!) :
			input == null ? JsonSerializer.Deserialize<Model>(Console.OpenStandardInput()) : JsonSerializer.Deserialize<Model>(input);
		if (model?.meshes is not { Length: > 0 }) throw new InvalidDataException("Empty mesh.");
		check(model.game == null || model.game == from, "Source game does not match input JSON.");
		int lod = model.defaultLod ?? model.meshes.Min(p => p.lod);
		if (!allParts)
		{
			var active = model.meshes.Where(p => p.lod == lod && !attachment(p.groupName)).ToArray();
			check(active.Length > 0, "No base geometry at the selected LOD. Inspect with --all-parts.");
			Console.WriteLine($"LOD {lod}: selected {active.Length} of {model.meshes.Length} mesh sections.");
			model = model with { meshes = active, defaultLod = lod };
		}
		Dictionary<int, int>? map;
		if (mapping == "dl-ratchet")
		{
			check(from == "rac4" && to == "rac3", "dl-ratchet is only for RAC4 MP to RAC3 MP.");
			map = UyaSkin.jointMap().Select((dst, src) => (dst, src)).Where(x => x.dst >= 0).ToDictionary(x => x.src, x => x.dst);
		}
		else map = mapping == "-" ? null : JsonSerializer.Deserialize<Dictionary<int, int>>(File.ReadAllBytes(mapping));
		check(map != null || from == to || model.meshes.All(p => p.joints == null), "Cross-game meshes need an explicit source-to-target joint map.");
		int remap(int i) => map == null ? i : map.TryGetValue(i, out int j) && j >= 0 && j < 256 ? j :
			throw new InvalidDataException($"Missing or invalid target for joint {i}.");
		foreach (var p in model.meshes)
		{
			check(p.positions.Length > 0 && p.positions.All(v => v.Length == 3 && v.All(float.IsFinite)) &&
				p.indices.Length % 3 == 0 && p.indices.All(i => (uint)i < p.positions.Length), "Invalid geometry.");
			if (p.weights == null && p.joints == null) continue;
			if (p.weights == null || p.joints == null || p.weights.Length != p.positions.Length)
				throw new InvalidDataException("Invalid skin.");
			var used = new bool[p.joints.Length];
			foreach (var row in p.weights)
			{
				check(row.Length == used.Length && row.All(w => w >= 0 && float.IsFinite(w)) &&
					Math.Abs(row.Sum() - 1) < 0.03f, "Invalid vertex weights.");
				for (int i = 0; i < row.Length; i++) used[i] |= row[i] > 0;
			}
			var palette = new List<int>();
			var slots = new int[used.Length];
			for (int i = 0; i < used.Length; i++)
			{
				if (!used[i]) continue;
				int j = remap(p.joints[i]);
				if (!palette.Contains(j)) palette.Add(j);
				slots[i] = palette.IndexOf(j);
			}
			for (int v = 0; v < p.weights.Length; v++)
			{
				var row = new float[palette.Count];
				for (int i = 0; i < used.Length; i++)
					if (used[i]) row[slots[i]] += p.weights[v][i];
				p.weights[v] = row;
			}
			p.joints = palette.ToArray();
		}
		Console.WriteLine($"{model.meshes.Length} packets, {model.meshes.Sum(p => p.indices.Length / 3)} triangles.");
		if (output != "-")
		{
			var bytes = JsonSerializer.SerializeToUtf8Bytes(new {
				game = to, source = from, defaultLod = lod, model.meshes, model.upAxis, model.materials,
				skeleton = map == null && from == to ? model.skeleton : null,
				skeletonScale = map == null && from == to ? model.skeletonScale : null
			});
			using var file = File.Open(output, FileMode.CreateNew);
			file.Write(bytes);
		}
		return 0;
	}
}
