using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>Animations that a model gets from other files, without a GPU.</summary>
public sealed class GltfOtherAnimationsTests : GltfModelTests
{
	/// <summary>The bones in the files of animations: in another order than in the model, as only their names count.</summary>
	private const int Spine = 0, Hips = 1;

	/// <summary>Two names with one hash, so that the nodes have one id.</summary>
	private const string Twin = "8yn0iYCKYHlIj4-BwPqk", OtherTwin = "GReLUrM4wMqfg9yzV3KQ";

	private static readonly AnimationTargetId HipsId = AnimationTargetId.FromNames("Hips"), SpineId = AnimationTargetId.FromNames("Hips", "Spine");

	/// <summary>Writes a file beside the model and returns its path.</summary>
	private string Write(string file, Action<GltfBuilder> fill)
	{
		using var other = new GltfBuilder();
		fill(other);
		return _gltf.Write(file, File.ReadAllBytes(other.WriteGlb()));
	}

	private static void AddBonesTo(GltfBuilder other, string hips = "Hips", string spine = "Spine")
		=> other.Nodes.AddRange([$$"""{"name":"{{spine}}"}""", $$"""{"name":"{{hips}}","children":[{{Spine}}]}"""]);

	/// <summary>Writes a file with the two bones and one animation of them.</summary>
	private string WriteMoves(string file, string animation, params (int Node, float From, float To)[] moves) => Write(file, other =>
	{
		AddBonesTo(other);
		other.AddMoves(animation, moves);
	});

	private void Add(Gltf gltf, string path, string? name = null) => gltf.AddAnimations(path, Clips, Graphs, name);

	private AnimationGraph GraphOf(Gltf gltf) => Graphs.TryGet(gltf.AnimationGraph!.Value, out var graph) ? graph : throw new KeyNotFoundException();

	private float X(ulong entity) => World.Get<Transform>(entity).Translation.X;

	[Fact]
	public void OtherFileMovesTheModel()
	{
		AddBody();
		var gltf = Load();
		Assert.Null(gltf.AnimationGraph);
		Add(gltf, WriteMoves("walk.glb", "mixamo.com", (Hips, 0, 4), (Spine, 1, 3)), "Walk");
		Assert.Empty(gltf.Warnings);
		Assert.Equal("Walk", Assert.Single(gltf.Animations).Name);
		Assert.Equal(1, ClipOf(gltf, 0).Duration);

		var root = Spawn(gltf);
		var (hips, spine, shapes) = PartsOf(root);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Walk"));
		Frame(.25f);
		// A quarter of the way from 0 to 4, and from 1 to 3.
		Matrix4x4[] joints = [Matrix4x4.CreateTranslation(1, 0, 0), Matrix4x4.CreateTranslation(1.5f + 1, 0, 0)];
		Close(joints[0], World.Get<GlobalTransform>(hips).Value);
		Close(joints[1], World.Get<GlobalTransform>(spine).Value);

		// Nothing is turned, so the box around the joints is the one around the vertices.
		var wanted = SkinMath.Bend(SkinScene.Bar(), new() { InverseBindposes = Bindposes }, joints);
		var box = World.Get<Aabb>(shapes[0]);
		var center = Vector3.Transform(box.Center, World.Get<GlobalTransform>(shapes[0]).Value);
		foreach (var points in new[] { wanted, Shown(shapes[0]) })
		{
			Close(points.Aggregate(Vector3.Min), center - box.HalfExtents);
			Close(points.Aggregate(Vector3.Max), center + box.HalfExtents);
		}
	}

