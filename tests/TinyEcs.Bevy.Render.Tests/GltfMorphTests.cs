using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>Morph targets of models, without a GPU.</summary>
public sealed class GltfMorphTests : GltfModelTests
{
	private static readonly Vector3[] Corners = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];

	private Mesh MeshOf(GltfPrimitive primitive) => Meshes.TryGet(primitive.Mesh, out var mesh) ? mesh : throw new KeyNotFoundException();

	/// <summary>Three differences that no other seed has.</summary>
	private static Vector3[] Some(int seed, int count = 3) => [.. Enumerable.Range(0, count).Select(i => new Vector3(seed, i, seed + i * .5f))];

	/// <summary>A target that moves the positions of a triangle by <see cref="Some"/>.</summary>
	private string Target(int seed) => $"{{\"POSITION\":{_gltf.Floats(Some(seed))}}}";

	private static string Primitive(string attributes, string more, params string[] targets) => $$"""{"attributes":{{{attributes}}}{{more}},"targets":[{{string.Join(',', targets)}}]}""";

	/// <summary>A triangle with normals.</summary>
	private string Triangle(params string[] targets) => Primitive($"\"POSITION\":{_gltf.Floats(Corners)},\"NORMAL\":{_gltf.Floats(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ)}", "", targets);

	private void AddMesh(string more, params string[] primitives) => _gltf.Meshes.Add($"{{\"primitives\":[{string.Join(',', primitives)}]{more}}}");

	private static string Names(params string[] names) => $",\"extras\":{{\"targetNames\":[{string.Join(',', names.Select(name => $"\"{name}\""))}]}}";

	private float[] WeightsOf(ulong entity) => World.Get<MorphWeights>(entity).Weights.ToArray();

	private static void Close(float[] expected, float[] actual)
		=> Assert.True(expected.Length == actual.Length && expected.Zip(actual).All(pair => MathF.Abs(pair.First - pair.Second) < 1e-5f), $"expected {string.Join(", ", expected)}, got {string.Join(", ", actual)}");

	[Fact]
	public void ReadsTargets()
	{
		var (at, values) = (_gltf.View([1]), _gltf.View(MemoryMarshal.AsBytes<Vector3>([new(4, 5, 6)])));
		var sparse = _gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":3,"sparse":{"count":1,"indices":{"bufferView":{{{at}}},"componentType":5121},"values":{"bufferView":{{{values}}}}}""");
		var normals = $"\"NORMAL\":{_gltf.Floats(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ)}";
		var tangents = $"\"TANGENT\":{_gltf.Floats(Vector4.One, Vector4.One, Vector4.One)}";
		var smile = $"{{\"POSITION\":{_gltf.Floats(Some(1))},\"NORMAL\":{_gltf.Floats(Some(2))},\"TANGENT\":{_gltf.Floats(Some(3))}}}";
		string[] targets = [smile, $"{{\"POSITION\":{sparse}}}", "{}"];
		var position = $"\"POSITION\":{_gltf.Floats(Corners)}";
		AddMesh(Names("smile", "blink", "rest"), Primitive($"{position},{normals},{tangents}", "", targets), Primitive($"{position},{normals}", "", targets));
		_gltf.Mesh(position);
		var gltf = Load();

		Assert.Empty(gltf.Warnings);
		Assert.Equal(["smile", "blink", "rest"], gltf.Meshes[0].MorphTargetNames);
		var read = MeshOf(gltf.Meshes[0].Primitives[0]).MorphTargets!;
		Assert.Equal(["smile", "blink", "rest"], read.Select(target => target.Name));
		Assert.Equal([Some(1), Some(2), Some(3)], new[] { read[0].Positions, read[0].Normals, read[0].Tangents });
		Assert.Equal([default, new(4, 5, 6), default], read[1].Positions!);
		Assert.Equal((null, null), (read[1].Normals, read[1].Tangents));
		Assert.Equal((null, null, null), (read[2].Positions, read[2].Normals, read[2].Tangents));
		// Tangents are moved only where there are some.
		Assert.Null(MeshOf(gltf.Meshes[0].Primitives[1]).MorphTargets![0].Tangents);
		Assert.Empty(gltf.Meshes[1].MorphTargetNames);
		Assert.Null(MeshOf(gltf.Meshes[1].Primitives[0]).MorphTargets);
	}

	[Fact]
	public void WeightsOfTheFile()
	{
		var triangle = Triangle(Target(1), Target(2));
		AddMesh(",\"weights\":[0.25,-1.5]", triangle);
		AddMesh("", triangle);
		_gltf.Nodes.AddRange(["""{"mesh":0}""", """{"mesh":0,"weights":[0.5,2]}""", """{"mesh":1}""", """{"mesh":1,"weights":[0,1]}"""]);
		var nodes = ChildrenOf(Spawn(Load()));
		Assert.Equal([[.25f, -1.5f], [.5f, 2], [0, 0], [0, 1]], nodes.Select(WeightsOf));
	}

	[Fact]
	public void Spawns()
	{
		AddMesh("", Triangle(Target(1)), Triangle(Target(2)));
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)}");
		_gltf.Nodes.AddRange(["""{"mesh":0,"weights":[0.5]}""", """{"mesh":1}""", "{}"]);
		var gltf = Load();
		var (first, second) = (ChildrenOf(Spawn(gltf)), ChildrenOf(Spawn(gltf)));

		foreach (var nodes in new[] { first, second })
		{
			var shapes = ChildrenOf(nodes[0]);
			Assert.Equal(2, shapes.Length);
			Assert.All(shapes, shape => Assert.Equal(nodes[0], World.Get<MeshMorphWeights>(shape).Reference));
			Assert.All(shapes, shape => Assert.False(World.Has<MorphWeights>(shape)));
			Assert.False(World.Has<MorphWeights>(nodes[1]) || World.Has<MeshMorphWeights>(Assert.Single(ChildrenOf(nodes[1]))) || World.Has<MorphWeights>(nodes[2]));
		}
		World.Get<MorphWeights>(first[0])[0] = 1;
		Assert.Equal([[1], [.5f]], new[] { WeightsOf(first[0]), WeightsOf(second[0]) });
		// Neither does the next one get what was written.
		Assert.Equal([.5f], WeightsOf(ChildrenOf(Spawn(gltf))[0]));
	}

	/// <summary>As a head with expressions and a collar without: the collar has nothing to show, and is drawn as any other mesh.</summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PrimitiveWithoutTargetsStaysAtRest(bool hasSkin)
	{
		var (attributes, indices) = Bar();
		attributes += $",\"NORMAL\":{_gltf.Floats([.. SkinScene.Bar().Positions.Select(_ => Vector3.UnitZ)])}";
		AddMesh($",\"weights\":[0.5]{Names("smile")}", Primitive(attributes, indices), Primitive(attributes, indices, $"{{\"POSITION\":{_gltf.Floats(Some(1, SkinScene.Bar().Positions.Length))}}}"));
		AddBones();
		AddSkin(Bound(Bindposes));
		if (!hasSkin)
			_gltf.Nodes[2] = _gltf.Nodes[2].Replace(",\"skin\":0", "");
		_gltf.Animations.Add($$$"""{"samplers":[{"input":{{{_gltf.Floats(0f, 1f)}}},"output":{{{_gltf.Floats(0f, 1f)}}}}],"channels":[{"sampler":0,"target":{"node":2,"path":"weights"}}]}""");
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		Assert.Equal(["smile"], gltf.Meshes[0].MorphTargetNames);
		Assert.Equal(0, gltf.MorphTarget("Body", "smile"));
		Assert.Null(MeshOf(gltf.Meshes[0].Primitives[0]).MorphTargets);
		Assert.Single(MeshOf(gltf.Meshes[0].Primitives[1]).MorphTargets!);

		var root = Spawn(gltf);
		var node = ChildrenOf(root)[1];
		var shapes = ChildrenOf(node);
		Assert.Equal([false, true], shapes.Select(shape => World.Has<MeshMorphWeights>(shape)));
		Assert.Equal([hasSkin, hasSkin], shapes.Select(shape => World.Has<SkinnedMesh>(shape)));
		Assert.Equal([.5f], WeightsOf(node));
		World.Get<AnimationPlayer>(root).Play(gltf.Animation(0));
		Frame(.25f);
		Close([.25f], WeightsOf(node));
	}

	[Fact]
	public void ManySparseTargets()
	{
		// 360 MB of differences, of which the file has 1.8: each target moves 150 vertices of 30,000.
		const int Vertices = 30_000, Targets = 1000, Moved = 150, Every = Vertices / Moved;
		var at = _gltf.View(MemoryMarshal.AsBytes<ushort>([.. Enumerable.Range(0, Moved).Select(i => (ushort)(i * Every))]));
		string Sparse(int seed) => $$$""" "componentType":5126,"type":"VEC3","count":{{{Vertices}}},"sparse":{"count":{{{Moved}}},"indices":{"bufferView":{{{at}}},"componentType":5123},"values":{"bufferView":{{{_gltf.View(MemoryMarshal.AsBytes<Vector3>(Some(seed, Moved)))}}}}}""";
		var positions = _gltf.Floats(Some(0, Vertices));
		AddMesh("", Primitive($"\"POSITION\":{positions},\"NORMAL\":{positions}", "", [.. Enumerable.Range(0, Targets).Select(i => $"{{\"POSITION\":{_gltf.AccessorOf(Sparse(i))}}}")]));
		var targets = MeshOf(Load().Meshes[0].Primitives[0]).MorphTargets!;
		Assert.Equal(Targets, targets.Length);
		foreach (var seed in new[] { 1, Targets - 1 })
		{
			var expected = new Vector3[Vertices];
			for (var i = 0; i < Moved; i++)
				expected[i * Every] = Some(seed, Moved)[i];
			Assert.True(expected.AsSpan().SequenceEqual(targets[seed].Positions));
		}
	}

	/// <summary>A face with bones: both are spawned on the same primitive.</summary>
	[Fact]
	public void FaceOnASkeleton()
	{
		var (attributes, indices) = Bar();
		var moves = Some(1, SkinScene.Bar().Positions.Length);
		AddMesh("", Primitive($"{attributes},\"NORMAL\":{_gltf.Floats([.. moves.Select(_ => Vector3.UnitZ)])}", indices, $"{{\"POSITION\":{_gltf.Floats(moves)}}}"));
		AddBones();
		AddSkin(Bound(Bindposes));
		var gltf = Load();
		var (_, _, shapes) = PartsOf(Spawn(gltf));
		var shape = Assert.Single(shapes);
		Assert.True(World.Has<SkinnedMesh>(shape) && World.Has<MeshMorphWeights>(shape));
		var mesh = MeshOf(gltf.Meshes[0].Primitives[0]);
		Assert.Equal((moves.Length, moves.Length), (mesh.Joints!.Length, mesh.MorphTargets![0].Positions!.Length));
	}

	[Theory]
	[InlineData("LINEAR")]
	[InlineData("STEP")]
	[InlineData("CUBICSPLINE")]
	public void AnimationMovesTheFace(string interpolation)
	{
		// Two keys, 2 seconds apart, of 3 weights.
		float[] from = [0, 1, .5f], leaves = [1, 0, -2], comes = [0, 3, 1], to = [1, 0, .25f], none = [0, 0, 0];
		const float Duration = 2, T = .3f / Duration, T2 = T * T, T3 = T2 * T;
		var expected = interpolation switch
		{
			"STEP" => from,
			"LINEAR" => [.. Enumerable.Range(0, 3).Select(i => from[i] * (1 - T) + to[i] * T)],
			// The formula of the format.
			_ => Enumerable.Range(0, 3).Select(i => (2 * T3 - 3 * T2 + 1) * from[i] + Duration * (T3 - 2 * T2 + T) * leaves[i] + (-2 * T3 + 3 * T2) * to[i] + Duration * (T3 - T2) * comes[i]).ToArray(),
		};
		AddMesh("", Triangle(Target(1), Target(2), Target(3)));
		_gltf.Nodes.Add("""{"mesh":0}""");
		var times = _gltf.Floats(0f, Duration);
		var output = _gltf.Floats<float>(interpolation == "CUBICSPLINE" ? [.. none, .. from, .. leaves, .. comes, .. to, .. none] : [.. from, .. to]);
		_gltf.Animations.Add($$"""
			{"samplers":[{"input":{{times}},"interpolation":"{{interpolation}}","output":{{output}}},{"input":{{times}},"output":{{_gltf.Floats<Vector3>(default, new(4, 0, 0))}}}],
			"channels":[{"sampler":0,"target":{"node":0,"path":"weights"} },{"sampler":1,"target":{"node":0,"path":"translation"} }]}
			""");
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		var root = Spawn(gltf);
		var node = ChildrenOf(root)[0];
		Assert.Equal(none, WeightsOf(node));
		World.Get<AnimationPlayer>(root).Play(gltf.Animation(0));
		Frame(.3f);
		Close(expected, WeightsOf(node));
		Close(new(4 * T, 0, 0), World.Get<Transform>(node).Translation);
	}

	[Fact]
	public void FromAnotherFile()
	{
		AddMesh("", Triangle(Target(1), Target(2)));
		_gltf.Nodes.Add("""{"name":"Head","mesh":0}""");
		var gltf = Load();
		using var other = new GltfBuilder();
		other.Nodes.AddRange(["{}", """{"name":"Head"}"""]);
		other.Animations.Add($$$"""{"name":"Smile","samplers":[{"input":{{{other.Floats(0f, 1f)}}},"output":{{{other.Floats(0f, 1f, 1f, 3f)}}}}],"channels":[{"sampler":0,"target":{"node":1,"path":"weights"}}]}""");
		gltf.AddAnimations(_gltf.Write("smile.glb", File.ReadAllBytes(other.WriteGlb())), Clips, Graphs);
		Assert.Empty(gltf.Warnings);

		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Smile"));
		Frame(.5f);
		Close([.5f, 2], WeightsOf(ChildrenOf(root)[0]));
	}

	/// <summary>The nodes of the other file have no mesh, as in one with animations alone, so only the model knows how many there are.</summary>
	[Theory]
	[InlineData("Head", 2, false)]
	[InlineData("Head", 1, true)]
	[InlineData("Head", 3, true)]
	[InlineData("Hat", 1, true)]
	public void FromAnotherFileWithOtherWeights(string node, int count, bool isWarnedOf)
	{
		AddMesh("", Triangle(Target(1), Target(2)));
		_gltf.Nodes.AddRange(["""{"name":"Head","mesh":0}""", """{"name":"Hat"}"""]);
		var gltf = Load();
		using var other = new GltfBuilder();
		other.Nodes.Add($$"""{"name":"{{node}}"}""");
		// Two animations, one warning.
		for (var i = 0; i < 2; i++)
			other.Animations.Add($$$"""{"samplers":[{"input":{{{other.Floats(0f, 1f)}}},"output":{{{other.Floats(new float[2 * count])}}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"weights"}}]}""");
		gltf.AddAnimations(_gltf.Write("other.glb", File.ReadAllBytes(other.WriteGlb())), Clips, Graphs);

		if (isWarnedOf)
			Assert.Equal($"other.glb: animations[0] moves {count} weights of nodes[0], and that node of the model has {(node == "Head" ? 2 : 0)} morph targets", Assert.Single(gltf.Warnings));
		else
			Assert.Empty(gltf.Warnings);
	}

	[Fact]
	public void NumberByName()
	{
		var triangle = Triangle(Target(1), Target(2), Target(3));
		AddMesh(Names("nobody"), Triangle(Target(4)));
		AddMesh(Names("smile", "blink", "blink"), triangle);
		AddMesh(Names("blink", "smile", "other"), triangle);
		AddMesh("", triangle);
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)}");
		_gltf.Nodes.AddRange(["""{"mesh":0}""", """{"name":"Head"}""", """{"name":"Head","mesh":4}""", """{"name":"Head","mesh":1}""", """{"name":"Head","mesh":2}""", """{"name":"Hat","mesh":4}""", """{"name":"Mute","mesh":3}"""]);
		var gltf = Load();

		// The first node with targets, and the first target.
		Assert.Equal((0, 1), (gltf.MorphTarget("Head", "smile"), gltf.MorphTarget("Head", "blink")));
		void Missing(string node, string target, params string[] parts)
		{
			var message = Assert.Throws<KeyNotFoundException>(() => gltf.MorphTarget(node, target)).Message;
			Assert.All(parts, part => Assert.Contains(part, message));
		}
		Missing("Head", "other", "'Head'", "'other'", "'smile', 'blink'");
		Missing("Hat", "smile", "'Hat'", "no morph targets");
		Missing("Mute", "smile", "'Mute'", "no names");
		Missing("Nose", "smile", "no node 'Nose'", "one without a name", "'Head'", "'Mute'");
	}

	[Theory]
	[InlineData("""{"targetNames":["a"]}""", true)]
	[InlineData("""{"targetNames":["a","b","c"]}""", true)]
	[InlineData("""{"targetNames":["a",1]}""", true)]
	[InlineData("""{"targetNames":["a",null]}""", true)]
	[InlineData("""{"targetNames":["a","\ud800"]}""", true)]
	[InlineData("""{"targetNames":{"a":0,"b":1}}""", true)]
	[InlineData("""{"targetNames":"ab"}""", true)]
	[InlineData("""{"other":1}""", false)]
	[InlineData("[1]", false)]
	[InlineData("7", false)]
	public void NamesThatAreNoList(string extras, bool isWarnedOf)
	{
		AddMesh($",\"extras\":{extras}", Triangle(Target(1), Target(2)));
		var gltf = Load();
		if (isWarnedOf)
			Assert.Equal("meshes[0].extras.targetNames: is left out, as it is no list of 2 names", Assert.Single(gltf.Warnings));
		else
			Assert.Empty(gltf.Warnings);
		Assert.Empty(gltf.Meshes[0].MorphTargetNames);
		var targets = MeshOf(gltf.Meshes[0].Primitives[0]).MorphTargets!;
		Assert.Equal((null, null), (targets[0].Name, targets[1].Name));
		Assert.Equal(Some(2), targets[1].Positions);
	}

	[Fact]
	public void NamesWithoutTargets()
	{
		AddMesh(Names("a"), Primitive($"\"POSITION\":{_gltf.Floats(Corners)}", ""));
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		Assert.Empty(gltf.Meshes[0].MorphTargetNames);
	}

	/// <summary>Such files are wrong, but nothing is missing without the weights.</summary>
	[Fact]
	public void WeightsWithoutTargets()
	{
		AddMesh(",\"weights\":[0,0]", $$$"""{"attributes":{"POSITION":{{{_gltf.Floats(Corners)}}}}}""");
		_gltf.Nodes.AddRange(["""{"mesh":0,"weights":[1]}""", """{"mesh":0}"""]);
		var gltf = Load();

		Assert.Equal(["meshes[0].weights: is left out, as the mesh has no morph targets", "nodes[0].weights: is left out, as the mesh has no morph targets"], gltf.Warnings);
		var node = ChildrenOf(Spawn(gltf))[0];
		Assert.False(World.Has<MorphWeights>(node) || World.Has<MeshMorphWeights>(Assert.Single(ChildrenOf(node))));
	}

	[Fact]
	public void WithoutNormals()
	{
		// Two sides of a tent that share an edge, and a target that lifts one foot and pulls the other.
		Vector3[] positions = [new(0, 1, 0), new(0, 1, 1), new(-1, 0, 0), new(1, 0, 0)], moves = [default, default, new(0, 1, 0), new(1, 0, 2)];
		ushort[] indices = [0, 2, 1, 0, 1, 3];
		var wrong = _gltf.Floats(Some(9, 4));
		AddMesh("", Primitive($"\"POSITION\":{_gltf.Floats(positions)},\"TANGENT\":{_gltf.Floats(new Vector4[4])}", $",\"indices\":{_gltf.Indices(indices)}",
			// The format: without normals of the mesh those of its targets do not count, nor do tangents.
			$"{{\"POSITION\":{_gltf.Floats(moves)},\"NORMAL\":{wrong},\"TANGENT\":{wrong}}}", "{}"));
		var mesh = MeshOf(Load().Meshes[0].Primitives[0]);
		Assert.Null(mesh.MorphTargets![0].Tangents);
		foreach (var weights in new float[][] { [0, 0], [1, 0], [0, 1] })
		{
			var moved = MorphMath.Moved(mesh, weights);
			var flat = new Mesh { Positions = [.. indices.Select(i => positions[i] + moves[i] * weights[0])] };
			flat.ComputeNormals();
			for (var i = 0; i < indices.Length; i++)
			{
				Close(flat.Positions[i], moved.Positions[i]);
				Close(flat.Normals![i], moved.Normals![i]);
			}
		}
	}

	[Fact]
	public void UnusedVerticesAreDropped()
	{
		var six = _gltf.Floats(Some(0, 6));
		string Six(int seed) => $"{_gltf.Floats(Some(seed, 6))}";
		AddMesh("", Primitive($"\"POSITION\":{six},\"NORMAL\":{six},\"TANGENT\":{_gltf.Floats(new Vector4[6])}", $",\"indices\":{_gltf.Indices(5, 0, 3)}",
			$"{{\"POSITION\":{Six(1)},\"NORMAL\":{Six(2)},\"TANGENT\":{Six(3)}}}", $"{{\"NORMAL\":{Six(4)}}}"));
		var mesh = MeshOf(Load().Meshes[0].Primitives[0]);
		static Vector3[] Kept(int seed) => [Some(seed, 6)[5], Some(seed, 6)[0], Some(seed, 6)[3]];
		Assert.Equal(Kept(0), mesh.Positions);
		Assert.Equal([0u, 1, 2], mesh.Indices!);
		var targets = mesh.MorphTargets!;
		Assert.Equal([Kept(1), Kept(2), Kept(3)], new[] { targets[0].Positions, targets[0].Normals, targets[0].Tangents });
		Assert.Equal(Kept(4), targets[1].Normals!);
		Assert.Null(targets[1].Positions);
	}

	[Fact]
	public void SharedOnlyWhenTheSame()
	{
		var attributes = $"\"POSITION\":{_gltf.Floats(Corners)},\"NORMAL\":{_gltf.Floats(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ)}";
		var (one, two) = (Target(1), Target(2));
		var (a, b) = (Primitive(attributes, "", one, two), Primitive(attributes, "", two, one));
		AddMesh(Names("x", "y"), a, a, b);
		AddMesh(Names("x", "y"), a);
		AddMesh(Names("y", "x"), a);
		AddMesh("", a);
		AddMesh("", Primitive(attributes, ""));
		// Names say nothing of one without targets.
		AddMesh(Names("x", "y"), a, Primitive(attributes, ""));
		var made = Load().Meshes.SelectMany(mesh => mesh.Primitives).Select(primitive => primitive.Mesh).ToArray();
		// The names belong to the mesh too.
		Assert.Equal([0, 0, 2, 0, 4, 5, 6, 0, 6], made.Select(mesh => Array.IndexOf(made, mesh)));
		Assert.Equal(5, Meshes.Count);
	}

	[Fact]
	public void PrimitivesThatDifferInTheirTargetsAloneTakeNoTimeForEachOther()
	{
		var (file, mesh, positions) = (new GltfFile(), new MeshData { Weights = [0] }, new Vector3[3]);
		for (var i = 0; i < 80_000; i++)
			mesh.Primitives.Add(new() { Positions = positions, Targets = [new(null, new Vector3[3], null)] });
		file.Meshes.Add(mesh);
		var room = Gltf.Room;
		var time = Stopwatch.StartNew();
		_ = new GltfMeshes(file, "model.glb", ref room);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(5), $"{time.Elapsed}");
	}

	[Fact]
	public void ChannelWithoutTargets()
	{
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)}");
		_gltf.Nodes.Add("""{"name":"box","mesh":0}""");
		_gltf.AddMoves("go", (0, 0, 1));
		_gltf.Animations[0] = _gltf.Animations[0].Replace("\"channels\":[", """  "channels":[{"sampler":0,"target":{"node":0,"path":"weights"}},""");
		var gltf = Load();
		Assert.Equal("animations[0].channels[0]: is left out, as the mesh of nodes[0] has no morph targets", Assert.Single(gltf.Warnings));
		Assert.True(ClipOf(gltf, 0).TryGetCurves(AnimationTargetId.FromNames("box"), out var curves));
		Assert.Null(curves.Weights);
		Assert.Equal(1, curves.Translation!.End);
	}

	/// <summary>The targets of what is left out count, so the weights of such a mesh are no mistake.</summary>
	[Fact]
	public void MeshOfPoints()
	{
		AddMesh(",\"weights\":[1,0]", Primitive($"\"POSITION\":{_gltf.Floats(Corners)}", ",\"mode\":0", Target(1), Target(2)));
		_gltf.Nodes.Add("""{"mesh":0,"weights":[0,1]}""");
		Assert.Contains("lines and points", Assert.Single(Load().Warnings));
	}

	[Fact]
	public void TargetsMoveNoColoursAndUvs()
	{
		var target = $"{{\"POSITION\":{_gltf.Floats(Some(1))},\"TEXCOORD_0\":{_gltf.Floats(new Vector2[3])},\"COLOR_0\":{_gltf.Floats(Some(2))}}}";
		AddMesh("", Triangle(target, target));
		Assert.Equal(["TEXCOORD_0 of morph targets is not read", "COLOR_0 of morph targets is not read"], Load().Warnings);
	}

	[Fact]
	public void TargetsTakeRoom()
	{
		AddMesh("", Primitive($"\"POSITION\":{_gltf.Floats(Corners)}", $",\"indices\":{_gltf.Indices(0, 1, 2)}", Target(1), "{}"));
		_gltf.Nodes.AddRange(["""{"mesh":0}""", """{"mesh":0}"""]);
		// Three corners and their indices, as MeshesTogetherHaveALimit has them, 20 bytes for the joints and the number of each, 24 for each target, 200 for the objects of a target, and two weights for each node.
		const int Needed = 3 * 4 + 3 * (64 + 20 + 2 * 24) + 2 * 200 + 2 * 2 * 4;
		var before = Counts;
		Gltf Load(long room) => Gltf.From(GltfFile.Read(_gltf.WriteGlb()), "model.glb", _h.Images, Meshes, Materials, room);
		Assert.Contains("nodes[1]: ", Assert.Throws<InvalidDataException>(() => Load(Needed - 1)).Message);
		Assert.Contains("meshes[0]: ", Assert.Throws<InvalidDataException>(() => Load(Needed - 17)).Message);
		Assert.Equal(before, Counts);
		Assert.Single(Load(Needed).Meshes);
	}

	[Fact]
	public void EmptyTargetsTakeRoom()
	{
		// They move nothing, but there are objects for each.
		const int Count = 100_000, Needed = 3 * (64 + 20 + Count * 24) + Count * 200;
		AddMesh("", Primitive($"\"POSITION\":{_gltf.Floats(Corners)}", "", [.. Enumerable.Repeat("{}", Count)]));
		Gltf Load(long room) => Gltf.From(GltfFile.Read(_gltf.WriteGlb()), "model.glb", _h.Images, Meshes, Materials, room);
		Assert.Contains("too much memory", Assert.Throws<InvalidDataException>(() => Load(Needed - 1)).Message);
		Assert.Equal(Count, MeshOf(Load(Needed).Meshes[0].Primitives[0]).MorphTargets!.Length);
	}

	[Fact]
	public void Unload()
	{
		var before = Counts;
		AddMesh("", Triangle(Target(1)), Triangle(Target(2)));
		_gltf.Nodes.Add("""{"mesh":0}""");
		_gltf.Animations.Add($$$"""{"samplers":[{"input":{{{_gltf.Floats(0f, 1f)}}},"output":{{{_gltf.Floats(0f, 1f)}}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"weights"}}]}""");
		var gltf = Load();
		// Nothing says that morph targets are not read.
		Assert.Empty(gltf.Warnings);
		Assert.Equal((before.Item2 + 2, 1), (Meshes.Count, Clips.Count));
		gltf.Unload(_h.Images, Meshes, Materials, Clips, Graphs);
		Assert.Equal(before, Counts);
	}
}

