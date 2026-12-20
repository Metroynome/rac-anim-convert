using System.Numerics;

record Bone(string name, int parent, float[] rest);
record Rig(string game, string model, Bone[] bones);
record Frame(float time, float[] root, float[][] rotations);
record Clip(Rig rig, Frame[] frames);
record Target(Rig rig, Dictionary<string, string> map, float rootScale = 1);

static class Motion
{
	public static readonly string[] games = ["rac1", "rac2", "rac3", "rac4", "rac5", "rac6"];

	static Quaternion rotation(float[] q)
	{
		if (q is not [_, _, _, _]) throw new InvalidDataException("Expected XYZW.");
		var value = new Quaternion(q[0], q[1], q[2], q[3]);
		if (!(value.LengthSquared() > 0 && float.IsFinite(value.LengthSquared())))
			throw new InvalidDataException("Invalid quaternion.");
		return Quaternion.Normalize(value);
	}

	static Quaternion parent(Bone bone, Quaternion[] world) =>
		bone.parent < 0 ? Quaternion.Identity : world[bone.parent];

	static Quaternion[] worldPose(Bone[] bones, float[][]? pose = null)
	{
		if (pose != null && pose.Length != bones.Length) throw new InvalidDataException("Wrong pose size.");
		var world = new Quaternion[bones.Length];
		for (int i = 0; i < bones.Length; i++)
			world[i] = Quaternion.Normalize(parent(bones[i], world) * rotation(pose == null ? bones[i].rest : pose[i]));
		return world;
	}

	static Dictionary<string, int> index(Rig rig)
	{
		if (!games.Contains(rig.game) || rig.bones is not { Length: > 0 } || string.IsNullOrWhiteSpace(rig.model))
			throw new InvalidDataException("Invalid rig.");
		var names = new Dictionary<string, int>();
		for (int i = 0; i < rig.bones.Length; i++)
		{
			var bone = rig.bones[i];
			if (bone == null || string.IsNullOrWhiteSpace(bone.name) || !names.TryAdd(bone.name, i)
				|| bone.parent < (i == 0 ? -1 : 0) || bone.parent >= i)
				throw new InvalidDataException($"Invalid bone at index {i}.");
		}
		return names;
	}

	public static Clip convert(Clip clip, Target target)
	{
		if (clip.rig == null || target.rig == null || target.map == null || clip.frames is not { Length: > 0 }
			|| !(target.rootScale > 0 && float.IsFinite(target.rootScale)))
			throw new InvalidDataException("Missing rig, mapping, frames or invalid scale.");
		var source = index(clip.rig);
		var dest = index(target.rig);
		var bones = target.rig.bones;
		var links = Enumerable.Repeat(-1, bones.Length).ToArray();
		foreach (var (to, from) in target.map)
		{
			if (from == null || !dest.TryGetValue(to, out int i) || !source.TryGetValue(from, out int j))
				throw new InvalidDataException($"Unknown bone in {to} <- {from}.");
			links[i] = j;
		}
		if (links[0] != 0) throw new InvalidDataException("Map target root to source root.");
		var bind = worldPose(clip.rig.bones);
		var rest = worldPose(bones);
		var frames = new List<Frame>();
		foreach (var frame in clip.frames)
		{
			if (frame == null || frame.root is not [_, _, _] || frame.rotations == null
				|| !float.IsFinite(frame.time) || frames.Count > 0 && frame.time <= frames[^1].time)
				throw new InvalidDataException("Invalid frame or time order.");
			var pose = worldPose(clip.rig.bones, frame.rotations);
			var world = new Quaternion[bones.Length];
			var local = new float[bones.Length][];
			for (int i = 0; i < bones.Length; i++)
			{
				int j = links[i];
				var p = parent(bones[i], world);
				// Model-space deltas retain rotation contributed by omitted ancestors.
				var q = j < 0 ? rotation(bones[i].rest) :
					Quaternion.Normalize(Quaternion.Conjugate(p) * pose[j] * Quaternion.Conjugate(bind[j]) * rest[i]);
				world[i] = Quaternion.Normalize(p * q);
				local[i] = [q.X, q.Y, q.Z, q.W];
			}
			frames.Add(new(frame.time, frame.root.Select(x => x * target.rootScale).ToArray(), local));
		}
		return new(target.rig, frames.ToArray());
	}
}
