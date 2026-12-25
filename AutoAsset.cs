using System.Text.Json;
using System.Diagnostics;
using static HeroRig;

static class AutoAsset
{
	static readonly string[] profiles = ["rac1", "rac2", "rac3", "rac3mp", "rac4", "rac4mp"];
	record Asset(string path, string kind, string? profile, string? core = null, string? root = null);

	static string? rootOf(string path)
	{
		for (var d = new FileInfo(path).Directory; d != null; d = d.Parent)
			if (File.Exists(Path.Combine(d.FullName, "gameinfo.txt"))) return d.FullName;
		return null;
	}

	static string? gameOf(string? root)
	{
		if (root == null) return null;
		var line = File.ReadLines(Path.Combine(root, "gameinfo.txt")).FirstOrDefault(x => x.TrimStart().StartsWith("game:"));
		return line?.Split(':', 2)[1].Trim().Trim('"') switch
		{
			"rac" => "rac1", "gc" => "rac2", "uya" => "rac3", "dl" => "rac4", _ => null
		};
	}

	static string hero(string root, string profile) => Path.Combine(root, profile switch
	{
		"rac3mp" => "moby_classes/unsorted/5916",
		"rac4mp" => "moby_classes/unsorted/9500",
		"rac4" => "moby_classes/unsorted/9207",
		_ => "moby_classes/hero/0_ratchet"
	}, "core.bin");

	static Asset inspect(string path, string? hint = null)
	{
		if (Directory.Exists(path))
		{
			var candidates = new[]{"core.bin","mesh.glb","mesh.dae"}.Select(x => Path.Combine(path,x));
			path = candidates.FirstOrDefault(File.Exists) ?? throw new InvalidDataException("Select a model folder containing core.bin or a mesh.");
		}
		path = Path.GetFullPath(path);
		if (!File.Exists(path)) throw new FileNotFoundException(path);
		var dir = Path.GetDirectoryName(path)!;
		var root = rootOf(path);
		var game = gameOf(root);
		check(hint == null || profiles.Contains(hint) || Motion.games.Contains(hint), "Unknown source profile.");
		check(hint == null || game == null || hint.StartsWith(game), "Source profile conflicts with gameinfo.txt.");
		string? profile = hint ?? game;
		var ext = Path.GetExtension(path).ToLowerInvariant();
		Asset report(string kind, string? id = null, string? core = null)
		{
			Console.WriteLine($"{id ?? profile ?? "unknown"} | {kind} | {path}");
			return new Asset(path,kind,id ?? profile,core,root);
		}
		if (ext == ".json")
		{
			using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
			var data = doc.RootElement;
			if (data.TryGetProperty("meshes",out _))
			{
				var id = data.TryGetProperty("game",out var g) ? g.GetString() :
					data.TryGetProperty("format",out var f) ? f.GetString() switch {
						"PS2 GDE" => "rac5", "SAC APE cooked" => "rac6", _ => null } : null;
				check(id == null || profile == null || profile == id, "Mesh game disagrees with source profile.");
				return report("mesh",id);
			}
			if (data.TryGetProperty("rig",out var rig))
				return report(data.TryGetProperty("frames",out _) ? "motion" : "target rig",rig.GetProperty("game").GetString());
			throw new InvalidDataException("Unrecognized JSON asset.");
		}
		if (ext is ".dae" or ".glb") return report("mesh");
		if (ext == ".png")
		{
			if (File.Exists(Path.Combine(dir,"core.bin"))) return inspect(dir,hint);
			return report("texture");
		}
		if (ext == ".cooked") return report("cooked scene","rac6");
		if (ext == ".gde") return report("GDE mesh","rac5");
		if (Path.GetFileName(dir) == "ratchet_seqs" && root != null && game is "rac1" or "rac2" or "rac3")
			return report("sequence",game,hero(root,game));
		var b = File.ReadAllBytes(path);
		if (b.AsSpan().StartsWith("USK1"u8)) return report("USK1","rac3mp");
		if (b.AsSpan().StartsWith("RSK1"u8)) return report("RSK1 bundle");
		var animation = Detection.detect(b);
		if (animation != "unknown") return report("animation",animation);
		check(b.Length >= 72, "Incomplete or unknown asset.");
		bool armor = word(b,4) == 16 && game is "rac2" or "rac3" && root != null;
		string core = armor ? hero(root!,game!) : path;
		var bytes = armor ? File.ReadAllBytes(core) : b;
		check(bytes.Length >= 72, "Incomplete hero core.");
		if (!armor && profile is "rac1" or "rac3" or "rac3mp" or "rac4" or "rac4mp")
		{
			string expected = profile[..4] switch {
				"rac3" when bytes[8] == 86 => "rac3mp",
				"rac4" when bytes[8] == 69 => "rac4mp",
				_ => profile
			};
			try { _ = new HeroRig(expected, bytes); }
			catch (InvalidDataException)
			{
				int count = NativeSkin.inspectCustom(bytes);
				Console.WriteLine($"{count} joints, {bytes[4]} base packets. Non-hero skeleton. Automatic matching available.");
				return report("character",profile,core);
			}
		}
		var idCore = bytes[8] switch {
			69 => "rac4mp", 107 => "rac4", 86 => "rac3mp",
			111 when profile is "rac1" or "rac2" or "rac3" => profile,
			111 => throw new InvalidDataException("Shared 111-joint rig. Supply --from rac1, rac2 or rac3, or select the original Wrench folder."),
			_ => throw new InvalidDataException("Unknown hero rig. Select a GLB, DAE or viewer JSON for portable conversion.")
		};
		check((game == null || idCore.StartsWith(game)) && (hint == null || hint == idCore || hint == idCore[..4]), "Rig conflicts with game metadata.");
		var verified = new HeroRig(idCore,bytes);
		var asset = report(armor ? "armor" : "hero",idCore,core);
		Console.WriteLine($"{verified.count} joints, {b[armor ? 0 : 4]} base packets, {b[armor ? 1 : 5]} low-detail packets.");
		var files = Directory.GetFiles(dir).Select(Path.GetFileName).Where(x => x is "mesh.glb" or "mesh.dae" || Path.GetExtension(x) == ".png").Order();
		Console.WriteLine("Companion files: " + string.Join(", ",files));
		if (verified.embedded)
		{
			var slots = new Native(bytes,verified.dl ? "rac4" : "rac3").model().sequences;
			Console.WriteLine($"{slots.Count} embedded sequences" + (slots.Count == 0 ? "." : $" (first @{slots[0].slot})."));
		}
		else if (root != null)
			Console.WriteLine($"{Directory.EnumerateDirectories(root,"ratchet_seqs",SearchOption.AllDirectories).Count()} external sequence folders.");
		return asset;
	}

