using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcsRender;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>The parts of a model by their labels, and what follows when its file is read again.</summary>
public sealed class GltfFileChangesTests : IDisposable
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255);

	private readonly string _folder = Directory.CreateTempSubdirectory("tinyecs-gltf-").FullName;
	private RenderHarness _h = null!;

	public void Dispose()
	{
		_h?.Dispose();
		Directory.Delete(_folder, recursive: true);
	}

	private AssetServer Server => _h.App.GetResource<AssetServer>();
	private World World => _h.App.GetWorld();
	private Assets<T> All<T>() where T : notnull => _h.App.GetResource<Assets<T>>();

	private void Start(RenderDevice? device = null, SystemExecutor? executor = null)
	{
		_h = new(camera: false, plugins: app =>
		{
			app.AddPlugin(new AssetPlugin { FilePath = _folder });
			app.AddPlugin(new PbrPlugin());
			app.AddPlugin(new AnimationPlugin());
			app.AddPlugin(new GltfPlugin());
		}, device: device, executor: executor);
		World.Entity().Set(Transform.FromXYZ(0, 0, 5).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(Tonemapping.None).Set(new Camera3d())
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = _h.Target } });
	}

	private void Frames(int count = 3)
	{
		for (var i = 0; i < count; i++)
			_h.Frame();
	}

	/// <summary>A square in one colour, which the picture has, as "model.gltf" with "model.bin" and "model.png".</summary>
	/// <param name="pixel">Of the picture.</param>
	/// <param name="size">Of the square.</param>
	/// <param name="nodes">How many nodes show it.</param>
	/// <param name="moves">Whether they are animated.</param>
	/// <param name="name">Of the files, without what is after the dot.</param>
	private void Write(byte[] pixel, float size = 4, int nodes = 1, bool moves = true, string name = "model")
	{
		using var gltf = new GltfBuilder();
		gltf.Images.Add($$"""{"uri":"{{name}}.png"}""");
		gltf.Textures.Add("""{"source":0}""");
		gltf.Root.Add("\"extensionsUsed\":[\"KHR_materials_unlit\"]");
		gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"extensions":{"KHR_materials_unlit":{}}}""");
		var s = size / 2;
		gltf.Mesh($"\"POSITION\":{gltf.Floats<Vector3>(new(-s, -s, 0), new(s, -s, 0), new(s, s, 0), new(-s, -s, 0), new(s, s, 0), new(-s, s, 0))}", ",\"material\":0");
		for (var i = 0; i < nodes; i++)
			gltf.Nodes.Add($$"""{"name":"square{{i}}","mesh":0}""");
		if (moves)
			gltf.AddMoves("stay", (0, 0, 0));
		gltf.WriteGltf($"{name}.bin", $"{name}.gltf");
		foreach (var file in Directory.GetFiles(gltf.Folder))
			File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
		Png.Write(Path.Combine(_folder, $"{name}.png"), [.. Enumerable.Repeat(pixel, 16).SelectMany(bytes => bytes)], 4);
	}

	private int[] Counts => [All<Image>().Count, All<Mesh>().Count, All<StandardMaterial>().Count, All<AnimationClip>().Count, All<AnimationGraph>().Count, All<GltfScene>().Count, All<Gltf>().Count];

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PartsOfAModelAreLoadedByTheirLabels(bool threads)
	{
		Write([255, 0, 0, 255]);
		Start(new BlankDevice(), threads ? new ThreadedSystemExecutor(2) : null);
		var before = Counts;
		var group = new AssetGroup();
		var mesh = Server.Load<Mesh>(GltfAssetLabel.Primitive(0, 0).FromAsset("model.gltf"), group);
		var material = Server.Load<StandardMaterial>("model.gltf#Material0", group);
		var image = Server.Load<Image>("model.gltf#Texture0", group);
		var clip = Server.Load<AnimationClip>("model.gltf#Animation0", group);
		var scene = Server.Load<GltfScene>("model.gltf#Scene0", group);
		for (var i = 0; i < 4000 && !group.IsDone; i++)
		{
			_h.Frame();
			Thread.Sleep(5);
		}
		Assert.Empty(_h.Errors);
		Assert.Equal(5, group.Loaded);
		Assert.Equal(before.Select(count => count + 1), Counts);
		Assert.True(All<Gltf>().TryGet(Server.Load<Gltf>("model.gltf"), out var model));
		Assert.Equal((mesh, material), (model.Meshes[0].Primitives[0].Mesh, model.Materials[0].Material));
		Assert.Equal((image, clip), (model.Images[0].Image, model.Animations[0].Clip));
		Assert.True(All<GltfScene>().TryGet(scene, out var first) && ReferenceEquals(first, model.Scenes[0]));
		Assert.True(All<StandardMaterial>().TryGet(material, out var made) && made.BaseColorTexture == image);
		// So a scene that is saved knows them.
		Assert.Equal("model.gltf#Material0", Server.GetPath(model.Materials[0].Material));

		var none = Server.Load<StandardMaterial>(GltfAssetLabel.DefaultMaterial.FromAsset("model.gltf"));
		Frames(2);
		Assert.Contains("It has: Material0", Server.GetLoadError(none)!.Message);
		_h.Errors.Clear();
		Server.Unload(Server.Load<Gltf>("model.gltf"));
		Frames(1);
		Assert.Equal(before, Counts);
	}

	/// <summary>Each texture that the extensions name is an asset of the file as any other: its handle stays, and nothing is left behind.</summary>
	[Fact]
	public void MaterialExtensionsAreReadAgain()
	{
		string[] names = ["clearcoatTexture", "clearcoatRoughnessTexture", "clearcoatNormalTexture", "anisotropyTexture", "transmissionTexture", "diffuseTransmissionTexture", "thicknessTexture", "specularTexture", "specularColorTexture"];
		void WriteAll(float clearcoat)
		{
			using var gltf = new GltfBuilder();
			for (var i = 0; i < names.Length; i++)
			{
				gltf.Images.Add($$"""{"uri":"{{i}}.png"}""");
				gltf.Textures.Add($$"""{"source":{{i}}}""");
				Png.Write(Path.Combine(_folder, $"{i}.png"), [(byte)i, (byte)(clearcoat * 255), 0, 255], 1);
			}
			string Slots(int from, int count) => string.Join(',', Enumerable.Range(from, count).Select(i => $"\"{names[i]}\":{{\"index\":{i}}}"));
			gltf.Materials.Add("{\"extensions\":{" + string.Join(',',
				Extension("clearcoat", FormattableString.Invariant($"\"clearcoatFactor\":{clearcoat},{Slots(0, 3)}")), Extension("anisotropy", $"\"anisotropyStrength\":1,{Slots(3, 1)}"),
				Extension("transmission", $"\"transmissionFactor\":1,{Slots(4, 1)}"), Extension("diffuse_transmission", $"\"diffuseTransmissionFactor\":1,{Slots(5, 1)}"),
				Extension("volume", $"\"thicknessFactor\":1,{Slots(6, 1)}"), Extension("specular", Slots(7, 2))) + "}}");
			static string Extension(string name, string values) => $"\"KHR_materials_{name}\":{{{values}}}";
			Vector3 z = Vector3.UnitZ;
			gltf.Mesh($"\"POSITION\":{gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))},\"NORMAL\":{gltf.Floats(z, z, z)},\"TEXCOORD_1\":{gltf.Floats<Vector2>(new(clearcoat), new(0), new(1))}", ",\"material\":0");
			gltf.WriteGltf("model.bin", "model.gltf");
			foreach (var file in Directory.GetFiles(gltf.Folder))
				File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
		}
		static Handle<Image>[] TexturesOf(StandardMaterial m) => [m.ClearcoatTexture, m.ClearcoatRoughnessTexture, m.ClearcoatNormalTexture, m.AnisotropyTexture, m.SpecularTransmissionTexture, m.DiffuseTransmissionTexture,
			m.ThicknessTexture, m.SpecularTexture, m.SpecularTintTexture];

		WriteAll(0.5f);
		Start(new BlankDevice());
		var before = Counts;
		var handle = Server.Load<Gltf>("model.gltf");
		Frames(1);
		Assert.True(All<Gltf>().TryGet(handle, out var model));
		var (material, mesh) = (model.Materials[0].Material, model.Meshes[0].Primitives[0].Mesh);
		Assert.True(All<StandardMaterial>().TryGet(material, out var made));
		var (textures, counts) = (TexturesOf(made), Counts);
		Assert.Equal((before[0] + names.Length, names.Length), (counts[0], textures.Distinct().Count()));
		for (var i = 0; i < 50; i++)
		{
			var clearcoat = 0.25f + i % 3 / 4f;
			WriteAll(clearcoat);
			Assert.True(Server.Reload("model.gltf"));
			Frames(1);
			Assert.Equal(counts, Counts);
			Assert.True(All<StandardMaterial>().TryGet(material, out made) && All<Mesh>().TryGet(mesh, out var shape) && shape.Uvs1![0].X == clearcoat);
			Assert.Equal(clearcoat, made.Clearcoat);
			Assert.Equal(textures, TexturesOf(made));
			Assert.All(textures.Index(), texture => Assert.True(All<Image>().TryGet(texture.Item, out var image) && image.Data![0] == texture.Index && image.Data[1] == (byte)(clearcoat * 255)));
		}
		Assert.Empty(_h.Errors);
		Server.Unload(handle);
		Frames(1);
		Assert.Equal(before, Counts);
	}

	[GpuFact]
	public void WhatWasSpawnedShowsTheNewFile()
	{
		Write([255, 0, 0, 255], nodes: 1);
		Start();
		var before = Counts;
		var handle = Server.Load<Gltf>("model.gltf");
		Frames(1);
		_h.App.AddSystem((Commands commands, Res<Assets<Gltf>> models, Local<bool> done) =>
		{
			if (!done.Value && models.Value.TryGet(handle, out var model))
				model.Spawn(commands);
			done.Value = true;
		}).InStage(Stage.Update).Build();
		Frames();
		Assert.Empty(_h.Errors);
		Assert.Equal(Red, _h.Pixel(32, 32));
		var counts = Counts;

		// The picture alone, which the model names.
		Png.Write(Path.Combine(_folder, "model.png"), [.. Enumerable.Repeat<byte[]>([0, 255, 0, 255], 64).SelectMany(bytes => bytes)], 8);
		var now = Environment.TickCount64;
		Server.Touch(Path.Combine(_folder, "model.png"));
		Server.ReloadTouched(now + AssetServer.Quiet + 50);
		Frames();
		Assert.Equal(Green, _h.Pixel(32, 32));

		// The shape: so small that the middle is all of it.
		Assert.Equal(Green, _h.Pixel(32 - 12, 32));
		Write([255, 0, 0, 255], size: 0.5f);
		Assert.True(Server.Reload("model.gltf"));
		Frames();
		Assert.Equal((Red, Black), (_h.Pixel(32, 32), _h.Pixel(32 - 12, 32)));
		Assert.Equal(counts, Counts);

		// A damaged one leaves all as it is.
		File.WriteAllText(Path.Combine(_folder, "model.gltf"), "{");
		Server.Reload("model.gltf");
		Frames();
		Assert.Single(_h.Errors);
		_h.Errors.Clear();
		Assert.Equal(Red, _h.Pixel(32, 32));

		Server.Unload(handle);
		Frames();
		Assert.Equal(before, Counts);
		Assert.Equal(Black, _h.Pixel(32, 32));
		Assert.Empty(_h.Errors);
	}

	private int Squares()
	{
		var count = 0;
		foreach (var _ in World.Query<Data<GltfName>>())
			count++;
		return count;
	}

	[GpuFact]
	public void ARootSpawnsItsSceneAndAnewWhenTheFileWasReadAgain()
	{
		Write([255, 0, 0, 255]);
		Start();
		var root = World.Entity().Set(new GltfSceneRoot { Scene = Server.Load<GltfScene>("model.gltf#Scene0") }).ID;
		Frames();
		Assert.Empty(_h.Errors);
		Assert.Equal((Red, 1), (_h.Pixel(32, 32), Squares()));
		var graph = World.Get<AnimationGraphHandle>(root).Graph;
		All<Gltf>().TryGet(Server.Load<Gltf>("model.gltf"), out var model);
		World.Get<AnimationPlayer>(root).Play(model.Animation("stay")).Repeat();
		Frames();

		Write([0, 255, 0, 255], nodes: 3);
		Server.Reload("model.gltf");
		Frames();
		Assert.Equal((Green, 3), (_h.Pixel(32, 32), Squares()));
		// It goes on with what it was at.
		Assert.Equal(graph, World.Get<AnimationGraphHandle>(root).Graph);
		Assert.True(World.Get<AnimationPlayer>(root).IsPlaying(model.Animation("stay")));

		// Without the animation that is played.
		Write([255, 0, 0, 255], moves: false);
		Server.Reload("model.gltf");
		Frames();
		Assert.Equal((Red, 1), (_h.Pixel(32, 32), Squares()));

		// Another model.
		Write([0, 255, 0, 255], nodes: 2, name: "other");
		World.Get<GltfSceneRoot>(root).Scene = Server.Load<GltfScene>("other.gltf#Scene0");
		Frames();
		Assert.Equal((Green, 2), (_h.Pixel(32, 32), Squares()));
		Assert.NotEqual(graph, World.Get<AnimationGraphHandle>(root).Graph);

		World.Unset<GltfSceneRoot>(root);
		Frames();
		Assert.Equal(2, Squares());
		World.Delete(root);
		Frames();
		Assert.Equal((Black, 0), (_h.Pixel(32, 32), Squares()));
		Assert.Empty(_h.Errors);
	}

	// The outer one replaces the node that the inner one is below, in the frame in which that spawns too.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ARootBelowANodeOfAnotherLeavesNothing(bool innerFirst)
	{
		Write([255, 0, 0, 255], moves: false);
		Write([255, 0, 0, 255], name: "other");
		Start(new BlankDevice());
		var (outer, inner) = (World.Entity().ID, World.Entity().ID);
		if (!innerFirst)
		{
			// With the same components as the other: then the query finds them in this order.
			World.AddChild(World.Entity().ID, outer);
			World.AddChild(inner, World.Entity().ID);
		}
		World.Set(outer, new GltfSceneRoot { Scene = Server.Load<GltfScene>("model.gltf#Scene0") });
		Frames();
		foreach (var (node, _) in World.Query<Data<GltfName>>())
			World.AddChild(node.Ref, inner);
		World.Set(inner, new GltfSceneRoot { Scene = Server.Load<GltfScene>("other.gltf#Scene0") });
		Server.Reload("model.gltf");
		Frames();
		Assert.False(World.Exists(inner));
		Assert.Equal(1, Squares());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void ARootThatIsDespawnedInTheSameStageLeavesNothing()
	{
		Write([255, 0, 0, 255]);
		var root = 0ul;
		_h = new(camera: false, plugins: app =>
		{
			app.AddPlugin(new AssetPlugin { FilePath = _folder });
			app.AddPlugin(new PbrPlugin());
			app.AddPlugin(new AnimationPlugin());
			app.AddSystem((Commands commands) =>
			{
				if (root != 0)
					commands.Entity(root).Despawn();
			}).InStage(Stage.PreUpdate).Build();
			app.AddPlugin(new GltfPlugin());
		}, device: new BlankDevice());
		root = World.Entity().Set(new GltfSceneRoot { Scene = Server.Load<GltfScene>("model.gltf#Scene0") }).ID;
		Frames();
		Assert.False(World.Exists(root));
		Assert.Equal(0, Squares());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void TexturesOfOnePictureMayChangePlaces()
	{
		void Swap(int first, int second)
		{
			using var gltf = new GltfBuilder();
			gltf.Images.Add("""{"uri":"model.png"}""");
			gltf.Textures.AddRange(["""{"source":0}""", """{"source":0}"""]);
			foreach (var texture in new[] { first, second })
				gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":N}}}""".Replace("N", $"{texture}"));
			File.Copy(gltf.WriteGltf(name: "swap.gltf"), Path.Combine(_folder, "swap.gltf"), overwrite: true);
		}
		Write([255, 0, 0, 255]);
		Swap(0, 1);
		Start(new BlankDevice());
		Server.Load<Gltf>("swap.gltf");
		Frames();
		var image = Server.Load<Image>("swap.gltf#Texture1");
		var counts = Counts;
		foreach (var (first, second) in new[] { (1, 0), (0, 1), (1, 0) })
		{
			Swap(first, second);
			Server.Reload("swap.gltf");
			Frames();
			Assert.Empty(_h.Errors);
			Assert.Equal((counts[0], true), (Counts[0], Server.IsLoaded(image)));
		}
	}

	[Fact]
	public void ARootKeepsTheGraphAndThePlayerThatTheGameGaveIt()
	{
		Write([255, 0, 0, 255]);
		Start(new BlankDevice());
		var graph = All<AnimationGraph>().Add(AnimationGraph.FromClip(All<AnimationClip>().Add(new()), out var node));
		AnimationPlayer player = new();
		player.Play(node).Repeat();
		var root = World.Entity().Set(new AnimationGraphHandle { Graph = graph }).Set(player).Set(new GltfSceneRoot { Scene = Server.Load<GltfScene>("model.gltf#Scene0") }).ID;
		Frames();
		Server.Reload("model.gltf");
		Frames();
		Assert.Equal(1, Squares());
		Assert.Equal(graph, World.Get<AnimationGraphHandle>(root).Graph);
		Assert.True(World.Get<AnimationPlayer>(root).IsPlaying(node));
		Assert.Empty(_h.Errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AnimationsOfAnotherFileAreThereAgain(bool hasOwn)
	{
		Write([255, 0, 0, 255], moves: hasOwn);
		Write([255, 0, 0, 255], name: "walk");
		Start(new BlankDevice());
		var before = Counts;
		var handle = Server.Load<Gltf>("model.gltf", model => model.AddAnimations(Path.Combine(_folder, "walk.gltf"), All<AnimationClip>(), All<AnimationGraph>(), "walk"));
		Frames();
		Assert.Empty(_h.Errors);
		All<Gltf>().TryGet(handle, out var first);
		var (clip, graph, counts) = (first.Clip("walk"), first.AnimationGraph, Counts);

		Server.Reload("walk.gltf");
		Frames();
		All<Gltf>().TryGet(handle, out var second);
		Assert.NotSame(first, second);
		Assert.Equal((clip, graph), (second.Clip("walk"), second.AnimationGraph));
		Assert.Equal(counts, Counts);

		// Those that came later belong to the old one, and go with it.
		second.AddAnimations(Path.Combine(_folder, "walk.gltf"), All<AnimationClip>(), All<AnimationGraph>(), "late");
		Server.Reload("model.gltf");
		Frames();
		Assert.Equal(counts, Counts);
		Server.Unload(handle);
		Frames();
		Assert.Equal(before, Counts);
		Assert.Empty(_h.Errors);
	}

	// As a file of a hundred equal houses has.
	[Fact]
	public void PrimitivesThatAreAlikeStayOneMesh()
	{
		using var gltf = new GltfBuilder();
		var positions = gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));
		for (var i = 0; i < 3; i++)
			gltf.Mesh($"\"POSITION\":{positions}");
		File.Copy(gltf.WriteGlb(), Path.Combine(_folder, "a.glb"));
		Start(new BlankDevice());
		var before = All<Mesh>().Count;
		Server.Load<Gltf>("a.glb");
		Frames();
		Assert.Equal(before + 1, All<Mesh>().Count);
		Assert.Equal(Server.Load<Mesh>("a.glb#Mesh0/Primitive0"), Server.Load<Mesh>("a.glb#Mesh2/Primitive0"));
		Assert.True(Server.IsLoaded(Server.Load<StandardMaterial>(GltfAssetLabel.DefaultMaterial.FromAsset("a.glb"))));
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void ARootAllocatesNothingPerFrame()
	{
		Write([255, 0, 0, 255], moves: false);
		Start();
		World.Entity().Set(new GltfSceneRoot { Scene = Server.Load<GltfScene>("model.gltf#Scene0") });
		Frames();
		Assert.Equal(1, Squares());
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
	}
}