	[Fact]
	public void SeveralFiles()
	{
		AddBody();
		var gltf = Load();
		Add(gltf, WriteMoves("walk.glb", "mixamo.com", (Hips, 0, 4)), "Walk");
		Add(gltf, WriteMoves("run.glb", "mixamo.com", (Hips, 10, 14)), "Run");
		Add(gltf, WriteMoves("wave.glb", "mixamo.com", (Spine, 0, 8)), "Wave");
		Assert.Empty(gltf.Warnings);
		Assert.Equal(["Walk", "Run", "Wave"], gltf.Animations.Select(a => a.Name));
		Assert.Equal((3, 1), (Clips.Count, Graphs.Count));
		Assert.Equal(3, gltf.Animations.Select(a => a.Node).Distinct().Count());
		Assert.All(gltf.Animations, a => Assert.Equal(a.Clip, GraphOf(gltf).Nodes[a.Node.Value].Clip));

		var root = 0ul;
		Run(commands =>
		{
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, gltf.Animation("Walk"), TimeSpan.Zero);
			root = gltf.Spawn(commands).Insert(player).Insert(transitions).Id;
		});
		var (hips, spine, _) = PartsOf(root);
		Frame(.25f);
		Assert.Equal(1, X(hips), 1e-5);
		World.Get<AnimationTransitions>(root).Play(ref World.Get<AnimationPlayer>(root), gltf.Animation("Run"), TimeSpan.FromSeconds(.5));
		Frame(.25f);
		// In the middle of the fade: Walk is half over, Run a quarter.
		Assert.Equal((2f + 11) / 2, X(hips), 1e-5);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Wave"));
		Frame(.25f);
		Assert.Equal(12, X(hips), 1e-5);
		Assert.Equal(2, X(spine), 1e-5);
	}

	[Fact]
	public void MaskByName()
	{
		AddBody();
		var gltf = Load();
		Add(gltf, WriteMoves("walk.glb", "Walk", (Hips, 0, 4), (Spine, 0, 8)));
		Add(gltf, WriteMoves("wave.glb", "Wave", (Hips, 10, 14), (Spine, 10, 18)));
		var graph = GraphOf(gltf);
		var upper = gltf.Targets("Spine");
		foreach (var target in upper)
			graph.AddTargetToMaskGroup(target, 0);
		foreach (var target in gltf.Targets().Except(upper))
			graph.AddTargetToMaskGroup(target, 1);
		graph.SetMask(gltf.Animation("Walk"), 0);
		graph.SetMask(gltf.Animation("Wave"), 1);

		var root = Spawn(gltf);
		var (hips, spine, _) = PartsOf(root);
		foreach (var animation in gltf.Animations)
			World.Get<AnimationPlayer>(root).Play(animation.Node);
		Frame(.25f);
		// Each has one bone for itself. Without masks both would be in the middle, at 6 and 7.
		Assert.Equal(1, X(hips), 1e-5);
		Assert.Equal(12, X(spine), 1e-5);
	}

	[Fact]
	public void BesideItsOwn()
	{
		AddBody();
		_gltf.AddMoves("Own", (1, 0, 8));
		var gltf = Load();
		var (own, graph) = (gltf.Animations[0], gltf.AnimationGraph);
		// It plays its own ones all the same, but gets no ids for what comes later.
		var earlier = Spawn(gltf);
		Add(gltf, WriteMoves("walk.glb", "Walk", (Hips, 0, 4)));

		Assert.Equal(["Own", "Walk"], gltf.Animations.Select(a => a.Name));
		Assert.Equal((own, graph), (gltf.Animations[0], gltf.AnimationGraph));
		Assert.Equal((own.Node, gltf.Animations[1].Node), (gltf.Animation("Own"), gltf.Animation("Walk")));
		Assert.All(gltf.Animations, a => Assert.Equal(a.Clip, GraphOf(gltf).Nodes[a.Node.Value].Clip));
		Assert.Equal((2, 1), (Clips.Count, Graphs.Count));

		var root = Spawn(gltf);
		foreach (var entity in new[] { root, earlier })
			foreach (var animation in gltf.Animations)
				World.Get<AnimationPlayer>(entity).Play(animation.Node);
		Frame(.25f);
		Assert.Equal((1, 2), (X(PartsOf(root).Hips), X(PartsOf(root).Spine)));
		Assert.Equal((0, 2), (X(PartsOf(earlier).Hips), X(PartsOf(earlier).Spine)));
	}

	[Fact]
	public void NodesOfTheUnionGetIds()
	{
		AddBody();
		_gltf.AddMoves("Own", (1, 0, 1));
		var gltf = Load();
		Add(gltf, WriteMoves("walk.glb", "Walk", (Hips, 0, 1)));
		var root = Spawn(gltf);
		var (hips, spine, _) = PartsOf(root);
		Assert.Equal((HipsId, SpineId), (World.Get<AnimationTargetId>(hips), World.Get<AnimationTargetId>(spine)));
		Assert.Equal((root, root), (World.Get<AnimatedBy>(hips).Player, World.Get<AnimatedBy>(spine).Player));
		var body = ChildrenOf(root)[1];
		Assert.False(World.Has<AnimationTargetId>(body) || World.Has<AnimatedBy>(body));
	}

	// Only a file made for it has such names. The clips know no more than the id.
	[Fact]
	public void NodesOfOneIdMoveTogether()
	{
		_gltf.Nodes.AddRange([$$"""{"name":"{{Twin}}"}""", $$"""{"name":"{{OtherTwin}}"}"""]);
		var gltf = Load();
		Add(gltf, Write("walk.glb", other =>
		{
			other.Nodes.Add($$"""{"name":"{{OtherTwin}}"}""");
			other.AddMoves("Walk", (0, 0, 4));
		}));
		Assert.Empty(gltf.Warnings);
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Walk"));
		Frame(.25f);
		Assert.Equal([1f, 1f], ChildrenOf(root).Select(X));
	}

	[Fact]
	public void AddsNothingElse()
	{
		var empty = Counts;
		AddBody();
		var gltf = Load();
		var before = Counts;
		Add(gltf, Write("walk.glb", other =>
		{
			AddBonesTo(other);
			other.AddMoves("Walk", (Hips, 0, 1));
			// It is not even decoded.
			other.Images.Add($$"""{"mimeType":"image/png","bufferView":{{other.View("no picture"u8)}}}""");
			other.Textures.Add("""{"source":0}""");
			other.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}""");
			other.Mesh($"\"POSITION\":{other.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))}", ",\"material\":0");
			other.Nodes.Add("""{"name":"Figure","mesh":0}""");
		}));
		Assert.Empty(gltf.Warnings);
		var (images, meshes, materials, clips, graphs) = before;
		Assert.Equal((images, meshes, materials, clips + 1, graphs + 1), Counts);
		Assert.Equal((3, 1, 1), (gltf.Nodes.Count, gltf.Meshes.Count, gltf.Materials.Count));
		gltf.Unload(_h.Images, Meshes, Materials, Clips, Graphs);
		Assert.Equal(empty, Counts);
	}

	[Fact]
	public void ClipAndTargets()
	{
		_gltf.Nodes.AddRange(["""{"name":"Hips","children":[1,2]}""", """{"name":"Spine","children":[3]}""", """{"name":"Leg"}""", "{}", """{"name":"Spine"}"""]);
		var without = Load();
		_gltf.AddMoves("Walk", (0, 0, 1));
		var gltf = Load();

		Assert.Equal((gltf.Animations[0].Clip, gltf.Animations[0].Clip), (gltf.Clip("Walk"), gltf.Clip(0)));
		var error = Assert.Throws<KeyNotFoundException>(() => gltf.Clip("Run")).Message;
		Assert.All(["'Run'", "'Walk'"], name => Assert.Contains(name, error));
		Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Clip(1));
		Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Clip(-1));

		var nameless = AnimationTargetId.FromNames("Hips", "Spine", "node 3");
		foreach (var model in new[] { gltf, without })
		{
			AnimationTargetId[] all = [HipsId, SpineId, AnimationTargetId.FromNames("Hips", "Leg"), nameless, AnimationTargetId.FromNames("Spine")];
			Assert.Equal(all.ToHashSet(), model.Targets().ToHashSet());
			Assert.Equal(all.Length, model.Targets().Length);
			// Of two with that name the first.
			Assert.Equal(new HashSet<AnimationTargetId> { SpineId, nameless }, model.Targets("Spine").ToHashSet());
			Assert.Equal(2, model.Targets("Spine").Length);
			Assert.Equal([AnimationTargetId.FromNames("Hips", "Leg")], model.Targets("Leg"));
			Assert.Contains("'Tail'", Assert.Throws<KeyNotFoundException>(() => model.Targets("Tail")).Message);
		}
		// It is the caller's.
		gltf.Targets()[0] = default;
		Assert.DoesNotContain(default, gltf.Targets());
	}

	[Fact]
	public void TargetsOfADeepChain()
	{
		const int Depth = 5_000, Start = 2_000;
		_gltf.Nodes.AddRange(Enumerable.Range(0, Depth).Select(i => $$"""{"name":"{{(i == Start ? "start" : "a")}}"{{(i == Depth - 1 ? "" : $",\"children\":[{i + 1}]")}}}"""));
		HashSet<AnimationTargetId> all = [], below = [];
		var id = AnimationTargetId.FromNames();
		for (var i = 0; i < Depth; i++)
		{
			id = id.Then(i == Start ? "start" : "a");
			all.Add(id);
			if (i >= Start)
				below.Add(id);
		}
		var gltf = Load();
		Assert.Equal((Depth, Depth - Start), (gltf.Targets().Length, gltf.Targets("start").Length));
		Assert.Equal(all, gltf.Targets().ToHashSet());
		Assert.Equal(below, gltf.Targets("start").ToHashSet());
	}

	[Theory]
	[InlineData("mixamorig:Hips", "mixamorig:Spine", "walk.glb: none of the 2 nodes", "'mixamorig:Hips/mixamorig:Spine'")]
	[InlineData("Hips", "Tail", "walk.glb: 1 of the 2 nodes", "'Hips/Tail'")]
	[InlineData("Hips", "Spine")]
	public void OtherNames(string hips, string spine, params string[] warned)
	{
		AddBody();
		var gltf = Load();
		Add(gltf, Write("walk.glb", other =>
		{
			AddBonesTo(other, hips, spine);
			other.AddMoves("Walk", (Hips, 0, 1), (Spine, 0, 1));
			// Each node counts once.
			other.AddMoves("Run", (Hips, 0, 1), (Spine, 0, 1));
		}));
		if (warned.Length == 0)
			Assert.Empty(gltf.Warnings);
		else
			Assert.All(warned, part => Assert.Contains(part, Assert.Single(gltf.Warnings)));
		Assert.Equal(["Walk", "Run"], gltf.Animations.Select(a => a.Name));
		Spawn(gltf);
	}

	[Fact]
	public void WarningsOfItsAnimationsComeAlong()
	{
		AddBody();
		var gltf = Load();
		void Add(string file, bool hasColors, bool smiles) => this.Add(gltf, Write(file, other =>
		{
			AddBonesTo(other);
			other.AddMoves("Walk", (Hips, 0, 1));
			other.Root.Add($$""" "extensionsUsed":["EXT_other"{{(smiles ? ",\"KHR_animation_pointer\"" : "")}}] """);
			var corners = other.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));
			other.Mesh($"\"POSITION\":{corners}{(hasColors ? $",\"COLOR_1\":{corners}" : "")}");
			other.Nodes.Add("""{"mesh":0}""");
			if (smiles)
				other.Animations.Add($$$"""{"samplers":[{"input":{{{other.Floats(0f, 1f)}}},"output":{{{other.Floats(0f, 1f)}}}}],"channels":[{"sampler":0,"target":{"node":2,"path":"weights"}}]}""");
		}));
		Add("colors.glb", hasColors: true, smiles: false);
		Assert.Empty(gltf.Warnings);
		string[] wanted = ["the extension KHR_animation_pointer is not read", "animations[1].channels[0]: is left out, as the mesh of nodes[2] has no morph targets"];
		Add("smile.glb", hasColors: false, smiles: true);
		Assert.Equal(wanted.Select(w => $"smile.glb: {w}"), gltf.Warnings);
		Add("both.glb", hasColors: true, smiles: true);
		Assert.Equal(wanted.Select(w => $"both.glb: {w}"), gltf.Warnings.Skip(2));
	}

	// Its values are read once for both, and the mesh comes first.
	[Fact]
	public void DamagedNumbersThatAMeshHasTooAreWarnedOf()
	{
		AddBody();
		var gltf = Load();
		Add(gltf, Write("walk.glb", other =>
		{
			AddBonesTo(other);
			var shared = other.Floats<Vector3>(new(float.NaN, 0, 0), new(1, 0, 0), new(0, 1, 0));
			other.Mesh($"\"POSITION\":{shared}");
			other.Animations.Add($$"""{"samplers":[{"input":{{other.Floats(0f, 1f, 2f)}},"output":{{shared}}}],"channels":[{"sampler":0,"target":{"node":{{Hips}},"path":"translation"} }]}""");
		}));
		Assert.Equal("walk.glb: accessors[0]: what is not a number is read as 0", Assert.Single(gltf.Warnings));
	}

	// 100 characters of each end stay, however long the way or a name on it is.
	[Fact]
	public void LongWayIsShortened()
	{
		AddBody();
		var gltf = Load();
		var (top, end) = (new string('t', 5_000), new string('e', 150));
		Add(gltf, Write("walk.glb", other =>
		{
			AddBonesTo(other, top, end);
			other.AddMoves("Walk", (Spine, 0, 1));
		}));
		Assert.EndsWith($" '{top[..100]} ... {end[..100]}'", Assert.Single(gltf.Warnings));
	}

	[Fact]
	public void ModelLoadedWithoutTheAssetsForThem()
	{
		AddBody();
		_gltf.AddMoves("Own", (1, 0, 8));
		var gltf = Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Materials);
		Add(gltf, WriteMoves("walk.glb", "Walk", (Hips, 0, 4)));
		// Its own ones are still left out.
		Assert.Contains("animations are left out", Assert.Single(gltf.Warnings));
		Assert.Equal("Walk", Assert.Single(gltf.Animations).Name);
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Walk"));
		Frame(.25f);
		Assert.Equal(1, X(PartsOf(root).Hips));
		Assert.False(World.Has<AnimatedBy>(PartsOf(root).Spine));
	}

	[Fact]
	public void NameIsForOne()
	{
		AddBody();
		var gltf = Load();
		var before = Counts;
		var path = Write("moves.glb", other =>
		{
			AddBonesTo(other);
			other.AddMoves("Walk", (Hips, 0, 1));
			other.AddMoves("Run", (Hips, 0, 1));
		});
		var error = Assert.Throws<ArgumentException>(() => Add(gltf, path, "Go"));
		Assert.Equal("name", error.ParamName);
		Assert.Contains("moves.glb", error.Message);
		Assert.Equal(before, Counts);
		Assert.Empty(gltf.Animations);
		Add(gltf, path);
		Assert.Equal(["Walk", "Run"], gltf.Animations.Select(a => a.Name));
	}

	[Theory]
	[InlineData("missing", typeof(FileNotFoundException), "walk.glb")]
	[InlineData("damaged", typeof(InvalidDataException), "walk.glb: animations[1]")]
	[InlineData("without animations", typeof(InvalidDataException), "walk.glb: has no animations")]
	[InlineData("two of one id", typeof(InvalidDataException), "walk.glb: animations[1]: nodes[3] has the same id")]
	[InlineData("graph removed", typeof(InvalidOperationException), "graph")]
	[InlineData("unloaded", typeof(InvalidOperationException), "unloaded")]
	public void NothingIsAddedWhenItThrows(string what, Type error, string message)
	{
		AddBody();
		_gltf.AddMoves("Own", (1, 0, 1));
		var gltf = Load();
		var path = Write("walk.glb", other =>
		{
			AddBonesTo(other);
			other.Nodes.AddRange([$$"""{"name":"{{Twin}}"}""", $$"""{"name":"{{OtherTwin}}"}"""]);
			if (what == "without animations")
				return;
			// The first one is good, and has a bone that the model has not.
			other.AddMoves("Walk", (Hips, 0, 1), (2, 0, 1));
			other.AddMoves("Run", what == "two of one id" ? [(2, 0, 1), (3, 0, 1)] : [(what == "damaged" ? 99 : Hips, 0, 1)]);
		});
		if (what == "missing")
			File.Delete(path);
		var (graph, animations, warnings) = (GraphOf(gltf), gltf.Animations.ToArray(), gltf.Warnings.ToArray());
		if (what == "graph removed")
			Graphs.Remove(gltf.AnimationGraph!.Value);
		if (what == "unloaded")
			gltf.Unload(_h.Images, Meshes, Materials, Clips, Graphs);
		var (before, handle, nodes) = (Counts, gltf.AnimationGraph, graph.Nodes.Count);

		var thrown = Record.Exception(() => Add(gltf, path));
		Assert.IsType(error, thrown);
		Assert.Contains(message, thrown.Message);
		Assert.Equal((before, handle, nodes), (Counts, gltf.AnimationGraph, graph.Nodes.Count));
		Assert.Equal(animations, gltf.Animations);
		Assert.Equal(warnings, gltf.Warnings);
		if (what is "graph removed" or "unloaded")
			return;
		var (hips, spine, _) = PartsOf(Spawn(gltf));
		Assert.Equal((false, true), (World.Has<AnimatedBy>(hips), World.Has<AnimatedBy>(spine)));
	}

	[Fact]
	public void LoaderNeedsThePlugin()
	{
		AddBody();
		var (model, walk) = (_gltf.WriteGlb(), WriteMoves("walk.glb", "Walk", (Hips, 0, 1)));
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		Exception? error = null;
		h.App.AddSystem((GltfLoader loader) =>
		{
			var gltf = loader.Load(model);
			error = Record.Exception(() => loader.LoadAnimations(walk, gltf));
			Assert.Empty(gltf.Animations);
			Assert.Empty(gltf.Warnings);
		}).InStage(Stage.Update).Build();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Contains(nameof(AnimationPlugin), Assert.IsType<InvalidOperationException>(error).Message);
	}

	[Fact]
	public void LoaderNeedsAModel()
	{
		Exception? error = null;
		_h.App.AddSystem((GltfLoader loader) => { error = Record.Exception(() => loader.LoadAnimations("walk.glb", null!)); }).InStage(Stage.Update).Build();
		Frame(0);
		Assert.Equal("into", Assert.IsType<ArgumentNullException>(error).ParamName);
	}

	[Theory]
	[InlineData(ThreadingMode.Auto)]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void OneSystemHoldsLoaderAndAssets(ThreadingMode mode)
	{
		AddBody();
		var (model, walk) = (_gltf.WriteGlb(), WriteMoves("walk.glb", "mixamo.com", (Hips, 0, 1)));
		var app = new App(mode);
		app.AddResource(new Assets<Image>());
		app.AddResource(new Assets<Mesh>());
		app.AddResource(new Assets<StandardMaterial>());
		app.AddResource(new Assets<AnimationClip>());
		app.AddResource(new Assets<AnimationGraph>());
		Gltf? gltf = null;
		AnimationNodeIndex added = default;
		app.AddSystem((GltfLoader loader, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var loaded = loader.Load(model);
			loader.LoadAnimations(walk, loaded, "Walk");
			clips.Value.GetMut(loaded.Clip("Walk")).Duration = 5;
			var graph = graphs.Value.GetMut(loaded.AnimationGraph!.Value);
			added = graph.AddClip(loaded.Clip("Walk"), .5f, graph.Root);
			gltf = loaded;
		}).InStage(Stage.Update).Build();
		app.Update();

		Assert.NotNull(gltf);
		Assert.True(app.GetResource<Assets<AnimationClip>>().TryGet(gltf.Clip("Walk"), out var clip));
		Assert.Equal(5, clip.Duration);
		Assert.True(app.GetResource<Assets<AnimationGraph>>().TryGet(gltf.AnimationGraph!.Value, out var graph));
		Assert.Equal([gltf.Animation("Walk"), added], graph.Nodes[graph.Root.Value].Children);
	}

	[Fact]
	public void ManyNodesAndAnimationsTakeNoTimeForEachOther()
	{
		const int Many = 50_000;
		static IEnumerable<string> Chain(string last)
			=> Enumerable.Range(0, Many).Select(i => i == Many - 1 ? $$"""{"name":"{{last}}"}""" : $$"""{"name":"a","children":[{{i + 1}}]}""");
		_gltf.Nodes.AddRange(Chain("a"));
		var gltf = Load();
		var path = Write("walk.glb", other =>
		{
			other.Nodes.AddRange(Chain("b"));
			var sampler = $$"""{"input":{{other.Floats(0f, 1f)}},"output":{{other.Floats<Vector3>(default, Vector3.One)}}}""";
			other.Animations.AddRange(Enumerable.Range(0, Many).Select(i => $$$"""{"samplers":[{{{sampler}}}],"channels":[{"sampler":0,"target":{"node":{{{i}}},"path":"translation"}}]}"""));
		});
		var time = Stopwatch.StartNew();
		Add(gltf, path);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
		Assert.Equal(Many, gltf.Animations.Count);
		Assert.Contains($"1 of the {Many} nodes", Assert.Single(gltf.Warnings));
	}
}