	static string targetPath(Asset source, string target)
	{
		if (!profiles.Contains(target)) return target;
		check(source.root != null, "Use an explicit target core path outside a Wrench games directory.");
		var game = target[..4];
		if (gameOf(source.root) == game) return hero(source.root!,target);
		var choices = Directory.GetDirectories(Path.GetDirectoryName(source.root!)!)
			.Where(d => gameOf(d) == game).Select(d => hero(d,target)).Where(File.Exists).ToArray();
		var region = Path.GetFileName(source.root!).Split('_').ElementAtOrDefault(1);
		var matching = choices.Where(x => region != null && Path.GetFileName(rootOf(x)!).Split('_').ElementAtOrDefault(1) == region).ToArray();
		if (matching.Length == 1) return matching[0];
		if (choices.Length == 1) return choices[0];
		throw new InvalidDataException("Specify the exact target core. Matching installations: " + string.Join(", ",choices));
	}

	static int viewer(Asset src, Dictionary<string,string> options, string? target, string? output)
	{
		Console.WriteLine($"Decoding {src.profile} with the local viewer.");
		string bridge = Path.Combine(AppContext.BaseDirectory,"Decode-Viewer.py");
		check(File.Exists(bridge), "Decode-Viewer.py is missing from the converter directory.");
		var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3") {
			UseShellExecute = false, RedirectStandardOutput = true
		};
		foreach (string arg in new[]{"-B",bridge,src.profile!,src.path,"-"}) start.ArgumentList.Add(arg);
		foreach (string key in new[]{"--offset","--size","--viewer"})
		{
			if (!options.TryGetValue(key,out var value)) continue;
			start.ArgumentList.Add(key);
			start.ArgumentList.Add(value);
		}
		using var process = Process.Start(start) ?? throw new InvalidDataException("Could not start Python.");
		using var bytes = new MemoryStream();
		process.StandardOutput.BaseStream.CopyTo(bytes);
		process.WaitForExit();
		check(process.ExitCode == 0, "Viewer decode failed. Check the asset offset and installed viewer.");
		using var doc = JsonDocument.Parse(bytes.ToArray());
		var data = doc.RootElement;
		int count = data.TryGetProperty("skeleton",out var bones) && bones.ValueKind == JsonValueKind.Array ? bones.GetArrayLength() : 0;
		Console.WriteLine($"{count} joints, {data.GetProperty("meshes").GetArrayLength()} mesh sections, {data.GetProperty("materials").GetArrayLength()} materials.");
		if (target == null) return 0;
		return Mesh.convert(src.profile!,src.path,target,options.GetValueOrDefault("--map","-"),output!,false,bytes.ToArray());
	}

	internal static int run(string command, string[] args)
	{
		string usage = command switch
		{
			"skin" => "skin <model> [<target> <output|->] [--from profile] [--map file | --save-map file]",
			"anim" => "anim <hero> <target> <output|-> --clip @slot|file  OR  anim <sequence|motion.json> [<target> <output|->]",
			_ => "auto <source> [<target> <output|->] [--clip @slot|file] [--from profile] [--map file | --save-map file]"
		};
		if (args is ["--help" or "-h"])
		{
			Console.WriteLine(usage);
			return 0;
		}
		var options = new Dictionary<string,string>();
		var positional = new List<string>();
		for (int i=0; i<args.Length; i++)
		{
			if (!args[i].StartsWith("--")) { positional.Add(args[i]); continue; }
			string key = args[i];
			check(key is "--clip" or "--from" or "--map" or "--save-map" or "--offset" or "--size" or "--viewer", $"Unknown option {key}.");
			i++;
			check(i < args.Length && options.TryAdd(key,args[i]), $"Supply one value for {key}.");
		}
		check(positional.Count is 1 or 3, usage);
		if (command == "skin")
			check(!options.ContainsKey("--clip"), "Use anim for --clip. Skin conversion only exports the model.");
		if (command == "anim")
			check(options.Keys.All(k => k is "--from" or "--clip"), "Animation options are --clip and --from.");
		check(positional.Count == 3 || !options.ContainsKey("--clip"), "Supply a target and output when selecting a clip.");
		var src = options.ContainsKey("--size") && options.ContainsKey("--offset") && Path.GetExtension(positional[0]).Equals(".bin",StringComparison.OrdinalIgnoreCase)
			? new Asset(positional[0],"GDE mesh","rac5") : inspect(positional[0],options.GetValueOrDefault("--from"));
		if (command == "skin")
			check(src.kind is "hero" or "armor" or "character" or "USK1" or "mesh" or "GDE mesh" or "cooked scene" or "RSK1 bundle" or "texture",
				"Animation input detected. Use anim for sequences and motion JSON.");
		if (command == "anim")
		{
			check(src.kind is "hero" or "armor" or "sequence" or "motion" or "animation",
				"Expected a hero, animation sequence or motion JSON. Use skin for models.");
			if (positional.Count == 3 && src.kind is "hero" or "armor")
				check(options.ContainsKey("--clip"), "Choose an animation with --clip @slot or --clip <file>.");
		}
		check(!options.ContainsKey("--save-map") || (src.kind == "character" && positional.Count == 3 && !options.ContainsKey("--map")),
			"--save-map requires a non-hero character, target and output without --map.");
		if (src.kind is "GDE mesh" or "cooked scene")
		{
			check(!options.ContainsKey("--clip"), "A viewer mesh cannot be used as an animation.");
			return viewer(src,options,positional.ElementAtOrDefault(1),positional.ElementAtOrDefault(2));
		}
		check(!options.Keys.Any(k => k is "--offset" or "--size" or "--viewer"), "Viewer options require a cooked scene or GDE input.");
		if (positional.Count == 1) return 0;
		string target = positional[1], output = positional[2];
		check(!options.ContainsKey("--map") || src.kind is "mesh" or "character", "--map requires a portable mesh or non-hero character.");
		check(!options.ContainsKey("--clip") || src.kind is "hero" or "armor", "--clip requires a hero or armor folder.");
		if (src.kind == "mesh")
		{
			check(src.profile != null && profiles.Concat(Motion.games).Contains(src.profile), "Cannot infer mesh game. Supply --from rac1 through rac6.");
			string game = Motion.games.Contains(target) ? target : profiles.Contains(target) ? target[..4] : inspect(target).profile?[..4] ?? "";
			return Mesh.convert(src.profile?[..4] ?? "",src.path,game,options.GetValueOrDefault("--map","-"),output,false);
		}
		if (src.kind == "motion")
		{
			var clip = JsonSerializer.Deserialize<Clip>(File.ReadAllBytes(src.path));
			var rig = JsonSerializer.Deserialize<Target>(File.ReadAllBytes(target));
			if (clip == null || rig == null) throw new InvalidDataException("Expected motion and target rig JSON.");
			var result = Motion.convert(clip,rig);
			if (output != "-")
			{
				using var file = File.Open(output,FileMode.CreateNew);
				JsonSerializer.Serialize(file,result);
			}
			return 0;
		}
		check(src.core != null || src.kind == "USK1", "Inspection only. Use the model folder for textures or decode the viewer asset first.");
		var dst = inspect(targetPath(src,target),profiles.Contains(target) ? target : null);
		check(dst.kind is "hero" or "armor", "Expected a target hero core.");
		if (src.kind == "character")
		{
			var manual = options.GetValueOrDefault("--map");
			check(manual == null || File.Exists(manual), "Joint map not found. Use --save-map to generate one first.");
			return NativeSkin.build(src.profile!,src.path,dst.profile!,dst.core!,output,mapping:manual, estimate:manual == null, saveMap:options.GetValueOrDefault("--save-map"));
		}
		if (src.kind == "USK1")
		{
			check(dst.profile == "rac1","USK1 test bundles require RAC1.");
			return Rac1Skin.build(src.path,dst.core!,output);
		}
		if (src.kind == "sequence" || options.ContainsKey("--clip"))
		{
			HeroTransfer.convert(src.profile!,src.core!,options.GetValueOrDefault("--clip",src.path),dst.profile!,dst.core!,output,null);
			return 0;
		}
		return NativeSkin.build(src.profile!,src.path,dst.profile!,dst.core!,output,src.kind == "armor" ? src.core : null);
	}
}
