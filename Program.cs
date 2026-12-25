using System.Text.Json;

static T read<T>(string path) where T : class =>
	JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Empty JSON.");

static Native openNative(string path, string? game)
{
	game ??= detect(path).Split(' ')[0];
	if (game is not ("rac3" or "rac4"))
		throw new InvalidDataException("Specify rac3 or rac4 for native input.");
	return new Native(File.ReadAllBytes(path), game);
}

static string detect(string path)
{
	var file = new FileInfo(path);
	if (!file.Exists) throw new FileNotFoundException(path);
	for (var dir = file.Directory; dir != null; dir = dir.Parent)
	{
		var info = Path.Combine(dir.FullName, "gameinfo.txt");
		if (!File.Exists(info)) continue;
		foreach (var line in File.ReadLines(info))
		{
			if (!line.TrimStart().StartsWith("game:")) continue;
			return line.Split(':', 2)[1].Trim().Trim('"') switch
			{
				"rac" => "rac1 (Wrench gameinfo.txt)",
				"gc" => "rac2 (Wrench gameinfo.txt)",
				"uya" => "rac3 (Wrench gameinfo.txt)",
				"dl" => "rac4 (Wrench gameinfo.txt)",
				_ => "unknown"
			};
		}
	}
	if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
	{
		var game = read<Clip>(path).rig?.game;
		return Motion.games.Contains(game) ? game + " (JSON rig)" : "unknown";
	}
	return Detection.detect(File.ReadAllBytes(path));
}