/// <summary>Faces of files drawn on the GPU, against plain meshes of the shape that the formulas give what was written into the file.</summary>
public sealed class GltfFaceTests : BentScene, IDisposable
{
	private readonly GltfBuilder _gltf = new();
	private Action<Commands>? _next;

	public GltfFaceTests()
	{
		_h.App.AddPlugin(new AnimationPlugin());
		_h.App.AddSystem((Commands commands) =>
		{
			_next?.Invoke(commands);
			_next = null;
		}).InStage(Stage.Update).Build();
		_gltf.Materials.Add("""{"pbrMetallicRoughness":{"metallicFactor":0}}""");
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
	}

	public new void Dispose()
	{
		base.Dispose();
		_gltf.Dispose();
	}

	/// <summary>All of a mesh but its UVs and tangents.</summary>
	private string Primitive(Mesh mesh)
	{
		var attributes = $"\"POSITION\":{_gltf.Floats(mesh.Positions)}";
		if (mesh.Normals is { } normals)
			attributes += $",\"NORMAL\":{_gltf.Floats(normals)}";
		if (mesh is { Joints: { } joints, JointWeights: { } weights })
			attributes += $",\"JOINTS_0\":{_gltf.Accessor(joints, GltfBuilder.UShort, "VEC4", joints.Length)},\"WEIGHTS_0\":{_gltf.Floats(weights)}";
		var targets = (mesh.MorphTargets ?? []).Select(target => $"{{\"POSITION\":{_gltf.Floats(target.Positions!)}{(target.Normals is { } moves ? $",\"NORMAL\":{_gltf.Floats(moves)}" : "")}}}").ToArray();
		return $"{{\"attributes\":{{{attributes}}},\"indices\":{_gltf.Indices([.. mesh.Indices!.Select(i => (ushort)i)])},\"material\":0{(targets.Length > 0 ? $",\"targets\":[{string.Join(',', targets)}]" : "")}}}";
	}

	/// <summary>A file of one mesh, on a skeleton whose second joint is turned if it has joints.</summary>
	private Gltf Load(float[]? weights, params Mesh[] primitives)
	{
		_gltf.Meshes.Add($"{{\"primitives\":[{string.Join(',', primitives.Select(Primitive))}]{(weights is null ? "" : $",\"weights\":[{string.Join(',', weights.Select(weight => FormattableString.Invariant($"{weight}")))}]")}}}");
		if (primitives[0].Joints is null)
			_gltf.Nodes.Add("""{"mesh":0}""");
		else
		{
			_gltf.Nodes.AddRange(["""{"mesh":0,"skin":0}""", """{"children":[2]}""", """{"translation":[0,1,0],"rotation":[0,0,0.38268343,0.92387953]}"""]);
			_gltf.Skins.Add($"{{\"joints\":[1,2],\"inverseBindMatrices\":{_gltf.Floats(Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0))}}}");
		}
		var gltf = Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Standard, _h.App.GetResource<Assets<AnimationClip>>(), _h.App.GetResource<Assets<AnimationGraph>>());
		Assert.Empty(gltf.Warnings);
		return gltf;
	}

	/// <returns>What was spawned, its node with the mesh, and the skin of that.</returns>
	private (EntityView Root, EntityView Node, SkinnedMesh? Skin) Spawn(Gltf gltf, Transform at)
	{
		var root = 0ul;
		_next = commands => root = gltf.Spawn(commands).Insert(at).Id;
		Frame();
		var node = First(root);
		return (World.Entity(root), World.Entity(node), World.Has<SkinnedMesh>(First(node)) ? World.Get<SkinnedMesh>(First(node)) : null);

		ulong First(ulong parent)
		{
			foreach (var child in World.Get<Children>(parent))
				return child;
			throw new KeyNotFoundException();
		}
	}

	[GpuTheory]
	[BothWays(false, false)]
	[BothWays(false, true)]
	[BothWays(true, false)]
	[BothWays(true, true)]
	public void Face(bool hasJoints, bool hasWeights, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var mesh = SkinScene.Face(Bar(), hasJoints);
		float[] from = [-0.5f, 1, 0.25f], to = [1, 0, 0.75f];
		_gltf.Animations.Add($$$"""{"samplers":[{"input":{{{_gltf.Floats(0f, 1f)}}},"output":{{{_gltf.Floats<float>([.. from, .. to])}}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"weights"}}]}""");
		float[] weights = [0.5f, 0, 1];
		var gltf = Load(hasWeights ? weights : null, mesh);
		var (root, _, skin) = Spawn(gltf, Root());
		Assert.Equal(hasJoints, skin is not null);
		// As MorphDrawTests: the differences of normals are half floats.
		IsDrawnAs(root, mesh, hasWeights ? weights : [0, 0, 0], gltf.Materials[0].Material, skin, steps: 3);

		root.Get<AnimationPlayer>().Play(gltf.Animation(0));
		_h.App.GetResource<Time>().Frame = 0.25f;
		Frame();
		_h.App.GetResource<Time>().Frame = 0;
		IsDrawnAs(root, mesh, [.. from.Zip(to, (a, b) => a * 0.75f + b * 0.25f)], gltf.Materials[0].Material, skin, steps: 3);
	}

	[GpuTheory]
	[BothWays]
	public void FlatWithoutNormals(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var mesh = SkinScene.Face(SkinScene.Bar(), hasJoints: false);
		foreach (var target in mesh.MorphTargets!)
			target.Normals = null;
		var gltf = Load([0, 0, 1], mesh);
		var (root, _, _) = Spawn(gltf, Root());
		var got = Picture();
		root.Delete();

		// Without indices each triangle has a normal of its own.
		Mesh Flat(float weight)
		{
			var flat = new Mesh { Positions = [.. mesh.Indices!.Select(i => mesh.Positions[i] + mesh.MorphTargets![2].Positions![i] * weight)] };
			flat.ComputeNormals();
			return flat;
		}
		var (moved, resting) = (Flat(1), Flat(0));
		IsSame(PictureOf(gltf.Materials[0].Material, Root(), moved), got, 3);
		// The light tells the normals of the moved mesh from those of the resting one.
		moved.Normals = resting.Normals;
		Assert.InRange(Differing(PictureOf(gltf.Materials[0].Material, Root(), moved), got), 100, 64 * 64);
	}

	public enum Seam { BothMove, OneMovesButNotTheSeam, OneMoves }

	public static IEnumerable<object[]> Seams => from seam in Enum.GetValues<Seam>() from hasJoints in new[] { false, true } from isOnGpu in new[] { false, true } select (object[])[seam, hasJoints, isOnGpu];

	/// <summary>The bar in two parts, which meet at its middle.</summary>
	[GpuTheory]
	[MemberData(nameof(Seams))]
	public void TwoPrimitives(Seam seam, bool hasJoints, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var whole = Bar();
		if (!hasJoints)
			(whole.Joints, whole.JointWeights) = (null, null);
		whole.MorphTargets = [new() { Positions = [.. whole.Positions.Select(at => seam == Seam.OneMovesButNotTheSeam && at.Y <= 1 ? default : new Vector3(0.1f, 0.3f, 0))] }];
		Mesh Part(bool isUpper, bool hasTargets) => new()
		{
			Positions = whole.Positions, Normals = whole.Normals, Joints = whole.Joints, JointWeights = whole.JointWeights, MorphTargets = hasTargets ? whole.MorphTargets : null,
			Indices = [.. whole.Indices!.Chunk(3).Where(corners => corners.Average(i => whole.Positions[i].Y) > 1 == isUpper).SelectMany(corners => corners)],
		};
		Mesh[] parts = [Part(isUpper: false, hasTargets: seam == Seam.BothMove), Part(isUpper: true, hasTargets: true)];
		Assert.Equal(whole.Indices!.Length, parts.Sum(part => part.Indices!.Length));
		var gltf = Load([1], parts);
		var (root, _, skin) = Spawn(gltf, Root());
		if (seam != Seam.OneMoves)
		{
			IsDrawnAs(root, whole, [1], gltf.Materials[0].Material, skin);
			return;
		}
		var got = Picture();
		root.Set(Visibility.Hidden);
		var expected = PictureOf(gltf.Materials[0].Material, skin is null ? Root() : null, [.. parts.Select(part => Shape(part, [1], skin))]);
		IsSame(expected, got, 2);
		Assert.InRange(Differing(expected, PictureOf(gltf.Materials[0].Material, skin is null ? Root() : null, Shape(whole, [1], skin))), 20, 64 * 64);
	}

	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void TwoCopies(bool hasJoints, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var mesh = SkinScene.Face(Bar(), hasJoints);
		var gltf = Load([0.5f, 0, 0], mesh);
		var ((first, _, firstSkin), (second, node, secondSkin)) = (Spawn(gltf, Root(-0.7f)), Spawn(gltf, Root(0.7f)));
		float[] weights = [0, 1, -0.5f];
		weights.CopyTo(node.Get<MorphWeights>().Weights);
		var got = Picture();
		Assert.Single(Phases[0].Opaque);
		first.Set(Visibility.Hidden);
		second.Set(Visibility.Hidden);
		foreach (var (at, shown, skin) in new[] { (Root(-0.7f), new[] { 0.5f, 0, 0 }, firstSkin), (Root(0.7f), weights, secondSkin) })
			Spawn(Meshes.Add(Shape(mesh, shown, skin)), gltf.Materials[0].Material, skin is null ? at : null);
		IsSame(Picture(), got, 3);
	}
}
