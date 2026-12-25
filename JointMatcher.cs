using System.Numerics;
using System.Text.Json;
using static HeroRig;
using static System.Buffers.Binary.BinaryPrimitives;

static class JointMatcher
{
	sealed class Skeleton
	{
		internal readonly Vector3[] pos;
		internal readonly int[] parent, depth, children, height;

		internal Skeleton(byte[] core, bool dl)
		{
			int n = core[8], start = word(core,24);
			parent = new int[n];
			depth = new int[n];
			children = new int[n];
			height = new int[n];
			pos = new Vector3[n];
			float radius = 0;
			for (int i = 1; i < n; i++)
			{
				int p = start + 16*i, flags = word(core,p+12);
				int a = parent[i] = dl ? flags & 127 : (flags >> 6) & 255;
				check(a < i, $"Invalid parent {a} at joint {i}. Supply --map for nonstandard rigs.");
				float axis(int k) => ReadSingleLittleEndian(core.AsSpan(p+k));
				pos[i] = pos[a] + new Vector3(axis(0),axis(4),axis(8));
				depth[i] = depth[a]+1;
				children[a]++;
				radius = Math.Max(radius,pos[i].Length());
			}
			check(float.IsFinite(radius) && radius > 0, "No usable bind-pose extent. Supply --map.");
			for (int i = n-1; i > 0; i--)
			{
				pos[i] /= radius;
				int a = parent[i];
				height[a] = Math.Max(height[a],height[i]+1);
			}
		}
	}

	// Score a whole branch before deciding which target joint should anchor it.
	internal static int[] match(byte[] core, bool dl, HeroRig dst)
	{
		int n = NativeSkin.inspectCustom(core), m = dst.count;
		var s = new Skeleton(core,dl);
		var t = new Skeleton(dst.core,dst.dl);
		var cost = new float[n,m];
		var next = new int[n,m];
		for (int i = n-1; i > 0; i--)
		{
			int a = s.parent[i];
			for (int j = 0; j < m; j++)
			{
				cost[i,j] += Vector3.DistanceSquared(s.pos[i],t.pos[j])
					+ .015f * Math.Abs(s.depth[i]-t.depth[j])
					+ .025f * Math.Abs(Math.Min(3,s.children[i])-Math.Min(3,t.children[j]))
					+ .01f * Math.Abs(s.height[i]-t.height[j]);
			}
			for (int anchor = 0; anchor < m; anchor++)
			{
				float best = float.PositiveInfinity;
				for (int j = anchor; j < m; j++)
				{
					int steps = t.depth[j]-t.depth[anchor];
					if (steps < 0) continue;
					int ancestor = j;
					for (int k = 0; k < steps; k++) ancestor = t.parent[ancestor];
					if (ancestor != anchor) continue;
					float score = cost[i,j] + .4f * Vector3.DistanceSquared(s.pos[i]-s.pos[a],t.pos[j]-t.pos[anchor])
						+ (steps == 0 ? .045f : .02f * (steps-1));
					if (score >= best) continue;
					best = score;
					next[i,anchor] = j;
				}
				cost[a,anchor] += best;
			}
		}
		var map = new int[n];
		for (int i = 1; i < n; i++) map[i] = next[i,map[s.parent[i]]];
		int used = map.Distinct().Count();
		check(used > 1, "No distinct joint matches. Supply --map.");
		Console.WriteLine($"Estimated {n} joints using {used} target joints. Review shared matches and limb placement.");
		return map;
	}

	internal static void save(string path, int[] map)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		using var file = File.Open(path,FileMode.CreateNew);
		JsonSerializer.Serialize(file,Enumerable.Range(0,map.Length).ToDictionary(i => i,i => map[i]),
			new JsonSerializerOptions { WriteIndented = true });
		Console.WriteLine($"Saved joint map to {path}");
	}
}