try
{
	switch (args)
	{
		case ["auto" or "skin" or "anim", .. var autoArgs]:
			return AutoAsset.run(args[0], autoArgs);
		case ["skin-rac4", ..]:
			throw new InvalidDataException("Use skin <source> rac4 <output> for Deadlocked campaign, or rac4mp for multiplayer.");
		case ["skin-convert", var fromSkin, var inputSkin, var toSkin, var targetSkin, var outSkin, ..] when args.Length <= 7:
			return NativeSkin.build(fromSkin, inputSkin, toSkin, targetSkin, outSkin, args.ElementAtOrDefault(6));
		case ["skin-rac1", var folder, var targetRig, var outFile] when Directory.Exists(folder) || Path.GetFileName(folder).Equals("core.bin", StringComparison.OrdinalIgnoreCase):
			using (var inputCore = File.OpenRead(Directory.Exists(folder) ? Path.Combine(folder, "core.bin") : folder))
			{
				inputCore.Position = 8;
				int joints = inputCore.ReadByte();
				if (joints != 86)
					throw new InvalidDataException($"skin-rac1 targets RAC1 and requires an 86-joint RAC3 multiplayer source. Found {joints} joints. Use skin for other directions.");
			}
			return NativeSkin.build("rac3mp", folder, "rac1", targetRig, outFile);
		case ["skin-rac1", var skinBundle, var rac1Core, var testOutput]:
			return Rac1Skin.build(skinBundle, rac1Core, testOutput);
		case ["skin-uya",var sourceFolder,var targetMesh,var skinOut]:
			return UyaSkin.build(sourceFolder,targetMesh,skinOut);
		case ["mesh-convert",var srcGame,var meshPath,var dstGame,var mapping,var resultMesh, ..] when args.Length == 6 || args is [.., "--all-parts"] && args.Length == 7:
			return Mesh.convert(srcGame,meshPath,dstGame,mapping,resultMesh,args.Length == 7);
		case ["dl-wrench-prop", var campaignCore, var heroCore, var wrenchCore, var propPath]:
			var hero = File.ReadAllBytes(heroCore);
			var body = HeroTransfer.uyaPreset(new HeroRig("rac4", File.ReadAllBytes(campaignCore)), new HeroRig("rac3mp", hero), 104);
			var prop = WrenchFlip.convert(hero, body, File.ReadAllBytes(wrenchCore));
			using (var file = File.Open(propPath, FileMode.CreateNew)) file.Write(prop);
			return 0;
		case ["dl-squat" or "dl-sway" or "dl-flail" or "dl-wrench", var skin, var target, var output]:
			var slotId = args[0] switch { "dl-wrench" => 104, "dl-flail" => 50, "dl-sway" => 90, _ => 88 };
			var dlRig = new HeroRig(args[0] == "dl-wrench" ? "rac4" : "rac4mp", File.ReadAllBytes(skin));
			var uyaRig = new HeroRig("rac3mp", File.ReadAllBytes(target));
			var preset = HeroTransfer.uyaPreset(dlRig, uyaRig, slotId, followSteps: args[0] == "dl-sway");
			using (var file = File.Open(output, FileMode.CreateNew)) file.Write(preset);
			return 0;
		case ["rac1-pack", var original, var uyaHero, var rac1Clip, var packedPath]:
			var rac1Packed = Rac1Ratchet.pack(File.ReadAllBytes(original), File.ReadAllBytes(uyaHero), File.ReadAllBytes(rac1Clip));
			using (var file = File.Open(packedPath, FileMode.CreateNew)) file.Write(rac1Packed);
			return 0;
		case ["hero-convert", var fromProfile, var fromCore, var inputClip, var toProfile, var toCore, var newClip, ..] when args.Length <= 8:
			HeroTransfer.convert(fromProfile, fromCore, inputClip, toProfile, toCore, newClip, args.ElementAtOrDefault(7));
			return 0;
		case ["hero-check", var checkFrom, var checkCore, var checkFolder, var checkTo, var checkTarget]:
			return HeroTransfer.test(checkFrom, checkCore, checkFolder, checkTo, checkTarget);
		case ["uya-map", var campaign, var multiplayer]:
			new UyaRatchet(File.ReadAllBytes(campaign), File.ReadAllBytes(multiplayer)).map();
			return 0;
		case ["uya-check", var sourceCore, var targetCore, var levels]:
			var checker = new UyaRatchet(File.ReadAllBytes(sourceCore), File.ReadAllBytes(targetCore));
			return checker.checkLevels(levels);
		case ["uya-convert" or "uya-preview", var sp, var mp, var packed, var outputPath]:
			var rig = new UyaRatchet(File.ReadAllBytes(sp), File.ReadAllBytes(mp));
			var expanded = rig.convert(File.ReadAllBytes(packed));
			var data = args[0] == "uya-preview" ? rig.preview(expanded) : expanded;
			using (var resultFile = File.Open(outputPath, FileMode.CreateNew)) resultFile.Write(data);
			return 0;
		case ["bones", var category, ..] when args.Length <= 3:
			return BoneCatalog.search(category, args.ElementAtOrDefault(2));
		case ["inspect", "folder", var folder, ..] when args.Length <= 4:
			var clips = Directory.EnumerateFiles(folder, "*.bin")
				.Select(path => (path, slot: int.TryParse(Path.GetFileNameWithoutExtension(path), out int id) ? id : -1))
				.Where(item => item.slot >= 0).OrderBy(item => item.slot).ToArray();
			if (clips.Length == 0) throw new InvalidDataException("No numbered .bin sequences found.");
			var reports = new List<Native.Sequence>();
			foreach (var item in clips)
			{
				try
				{
					var entry = openNative(item.path, args.ElementAtOrDefault(3)).standalone();
					reports.Add(entry with { slot = item.slot });
				}
				catch (InvalidDataException e)
				{
					throw new InvalidDataException($"{item.path} - {e.Message}", e);
				}
			}
			Console.WriteLine(JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
			return 0;
		case ["inspect", "model" or "sequence", var file, ..] when args.Length <= 4:
			var native = openNative(file, args.ElementAtOrDefault(3));
			object report = args[1] == "model" ? native.model() : native.standalone();
			Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
			return 0;
		case ["extract", var model, var number, var destination, ..] when args.Length <= 5:
			if (!int.TryParse(number, out int slot) || slot < 0)
				throw new InvalidDataException("Expected a nonnegative sequence slot.");
			var sequence = openNative(model, args.ElementAtOrDefault(4)).extract(slot);
			using (var targetFile = File.Open(destination, FileMode.CreateNew)) targetFile.Write(sequence);
			return 0;
		case ["detect", var path]:
			var result = detect(path);
			Console.WriteLine(result);
			return result == "unknown" ? 1 : 0;
		case ["convert", var input, var target, var output]:
			var clip = Motion.convert(read<Clip>(input), read<Target>(target));
			var bytes = JsonSerializer.SerializeToUtf8Bytes(clip, new JsonSerializerOptions { WriteIndented = true });
			using (var stream = File.Open(output, FileMode.CreateNew)) stream.Write(bytes);
			return 0;
		default:
			Console.WriteLine("""
				rac-anim-convert
				  skin <model> [<target> <output|->] [--from profile] [--map file | --save-map file]
				  anim <hero> <target> <output|-> --clip @slot|file
				  anim <sequence|motion.json> [<target> <output|->]
				  auto <source> [<target> <output|->] [--clip @slot|file] [--from profile] [--map file | --save-map file] [--offset N] [--size N] [--viewer folder]
				  skin-convert <from-profile> <source> <to-profile> <target-core> <new.bin|-> [armor-hero-core]
				  skin-rac1 <uya-mp-folder|core.bin|usk1.bin> <rac1-hero-core> <new.bin|->
				  skin-uya <9500-folder> <5916-core> <new.bin|->
				  mesh-convert <from> <mesh.glb|mesh.dae|viewer.json> <to> <joint-map.json|dl-ratchet|-> <new.json|-> [--all-parts]
				  detect <file>
				  bones <rac1..rac6|all> [name-or-id]
				  dl-wrench-prop <dl-campaign-core> <uya-multiplayer-core> <uya-wrench-core> <new-clip>
				  dl-wrench <dl-campaign-core> <uya-multiplayer-core> <new-clip>
				  dl-flail <dl-skin-core> <uya-multiplayer-core> <new-clip>
				  dl-sway <dl-skin-core> <uya-multiplayer-core> <new-clip>
				  dl-squat <dl-skin-core> <uya-multiplayer-core> <new-clip>
				  rac1-pack <rac1-core> <uya-campaign-core> <rac1-clip> <new-clip>
				  hero-convert <from> <core> <clip|@slot> <to> <target-core> <output> [target-reference]
				  hero-check <from> <core> <folder|@all> <to> <target-core>
				  uya-map <campaign-core> <multiplayer-core>
				  uya-check <campaign-core> <multiplayer-core> <singleplayer-folder>
				  uya-convert <campaign-core> <multiplayer-core> <packed-clip> <new-clip>
				  uya-preview <campaign-core> <multiplayer-core> <packed-clip> <new-core>
				  inspect model <core.bin> [rac3|rac4]
				  inspect sequence <clip.bin> [rac3|rac4]
				  inspect folder <ratchet_seqs> [rac3|rac4]
				  extract <core.bin> <slot> <new-clip.bin> [rac3|rac4]
				  convert <clip.json> <target.json> <new-output.json>

				rac1  Ratchet & Clank
				rac2  Going Commando
				rac3  Up Your Arsenal
				rac4  Deadlocked
				rac5  Size Matters
				rac6  Secret Agent Clank
				""");
			return args is [] or ["-h"] or ["--help"] ? 0 : 2;
	}
}
catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException or OverflowException or FormatException or System.Xml.XmlException or InvalidOperationException or OverflowException or KeyNotFoundException)
{
	Console.Error.WriteLine(e.Message);
	return 2;
}
