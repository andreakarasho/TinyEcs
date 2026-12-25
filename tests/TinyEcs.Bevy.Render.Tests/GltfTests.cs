using System.Buffers.Binary;
using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcsRender;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>What a model becomes: assets and entities, without a GPU.</summary>
public sealed class GltfTests : IDisposable
{
	private static readonly Vector3[] Corners = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];

	private readonly GltfBuilder _gltf = new();
	private readonly RenderHarness _h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
	private Action<Commands>? _next;

	public GltfTests() => _h.App.AddSystem((Commands commands) =>
	{
		_next?.Invoke(commands);
		_next = null;
	}).InStage(Stage.Update).Build();

	public void Dispose()
	{
		_h.Dispose();
		_gltf.Dispose();
	}

	private World World => _h.App.GetWorld();
	private Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();
	private Assets<StandardMaterial> Materials => _h.App.GetResource<Assets<StandardMaterial>>();
	private (int, int, int) Counts => (_h.Images.Count, Meshes.Count, Materials.Count);

	private Gltf Load() => Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Materials);

	/// <summary>With this many bytes for the meshes and pictures.</summary>
	private Gltf Load(long room) => Gltf.From(GltfFile.Read(_gltf.WriteGlb()), "model.glb", _h.Images, Meshes, Materials, room);

	/// <summary>Runs a system once, in a frame.</summary>
	private void Run(Action<Commands> system)
	{
		_next = system;
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private ulong Spawn(Gltf gltf, int? scene = null, Transform? at = null)
	{
		var root = 0ul;
		Run(commands =>
		{
			var spawned = gltf.Spawn(commands, scene);
			if (at is { } transform)
				spawned.Insert(transform);
			root = spawned.Id;
		});
		return root;
	}

	private ulong[] ChildrenOf(ulong entity)
	{
		List<ulong> children = [];
		if (World.Has<Children>(entity))
			foreach (var child in World.Get<Children>(entity))
				children.Add(child);
		return [.. children];
	}

	private ulong OnlyChild(ulong entity) => Assert.Single(ChildrenOf(entity));

	private T Only<T>(ulong root) where T : struct
	{
		var node = OnlyChild(root);
		Assert.True(World.Has<T>(node));
		return World.Get<T>(node);
	}

	private Mesh MeshOf(Handle<Mesh> handle) => Meshes.TryGet(handle, out var mesh) ? mesh : throw new KeyNotFoundException();
	private StandardMaterial MaterialOf(Handle<StandardMaterial> handle) => Materials.TryGet(handle, out var material) ? material : throw new KeyNotFoundException();
	private Image ImageOf(Handle<Image> handle) => _h.Images.TryGet(handle, out var image) ? image : throw new KeyNotFoundException($"{handle}");

	private void AddMesh(string more = "", string attributes = "") => _gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)}{attributes}", more);

	private byte[] PngOf(int width, params byte[] rgba)
	{
		var path = Path.Combine(_gltf.Folder, "made.png");
		Png.Write(path, rgba, width);
		return File.ReadAllBytes(path);
	}

	private void AddImage(params byte[] encoded) => _gltf.Images.Add($$"""{"name":"picture{{_gltf.Images.Count}}","bufferView":{{_gltf.View(encoded)}}}""");

	private void AddRedTexture(string sampler = "")
	{
		if (_gltf.Images.Count == 0)
			AddImage(PngOf(1, 255, 0, 0, 255));
		_gltf.Textures.Add($$"""{"source":0{{sampler}}}""");
	}

	/// <summary>A material that has the texture at 0 as its base colour.</summary>
	private StandardMaterial LoadTextured() => LoadMaterial("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}""");

	private StandardMaterial LoadMaterial(string json)
	{
		_gltf.Materials.Add(json);
		return MaterialOf(Load().Materials[^1].Material);
	}

	[Fact]
	public void HierarchySpawns()
	{
		AddMesh();
		_gltf.Nodes.Add("""{"name":"arm","translation":[1,0,0],"children":[1]}""");
		_gltf.Nodes.Add("""{"translation":[0,2,0],"mesh":0}""");
		_gltf.Scenes.Add("""{"name":"all","nodes":[0]}""");
		var gltf = Load();
		var root = Spawn(gltf);
		var arm = OnlyChild(root);
		var hand = OnlyChild(arm);
		var shape = OnlyChild(hand);

		Assert.Equal(new(1, 2, 0), World.Get<GlobalTransform>(hand).Translation);
		Assert.Equal(new(1, 2, 0), World.Get<GlobalTransform>(shape).Translation);
		Assert.Equal("arm", World.Get<GltfName>(arm).Value);
		Assert.False(World.Has<GltfName>(hand));
		Assert.Equal(gltf.Meshes[0].Primitives[0].Mesh, World.Get<Mesh3d>(shape).Mesh);

		var moved = Spawn(gltf, 0, Transform.FromXYZ(10, 0, 0) with { Scale = new(2) });
		Assert.Equal(new(12, 4, 0), World.Get<GlobalTransform>(OnlyChild(OnlyChild(moved))).Translation);

		Assert.Equal("all", Assert.Single(gltf.Scenes).Name);
		Assert.Equal([0], gltf.Scenes[0].Nodes);
		Assert.Equal((2, "arm"), (gltf.Nodes.Count, gltf.Nodes[0].Name));
		Assert.Equal([1], gltf.Nodes[0].Children);
		Assert.Equal((new Vector3(0, 2, 0), 0), (gltf.Nodes[1].Transform.Translation, gltf.Nodes[1].Mesh));
		Assert.Empty(gltf.Warnings);
	}

	[Fact]
	public void HidingTheRootHidesTheModel()
	{
		AddMesh();
		_gltf.Nodes.Add("""{"children":[1]}""");
		_gltf.Nodes.Add("""{"mesh":0}""");
		var root = Spawn(Load());
		var shape = OnlyChild(OnlyChild(OnlyChild(root)));
		Assert.True(World.Get<InheritedVisibility>(shape).Value);
		World.Get<Visibility>(root) = Visibility.Hidden;
		_h.Frame();
		Assert.False(World.Get<InheritedVisibility>(shape).Value);
	}

	[Fact]
	public void ScenesAreChosen()
	{
		// The node "both" is in two scenes.
		foreach (var name in new[] { "one", "two", "both" })
			_gltf.Nodes.Add($$"""{"name":"{{name}}"}""");
		_gltf.Scenes.AddRange(["""{"nodes":[0,2]}""", """{"nodes":[1,2]}"""]);
		_gltf.Root.Add("\"scene\":1");
		var gltf = Load();

		string[] Names(ulong root) => [.. ChildrenOf(root).Select(child => World.Get<GltfName>(child).Value)];
		Assert.Equal(1, gltf.DefaultScene);
		Assert.Equal(["two", "both"], Names(Spawn(gltf)));
		Assert.Equal(["one", "both"], Names(Spawn(gltf, 0)));
		Run(commands =>
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Spawn(commands, 2));
			Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Spawn(commands, -1));
		});
	}

	[Fact]
	public void MeshOfTwoPrimitives()
	{
		var positions = _gltf.Floats(Corners);
		_gltf.Materials.AddRange(["""{"name":"a"}""", """{"name":"b"}"""]);
		_gltf.Meshes.Add($$"""{"name":"pair","primitives":[{"attributes":{"POSITION":{{positions}}},"material":1},{"attributes":{"POSITION":{{positions}}},"material":0}]}""");
		_gltf.Nodes.Add("""{"mesh":0}""");
		var gltf = Load();
		var shapes = ChildrenOf(OnlyChild(Spawn(gltf)));

		Assert.Equal("pair", gltf.Meshes[0].Name);
		Assert.Equal(["a", "b"], gltf.Materials.Select(m => m.Name));
		Assert.Equal([gltf.Materials[1].Material, gltf.Materials[0].Material], shapes.Select(s => World.Get<MeshMaterial3d<StandardMaterial>>(s).Material));
		Assert.Equal(gltf.Meshes[0].Primitives.Select(p => p.Material), shapes.Select(s => World.Get<MeshMaterial3d<StandardMaterial>>(s).Material));
		// The same triangles are one mesh.
		Assert.Equal(1, Meshes.Count);
	}

	[Fact]
	public void SpawnTwiceShares()
	{
		AddMesh();
		_gltf.Nodes.Add("""{"mesh":0}""");
		var gltf = Load();
		var (first, second) = (Spawn(gltf), Spawn(gltf));
		var (one, two) = (OnlyChild(OnlyChild(first)), OnlyChild(OnlyChild(second)));
		Assert.NotEqual(one, two);
		Assert.Equal(World.Get<Mesh3d>(one).Mesh, World.Get<Mesh3d>(two).Mesh);
		Assert.Equal(World.Get<MeshMaterial3d<StandardMaterial>>(one).Material, World.Get<MeshMaterial3d<StandardMaterial>>(two).Material);

		Run(commands => commands.Entity(first).Despawn());
		Assert.False(World.Exists(one));
		Assert.True(World.Exists(second) && World.Exists(two));
		Assert.Equal(two, OnlyChild(OnlyChild(second)));
		Assert.Equal(1, Meshes.Count);
	}

	[Fact]
	public void ImagesHaveMipmaps()
	{
		AddRedTexture();
		var image = ImageOf(LoadTextured().BaseColorTexture);
		Assert.True(image.Mipmaps);
		Assert.Equal((1, 1), (image.Width, image.Height));
		Assert.Equal([255, 0, 0, 255], image.Data);
	}

	[Fact]
	public void NormalMapIsLinearAndColourIsSrgb()
	{
		for (var i = 0; i < 5; i++)
		{
			AddImage(PngOf(1, (byte)i, 0, 0, 255));
			_gltf.Textures.Add($$"""{"source":{{i}}}""");
		}
		var material = LoadMaterial("""
			{"pbrMetallicRoughness":{"baseColorTexture":{"index":0},"metallicRoughnessTexture":{"index":1}},
			"normalTexture":{"index":2},"occlusionTexture":{"index":3},"emissiveTexture":{"index":4}}
			""");
		void Is(int picture, ImageFormat format, Handle<Image> handle) => Assert.Equal((picture, format), (ImageOf(handle).Data![0], ImageOf(handle).Format));
		Is(0, ImageFormat.Rgba8UnormSrgb, material.BaseColorTexture);
		Is(1, ImageFormat.Rgba8Unorm, material.MetallicRoughnessTexture);
		Is(2, ImageFormat.Rgba8Unorm, material.NormalMapTexture);
		Is(3, ImageFormat.Rgba8Unorm, material.OcclusionTexture);
		Is(4, ImageFormat.Rgba8UnormSrgb, material.EmissiveTexture);
	}

	[Fact]
	public void OneImageUsedAsBothIsLoadedTwice()
	{
		var before = _h.Images.Count;
		AddRedTexture();
		AddRedTexture();
		_gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0},"metallicRoughnessTexture":{"index":1}},"occlusionTexture":{"index":0}}""");
		var gltf = Load();
		var material = MaterialOf(gltf.Materials[0].Material);
		Assert.Equal(before + 2, _h.Images.Count);
		Assert.NotEqual(material.BaseColorTexture, material.OcclusionTexture);
		Assert.Equal(material.OcclusionTexture, material.MetallicRoughnessTexture);
		Assert.Equal([material.BaseColorTexture, material.OcclusionTexture], gltf.Images.Select(i => i.Image));
		Assert.All(gltf.Images, i => Assert.Equal("picture0", i.Name));
	}

	[Fact]
	public void PictureThatNoMaterialUsesIsNotLoaded()
	{
		AddImage(1, 2, 3);
		var gltf = Load();
		Assert.Empty(gltf.Images);
		Assert.Empty(gltf.Warnings);
	}

	[Theory]
	[InlineData("", ImageFilter.Linear, ImageAddressMode.Repeat, ImageAddressMode.Repeat)]
	[InlineData("\"magFilter\":9728,\"minFilter\":9987,\"wrapS\":33071,\"wrapT\":33648", ImageFilter.Nearest, ImageAddressMode.ClampToEdge, ImageAddressMode.MirrorRepeat)]
	[InlineData("\"magFilter\":9729,\"minFilter\":9984,\"wrapS\":33648,\"wrapT\":10497", ImageFilter.Linear, ImageAddressMode.MirrorRepeat, ImageAddressMode.Repeat)]
	[InlineData("\"minFilter\":9728", ImageFilter.Linear, ImageAddressMode.Repeat, ImageAddressMode.Repeat)]
	[InlineData("\"minFilter\":9984", ImageFilter.Linear, ImageAddressMode.Repeat, ImageAddressMode.Repeat)]
	[InlineData("\"minFilter\":9986", ImageFilter.Linear, ImageAddressMode.Repeat, ImageAddressMode.Repeat)]
	[InlineData("\"minFilter\":9985", ImageFilter.Linear, ImageAddressMode.Repeat, ImageAddressMode.Repeat)]
	public void SamplerModesAndFilter(string sampler, ImageFilter filter, ImageAddressMode u, ImageAddressMode v)
	{
		_gltf.Samplers.Add($"{{{sampler}}}");
		AddRedTexture(",\"sampler\":0");
		var image = ImageOf(LoadTextured().BaseColorTexture);
		Assert.Equal((filter, u, v), (image.Filter, image.AddressMode, image.AddressModeV ?? image.AddressMode));
	}

	[Fact]
	public void OnePictureWithTwoSamplersIsTwoImages()
	{
		_gltf.Samplers.Add("""{"wrapS":33071}""");
		AddRedTexture();
		AddRedTexture(",\"sampler\":0");
		var material = LoadMaterial("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"emissiveTexture":{"index":1}}""");
		Assert.Equal(ImageAddressMode.Repeat, ImageOf(material.BaseColorTexture).AddressMode);
		Assert.Equal(ImageAddressMode.ClampToEdge, ImageOf(material.EmissiveTexture).AddressMode);
	}

	[Fact]
	public void MissingNormalsAreFlat()
	{
		// Two sides of a tent that share an edge.
		var positions = _gltf.Floats<Vector3>(new(0, 1, 0), new(0, 1, 1), new(-1, 0, 0), new(1, 0, 0));
		var (tangents, uvs) = (_gltf.Floats(new Vector4(9, 9, 9, 9), default, default, default), _gltf.Floats<Vector2>(new(0, 0), new(0, 1), new(1, 0), new(1, 1)));
		_gltf.Mesh($"\"POSITION\":{positions},\"TANGENT\":{tangents},\"TEXCOORD_0\":{uvs}", $",\"indices\":{_gltf.Indices(0, 2, 1, 0, 1, 3)}");
		var mesh = MeshOf(Load().Meshes[0].Primitives[0].Mesh);

		Assert.Null(mesh.Indices);
		Assert.Equal([new(0, 1, 0), new(-1, 0, 0), new(0, 1, 1), new(0, 1, 0), new(0, 1, 1), new(1, 0, 0)], mesh.Positions);
		Assert.Equal([new(0, 0), new(1, 0), new(0, 1), new(0, 0), new(0, 1), new(1, 1)], mesh.Uvs);
		var s = MathF.Sqrt(.5f);
		for (var i = 0; i < 6; i++)
			Assert.True(Vector3.Distance(new(i < 3 ? -s : s, s, 0), mesh.Normals![i]) < 1e-6f, $"{i}: {mesh.Normals[i]}");
		// The format: tangents without normals are ignored.
		Assert.Null(mesh.Tangents);
	}

	[Fact]
	public void MissingTangentsAreMadeOnlyForANormalMap()
	{
		AddRedTexture();
		_gltf.Materials.AddRange(["{}", """{"normalTexture":{"index":0}}"""]);
		var normals = $",\"NORMAL\":{_gltf.Floats(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ)}";
		var uvs = $",\"TEXCOORD_0\":{_gltf.Floats<Vector2>(new(0, 1), new(1, 1), new(0, 0))}";
		var positions = $"\"POSITION\":{_gltf.Floats(Corners)}";
		var own = $",\"TANGENT\":{_gltf.Floats(Vector4.One, Vector4.One, Vector4.One)}";
		_gltf.Mesh(positions + normals + uvs, ",\"material\":0");
		_gltf.Mesh(positions + normals + uvs, ",\"material\":1");
		_gltf.Mesh(positions + normals + uvs + own, ",\"material\":1");
		_gltf.Mesh(positions + normals, ",\"material\":1");
		_gltf.Mesh(positions + uvs + own, ",\"material\":1");
		var gltf = Load();
		Mesh At(int i) => MeshOf(gltf.Meshes[i].Primitives[0].Mesh);

		Assert.Null(At(0).Tangents);
		Assert.All(At(1).Tangents!, t => Assert.Equal(new(1, 0, 0, 1), t));
		Assert.All(At(2).Tangents!, t => Assert.Equal(Vector4.One, t));
		// Without UVs the map is the same everywhere, as every other texture.
		Assert.Equal(3, At(3).Tangents!.Length);
		// The normals were missing, so the tangents of the file do not count.
		Assert.All(At(4).Tangents!, t => Assert.Equal(new(1, 0, 0, 1), t));
	}

	[Fact]
	public void NoMaterialIsTheFormatsDefault()
	{
		_gltf.Materials.Add("""{"name":"own"}""");
		AddMesh();
		var gltf = Load();
		Assert.Equal(["own", null], gltf.Materials.Select(m => m.Name));
		Assert.Equal(gltf.Materials[1].Material, gltf.Meshes[0].Primitives[0].Material);
		var material = MaterialOf(gltf.Materials[1].Material);
		Assert.Equal((Color.White, 1f, 1f, CullMode.Back, false), (material.BaseColor, material.Metallic, material.PerceptualRoughness, material.CullMode, material.Unlit));
	}

	[Fact]
	public void MaterialsAreRead()
	{
		var material = LoadMaterial("""
			{"pbrMetallicRoughness":{"baseColorFactor":[0.5,0.25,0,0.75],"metallicFactor":0.2,"roughnessFactor":0.3},"alphaMode":"MASK","alphaCutoff":0.4,"doubleSided":true}
			""");
		Assert.True(Vector4.Distance(new(.5f, .25f, 0, .75f), material.BaseColor.ToLinear()) < 1e-5f, $"{material.BaseColor}");
		Assert.Equal((.2f, .3f, CullMode.None, true), (material.Metallic, material.PerceptualRoughness, material.CullMode, material.DoubleSided));
		Assert.Equal(AlphaMode.Mask(.4f), material.AlphaMode);
		Assert.Equal(AlphaMode.Blend, LoadMaterial("""{"alphaMode":"BLEND"}""").AlphaMode);
		Assert.Equal((AlphaMode.Opaque, CullMode.Back), (LoadMaterial("{}").AlphaMode, LoadMaterial("{}").CullMode));
	}

	private void AddLight(string json)
	{
		_gltf.Root.Add($$$""" "extensions":{"KHR_lights_punctual":{"lights":[{{{json}}}]}} """);
		_gltf.Nodes.Add("""{"extensions":{"KHR_lights_punctual":{"light":0}}}""");
	}

	[Fact]
	public void LightsBecomeLumens()
	{
		AddLight("""{"type":"point","intensity":10,"color":[1,0.5,0]}""");
		var light = Only<PointLight>(Spawn(Load()));
		Assert.Equal(40 * MathF.PI, light.Intensity, 1e-3f);
		Assert.Equal((20f, 0f), (light.Range, light.Radius));
		Assert.True(Vector4.Distance(new(1, .5f, 0, 1), light.Color.ToLinear()) < 1e-5f, $"{light.Color}");
	}

	[Fact]
	public void LightsWithoutARangeWarnOnce()
	{
		_gltf.Root.Add("""  "extensions":{"KHR_lights_punctual":{"lights":[{"type":"point"},{"type":"spot","spot":{}},{"type":"point","range":7}]}}""");
		Assert.Equal("lights without a range end at 20 m here, which the file does not ask for", Assert.Single(Load().Warnings));

		_gltf.Root[0] = """  "extensions":{"KHR_lights_punctual":{"lights":[{"type":"directional"},{"type":"point","range":7}]}}""";
		Assert.Empty(Load().Warnings);
	}

	[Fact]
	public void DirectionalLightsStayLux()
	{
		AddLight("""{"type":"directional","intensity":3}""");
		var root = Spawn(Load());
		Assert.Equal((3f, Color.White), (Only<DirectionalLight>(root).Illuminance, Only<DirectionalLight>(root).Color));
	}

	[Fact]
	public void SpotLightsKeepTheirAngles()
	{
		AddLight("""{"type":"spot","intensity":10,"range":7,"spot":{"innerConeAngle":0.2,"outerConeAngle":0.6}}""");
		var light = Only<SpotLight>(Spawn(Load()));
		Assert.Equal((.2f, .6f, 7f, 0f), (light.InnerAngle, light.OuterAngle, light.Range, light.Radius));
		Assert.Equal(40 * MathF.PI, light.Intensity, 1e-3f);
	}

	[Fact]
	public void CameraIsSpawnedInactive()
	{
		_gltf.Cameras.Add("""{"type":"perspective","perspective":{"yfov":0.7,"znear":0.2}}""");
		_gltf.Cameras.Add("""{"type":"perspective","perspective":{"yfov":0.7,"znear":0.2,"zfar":50}}""");
		_gltf.Cameras.Add("""{"type":"orthographic","orthographic":{"xmag":9,"ymag":5,"znear":0,"zfar":30}}""");
		for (var i = 0; i < 3; i++)
			_gltf.Nodes.Add($$"""{"camera":{{i}}}""");
		var cameras = ChildrenOf(Spawn(Load()));
		Projection Lens(int i) => World.Get<Projection>(cameras[i]);

		Assert.All(cameras, c => Assert.True(World.Has<Camera3d>(c) && World.Has<Tonemapping>(c) && !World.Get<Camera>(c).IsActive));
		Assert.Equal((ProjectionKind.Perspective, .7f, .2f, 1000f), (Lens(0).Kind, Lens(0).Fov, Lens(0).Near, Lens(0).Far));
		Assert.Equal(50, Lens(1).Far);
		Assert.Equal((ProjectionKind.Orthographic, 0f, 30f), (Lens(2).Kind, Lens(2).Near, Lens(2).Far));
		var area = Lens(2).Area(new(200, 100));
		Assert.Equal((new Vector2(-10, -5), new Vector2(10, 5)), (area.Min, area.Max));
	}

	[Fact]
	public void UnlitEmissiveStrengthAndTextureTransform()
	{
		AddRedTexture();
		var material = LoadMaterial("""
			{"emissiveFactor":[1,0.5,0],"extensions":{"KHR_materials_unlit":{},"KHR_materials_emissive_strength":{"emissiveStrength":4}},
			"pbrMetallicRoughness":{"baseColorTexture":{"index":0,"extensions":{"KHR_texture_transform":{"offset":[0,1],"rotation":1.57079632679,"scale":[0.5,0.5]}}}}}
			""");
		Assert.True(material.Unlit);
		Assert.Equal((new Vector3(4, 2, 0), 0f), (material.Emissive, material.EmissiveExposureWeight));
		// The example of the extension: the lower left quarter of the image, turned clockwise.
		void Goes(Vector2 from, Vector2 to) => Assert.True(Vector2.Distance(to, Vector2.Transform(from, material.UvTransform)) < 1e-6f, $"{from} to {Vector2.Transform(from, material.UvTransform)}");
		Goes(new(0, 0), new(0, 1));
		Goes(new(1, 0), new(0, .5f));
		Goes(new(0, 1), new(.5f, 1));
		Goes(new(1, 1), new(.5f, .5f));
	}

	private static string OfNames(params string[] names) => "\"extensionsRequired\":[" + string.Join(',', names.Select(name => $"\"KHR_materials_{name}\"")) + "]";

	[Fact]
	public void MaterialExtensions()
	{
		_gltf.Root.Add(OfNames("clearcoat", "anisotropy", "transmission", "diffuse_transmission", "volume", "ior", "specular"));
		for (var i = 0; i < 9; i++)
		{
			AddImage(PngOf(1, (byte)i, 0, 0, 255));
			_gltf.Textures.Add($$"""{"source":{{i}}}""");
		}
		var material = LoadMaterial("""
			{"extensions":{
			"KHR_materials_clearcoat":{"clearcoatFactor":0.9,"clearcoatTexture":{"index":0},"clearcoatRoughnessFactor":0.2,"clearcoatRoughnessTexture":{"index":1},"clearcoatNormalTexture":{"index":2}},
			"KHR_materials_anisotropy":{"anisotropyStrength":0.6,"anisotropyRotation":1.5,"anisotropyTexture":{"index":3}},
			"KHR_materials_transmission":{"transmissionFactor":0.8,"transmissionTexture":{"index":4}},
			"KHR_materials_diffuse_transmission":{"diffuseTransmissionFactor":0.3,"diffuseTransmissionTexture":{"index":5}},
			"KHR_materials_volume":{"thicknessFactor":2,"thicknessTexture":{"index":6},"attenuationDistance":3,"attenuationColor":[0.5,0.25,1]},
			"KHR_materials_ior":{"ior":1.33},
			"KHR_materials_specular":{"specularFactor":0.5,"specularTexture":{"index":7},"specularColorFactor":[1,0.25,4],"specularColorTexture":{"index":8}}}}
			""");
		void Is(int picture, Handle<Image> handle, ImageFormat format = ImageFormat.Rgba8Unorm) => Assert.Equal((picture, format), (ImageOf(handle).Data![0], ImageOf(handle).Format));
		Assert.Equal((.9f, .2f), (material.Clearcoat, material.ClearcoatPerceptualRoughness));
		Is(0, material.ClearcoatTexture);
		Is(1, material.ClearcoatRoughnessTexture);
		Is(2, material.ClearcoatNormalTexture);
		Assert.Equal((.6f, 1.5f), (material.AnisotropyStrength, material.AnisotropyRotation));
		Is(3, material.AnisotropyTexture);
		Assert.Equal((.8f, .3f), (material.SpecularTransmission, material.DiffuseTransmission));
		Is(4, material.SpecularTransmissionTexture);
		Is(5, material.DiffuseTransmissionTexture);
		Assert.Equal((2f, 3f, 1.33f), (material.Thickness, material.AttenuationDistance, material.Ior));
		Assert.True(Vector4.Distance(new(.5f, .25f, 1, 1), material.AttenuationColor.ToLinear()) < 1e-5f);
		Is(6, material.ThicknessTexture);
		Is(7, material.SpecularTexture);
		Is(8, material.SpecularTintTexture, ImageFormat.Rgba8UnormSrgb);
		// As the format has it: ((ior - 1) / (ior + 1))², times the colour, times the factor.
		var f0 = material.SpecularTint.ToLinear().AsVector3() * material.Reflectance;
		f0 = f0 * f0 * 0.16f;
		Assert.True(Vector3.Distance(new Vector3(1, .25f, 4) * MathF.Pow(.33f / 2.33f, 2) * .5f, f0) < 1e-5f, $"{f0}");
	}

	[Theory]
	// One of it all, but what the format gives by itself.
	[InlineData("""{"KHR_materials_ior":{},"KHR_materials_specular":{}}""", 0.04f)]
	[InlineData("""{"KHR_materials_specular":{"specularFactor":0}}""", 0f)]
	[InlineData("""{"KHR_materials_ior":{"ior":1}}""", 0f)]
	// For old materials: all is reflected.
	[InlineData("""{"KHR_materials_ior":{"ior":0}}""", 1f)]
	// Never more than all.
	[InlineData("""{"KHR_materials_ior":{"ior":3},"KHR_materials_specular":{"specularColorFactor":[9,9,9]}}""", 1f)]
	public void WhatIsReflectedFromTheFront(string extensions, float expected)
	{
		var material = LoadMaterial($"{{\"extensions\":{extensions}}}");
		var f0 = material.SpecularTint.ToLinear().AsVector3() * material.Reflectance;
		Assert.True(Vector3.Distance(new(expected), f0 * f0 * 0.16f) < 1e-5f, $"{f0 * f0 * 0.16f}");
	}

	[Fact]
	public void MaterialWithoutExtensionsIsAsEver()
	{
		var (material, usual) = (LoadMaterial("""{"extensions":{"KHR_materials_volume":{},"KHR_materials_clearcoat":{},"KHR_materials_anisotropy":{},"KHR_materials_transmission":{}}}"""), new StandardMaterial());
		Assert.Equal((usual.Reflectance, usual.SpecularTint, usual.Ior, usual.AttenuationDistance, usual.AttenuationColor), (material.Reflectance, material.SpecularTint, material.Ior, material.AttenuationDistance, material.AttenuationColor));
		Assert.Equal((0f, 0f, 0f, 0f, 0f), (material.Clearcoat, material.AnisotropyStrength, material.SpecularTransmission, material.DiffuseTransmission, material.Thickness));
		// Nothing of it is in a shader.
		Assert.Equal(0u, FeaturesOf(material));

		static uint FeaturesOf<T>(T material) where T : struct, IMaterial<T> => material.Features;
	}

	[Fact]
	public void SecondUvsAreForLightmaps()
	{
		Vector2[] uvs = [new(.1f), new(.2f), new(.3f)];
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)},\"TEXCOORD_1\":{_gltf.Floats(uvs)}");
		// Of the last corners alone: the vertices are made anew.
		var many = _gltf.Floats<Vector3>([.. Enumerable.Repeat(Vector3.One, 20), .. Corners]);
		_gltf.Mesh($"\"POSITION\":{many},\"NORMAL\":{many},\"TEXCOORD_1\":{_gltf.Floats<Vector2>([.. new Vector2[20], .. uvs])}", $",\"indices\":{_gltf.Indices(20, 21, 22)}");
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		foreach (var mesh in gltf.Meshes)
			Assert.Equal(uvs, MeshOf(mesh.Primitives[0].Mesh).Uvs1);
	}

	[Fact]
	public void WhatOfTheExtensionsIsNotUsedIsAWarning()
	{
		AddRedTexture();
		_gltf.Root.Add(""" "extensionsUsed":["KHR_materials_sheen","KHR_materials_dispersion","KHR_materials_clearcoat"]""");
		_gltf.Materials.Add("""
			{"extensions":{"KHR_materials_sheen":{},"KHR_materials_clearcoat":{"clearcoatFactor":1,"clearcoatNormalTexture":{"index":0,"scale":0.5},"clearcoatTexture":{"index":0,"texCoord":1}},
			"KHR_materials_diffuse_transmission":{"diffuseTransmissionFactor":1,"diffuseTransmissionColorFactor":[1,0,0]},
			"KHR_materials_specular":{"specularTexture":{"index":0,"extensions":{"KHR_texture_transform":{"offset":[0.5,0]}}}}}}
			""");
		var warnings = Load().Warnings;
		Assert.Equal(6, warnings.Count);
		foreach (var part in new[] { "KHR_materials_sheen", "KHR_materials_dispersion", "clearcoatNormalTexture: its scale 0.5", "clearcoatTexture: is left out", "KHR_materials_diffuse_transmission: its colour", "specularTexture: is shown with" })
			Assert.Contains(warnings, warning => warning.Contains(part));
	}

	/// <summary>Drawn, not only read: no two bindings are at odds.</summary>
	[GpuFact]
	public void ModelWithAllExtensionsIsDrawn()
	{
		AddRedTexture();
		_gltf.Materials.Add("""
			{"extensions":{"KHR_materials_clearcoat":{"clearcoatFactor":1,"clearcoatNormalTexture":{"index":0}},"KHR_materials_anisotropy":{"anisotropyStrength":1},
			"KHR_materials_transmission":{"transmissionFactor":0.5},"KHR_materials_volume":{"thicknessFactor":1,"attenuationDistance":1},"KHR_materials_specular":{"specularColorTexture":{"index":0}}}}
			""");
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(Corners)},\"NORMAL\":{_gltf.Floats(Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ)},\"TEXCOORD_0\":{_gltf.Floats<Vector2>(new(0, 1), new(1, 1), new(0, 0))}", ",\"material\":0");
		_gltf.Nodes.Add("""{"mesh":0}""");
		_gltf.Scenes.Add("""{"nodes":[0]}""");
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var meshes = h.App.GetResource<Assets<Mesh>>();
		var gltf = Gltf.FromFile(_gltf.WriteGlb(), h.Images, meshes, h.App.GetResource<Assets<StandardMaterial>>());
		Assert.True(meshes.TryGet(gltf.Meshes[0].Primitives[0].Mesh, out var mesh) && mesh.Tangents is not null);
		h.App.AddSystem((Commands commands) => { gltf.Spawn(commands); }).InStage(Stage.Startup).Build();
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0.3f, 0.3f, 2)).Set(new Camera3d()).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		world.Entity().Set(new DirectionalLight { Illuminance = 3000 }).Set(Transform.FromXYZ(0, 0, 1).LookingAt(Vector3.Zero, Vector3.UnitY));
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.True(h.Pixel(32, 32).R > 50, $"{h.Pixel(32, 32)}");
	}

	[Fact]
	public void WhatAMaterialAsksForAndDoesNotGetIsAWarning()
	{
		AddRedTexture();
		const string Moved = "\"index\":0,\"extensions\":{\"KHR_texture_transform\":{\"offset\":[0.5,0]}}";
		// All alike: nothing to say. A scale of 1 is what is shown.
		_gltf.Materials.Add($$$"""{"pbrMetallicRoughness":{"baseColorTexture":{ {{{Moved}}} } },"normalTexture":{ {{{Moved}}},"scale":1},"occlusionTexture":{ {{{Moved}}},"strength":1}}""");
		_gltf.Materials.Add($$$"""{"pbrMetallicRoughness":{"baseColorTexture":{ {{{Moved}}} } },"emissiveTexture":{"index":0},"normalTexture":{ {{{Moved}}},"scale":2}}""");
		_gltf.Materials.Add($$$"""{"occlusionTexture":{ {{{Moved}}},"strength":0.5}}""");
		Assert.Collection(Load().Warnings,
			w => Assert.Equal("materials[1].emissiveTexture: is shown with the KHR_texture_transform of the base colour, as only that is used", w),
			w => Assert.Equal("materials[1].normalTexture: its scale 2 is not used, only 1", w),
			w => Assert.Equal("materials[2].occlusionTexture: is shown with the KHR_texture_transform of the base colour, as only that is used", w),
			w => Assert.Equal("materials[2].occlusionTexture: its strength 0.5 is not used, only 1", w));
	}

	[Fact]
	public void BrokenPictureIsLeftOutWithAWarning()
	{
		var cut = PngOf(2, [.. Enumerable.Repeat((byte)7, 16)])[..45];
		AddImage(cut);
		AddImage(1, 2, 3, 4);
		AddImage(); // no byte at all
		AddRedTexture();
		_gltf.Textures.AddRange(["""{"source":1}""", """{"source":2}"""]);
		_gltf.Materials.Add("""{"emissiveTexture":{"index":0},"pbrMetallicRoughness":{"baseColorTexture":{"index":1},"metallicRoughnessTexture":{"index":2}},"occlusionTexture":{"index":0}}""");
		var gltf = Load();
		var material = MaterialOf(gltf.Materials[0].Material);
		Assert.Equal((default, default, default), (material.BaseColorTexture, material.EmissiveTexture, material.MetallicRoughnessTexture));
		Assert.Empty(gltf.Images);
		// Each once, though the first is used twice.
		Assert.Equal(["images[0]", "images[1]", "images[2]"], gltf.Warnings.Select(w => w[..9]).Order());
		Assert.All(gltf.Warnings, w => Assert.Contains("is left out", w));
	}

	[Fact]
	public void DamagedJpegIsLeftOutWithAWarning() => DamagedPictures.InTime(() =>
	{
		var wrong = DamagedPictures.Jpeg;
		wrong[4] = 0xA7;
		AddImage(DamagedPictures.Jpeg);
		AddImage(DamagedPictures.Jpeg[..15]);
		AddImage(wrong);
		_gltf.Textures.AddRange(["""{"source":0}""", """{"source":1}""", """{"source":2}"""]);
		_gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"emissiveTexture":{"index":1},"normalTexture":{"index":2}}""");
		var gltf = Load();
		Assert.Equal("picture0", Assert.Single(gltf.Images).Name);
		Assert.Equal(["images[1]: is left out", "images[2]: is left out"], gltf.Warnings.Select(w => w[..22]).Order());
	});

	[Fact]
	public void PngChunkLengthsTakeNoMemory()
	{
		for (var i = 0; i < 12; i++)
		{
			AddImage(DamagedPictures.WithLength(PngOf(4, [.. Enumerable.Repeat((byte)i, 64)]), "IDAT", 500_000_000));
			_gltf.Textures.Add($$"""{"source":{{i}}}""");
			_gltf.Materials.Add($$$"""{"emissiveTexture":{"index":{{{i}}} }}""");
		}
		var (path, before) = (_gltf.WriteGlb(), GC.GetAllocatedBytesForCurrentThread());
		var gltf = Gltf.FromFile(path, _h.Images, Meshes, Materials);
		Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10_000_000);
		Assert.Empty(gltf.Images);
		Assert.Equal(12, gltf.Warnings.Count);
	}

	/// <summary>A PNG or JPEG that has nothing but a header.</summary>
	private static byte[] Header(bool jpeg, int width, int height)
	{
		if (jpeg)
			return [0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 0xFF, 0xD9];
		byte[] png = [0x89, .. "PNG\r\n\x1a\n"u8, 0, 0, 0, 13, .. "IHDR"u8, .. new byte[8], 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, .. "IDAT"u8, 0, 0, 0, 0, 0];
		BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), width);
		BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), height);
		return png;
	}

	[Theory]
	[InlineData(false, 100_000, 100_000, "says that it is too large")]
	[InlineData(false, 32_000, 32_000, "32000x32000 pixels are more than")] // grey, of which the decoder takes as many
	[InlineData(true, 65_000, 65_000, "65000x65000 pixels are more than")]
	public void PictureThatIsTooLargeIsRefusedBeforeItIsDecoded(bool jpeg, int width, int height, string problem)
	{
		AddImage(Header(jpeg, width, height));
		AddRedTexture();
		_gltf.Materials.Add("""{"emissiveTexture":{"index":0}}""");
		var (path, before) = (_gltf.WriteGlb(), GC.GetTotalAllocatedBytes(true));
		var gltf = Gltf.FromFile(path, _h.Images, Meshes, Materials);
		Assert.InRange(GC.GetTotalAllocatedBytes(true) - before, 0, 10_000_000);
		Assert.Empty(gltf.Images);
		Assert.StartsWith("images[0]: is left out", Assert.Single(gltf.Warnings));
		Assert.Contains(problem, gltf.Warnings[0]);
	}

	[Fact]
	public void PicturesTogetherHaveALimit()
	{
		for (var i = 0; i < 3; i++)
		{
			AddImage(PngOf(2, [.. Enumerable.Repeat((byte)i, 64)])); // 2x8: 64 bytes, and more than that as a file
			_gltf.Textures.Add($$"""{"source":{{i}}}""");
			_gltf.Materials.Add($$$"""{"emissiveTexture":{"index":{{{i}}} }}""");
		}
		var size = PngOf(2, [.. Enumerable.Repeat((byte)0, 64)]).Length;
		var gltf = Load(size * 2 + 20);
		Assert.Equal(["picture0", "picture1"], gltf.Images.Select(i => i.Name));
		Assert.StartsWith("images[2]: is left out", Assert.Single(gltf.Warnings));
		Assert.Contains("together", gltf.Warnings[0]);
	}

	[Fact]
	public void MeshesTogetherHaveALimit()
	{
		AddMesh();
		AddMesh();
		var before = Counts;
		Assert.Contains("model.glb: meshes[1]", Assert.Throws<InvalidDataException>(() => Load(3 * 64 * 2 - 1)).Message);
		Assert.Equal(before, Counts);
		Assert.Equal(2, Load(3 * 64 * 2).Meshes.Count);
	}

	[Fact]
	public void ThousandPrimitivesOfOneAccessorHoldItOnce()
	{
		const int Count = 1000;
		var positions = _gltf.Floats([.. Enumerable.Range(0, Count * 3).Select(i => new Vector3(i, i % 2, 0))]);
		var normals = _gltf.Floats([.. Enumerable.Range(0, Count * 3).Select(i => new Vector3(0, 0, 1 + i))]);
		List<string> primitives = [];
		for (var i = 0; i < Count; i++)
		{
			var first = (ushort)(i * 3);
			primitives.Add($$"""{"attributes":{"POSITION":{{positions}},"NORMAL":{{normals}}},"indices":{{_gltf.Indices((ushort)(first + 2), first, (ushort)(first + 1), first, (ushort)(first + 1), (ushort)(first + 2))}}}""");
		}
		// The last one again, and one that uses all.
		primitives.Add(primitives[^1]);
		primitives.Add($$"""{"attributes":{"POSITION":{{positions}},"NORMAL":{{normals}} } }""");
		_gltf.Meshes.Add($$"""{"primitives":[{{string.Join(',', primitives)}}]}""");
		var made = Assert.Single(Load().Meshes).Primitives;

		Assert.Equal(Count + 2, made.Count);
		Assert.Equal(made[Count - 1].Mesh, made[Count].Mesh);
		Assert.Equal(Count + 1, Meshes.Count);
		Assert.Equal(Count * 3 * 2, made.Select(p => p.Mesh).Distinct().Sum(m => MeshOf(m).Positions.Length));
		var mesh = MeshOf(made[500].Mesh);
		Assert.Equal([new(1502, 0, 0), new(1500, 0, 0), new(1501, 1, 0)], mesh.Positions);
		Assert.Equal([new(0, 0, 1503), new(0, 0, 1501), new(0, 0, 1502)], mesh.Normals!);
		Assert.Equal([0u, 1, 2, 1, 2, 0], mesh.Indices!);
	}

	[Fact]
	public void FailedLoadAddsNothing()
	{
		var before = Counts;
		AddRedTexture();
		_gltf.Materials.Add("""{"emissiveTexture":{"index":0}}""");
		AddMesh(",\"material\":0");
		_gltf.Nodes.Add("""{"mesh":0,"children":[0]}""");
		var error = Assert.Throws<InvalidDataException>(() => Load());
		Assert.Contains("model.glb", error.Message);
		Assert.Contains("nodes[0]", error.Message);
		Assert.Throws<FileNotFoundException>(() => Gltf.FromFile(Path.Combine(_gltf.Folder, "none.glb"), _h.Images, Meshes, Materials));
		Assert.Equal(before, Counts);
	}

	[Fact]
	public void UnloadRemovesTheAssets()
	{
		var before = Counts;
		AddRedTexture();
		_gltf.Materials.Add("""{"emissiveTexture":{"index":0}}""");
		AddMesh(",\"material\":0");
		AddMesh();
		_gltf.Nodes.Add("""{"mesh":0}""");
		var gltf = Load();
		Assert.NotEqual(before, Counts);
		gltf.Unload(_h.Images, Meshes, Materials);
		Assert.Equal(before, Counts);
		// Its places are taken by others, which a second call leaves alone.
		AddMesh();
		var other = Load();
		gltf.Unload(_h.Images, Meshes, Materials);
		MeshOf(other.Meshes[0].Primitives[0].Mesh);
		Run(commands => Assert.Throws<InvalidOperationException>(() => gltf.Spawn(commands)));
	}

	[Fact]
	public void LoaderLoadsAndUnloads()
	{
		AddMesh();
		var (path, before) = (_gltf.WriteGlb(), Counts);
		Gltf? model = null;
		_h.App.AddSystem((GltfLoader loader) =>
		{
			if (model is null)
				model = loader.Load(path);
			else
				loader.Unload(model);
		}).InStage(Stage.PreUpdate).Build();
		_h.Frame();
		Assert.Equal(1, Meshes.Count);
		_h.Frame();
		Assert.Equal(before, Counts);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void LoaderDeclaresItsAccess()
	{
		var access = new GltfLoader().GetAccess();
		Assert.Equal(new HashSet<Type> { typeof(Assets<Image>), typeof(Assets<Mesh>), typeof(Assets<StandardMaterial>), typeof(Assets<AnimationClip>), typeof(Assets<AnimationGraph>) }, access.WriteResources);
		Assert.Empty(access.ReadResources);

		Assert.False(RunTogether((Res<Assets<Mesh>> _, Barrier both) => both.SignalAndWait(300), new Assets<Mesh>()));
		Assert.True(RunTogether((Res<string> _, Barrier both) => both.SignalAndWait(10_000), "unrelated"));

		// Whether a system with a GltfLoader is still in its run while another one is.
		static bool RunTogether<T>(Func<Res<T>, Barrier, bool> meet, T resource) where T : notnull
		{
			using var both = new Barrier(2);
			var app = new App(ThreadingMode.Multi);
			app.AddResource(new Assets<Image>());
			app.AddResource(new Assets<StandardMaterial>());
			app.AddResource(new Assets<Mesh>());
			app.AddResource(resource);
			var met = false;
			app.AddSystem((GltfLoader _) => { both.SignalAndWait(resource is string ? 10_000 : 300); }).InStage(Stage.Update).Build();
			app.AddSystem((Res<T> other) => { met = meet(other, both); }).InStage(Stage.Update).Build();
			app.Update();
			return met;
		}
	}

	[Fact]
	public void DeepChainNeedsNoStack()
	{
		const int Depth = 100_000;
		for (var i = 0; i < Depth; i++)
			_gltf.Nodes.Add(i == Depth - 1 ? """{"translation":[1,0,0]}""" : $$"""{"translation":[1,0,0],"children":[{{i + 1}}]}""");
		Exception? error = null;
		// A call for each node would need several megabytes.
		var thread = new Thread(() =>
		{
			try
			{
				var node = Spawn(Load());
				var depth = 0;
				for (; World.Has<Children>(node); depth++)
					node = OnlyChild(node);
				Assert.Equal(Depth, depth);
				Assert.Equal(new(Depth, 0, 0), World.Get<GlobalTransform>(node).Translation);
			}
			catch (Exception e)
			{
				error = e;
			}
		}, 512 * 1024);
		thread.Start();
		thread.Join();
		Assert.Null(error);
	}

	// Despawning a parent calls itself for each level, in World's EntityMapper: about 1,500 of them fill 1 MB of stack.
	[Fact]
	public void DeepModelDespawns()
	{
		const int Depth = 300;
		for (var i = 0; i < Depth; i++)
			_gltf.Nodes.Add(i == Depth - 1 ? "{}" : $$"""{"children":[{{i + 1}}]}""");
		var before = World.EntityCount;
		var root = Spawn(Load());
		Assert.Equal(before + Depth + 1, World.EntityCount);
		Run(commands => commands.Entity(root).Despawn());
		Assert.Equal(before, World.EntityCount);
	}
}

/// <summary>Models drawn on the GPU.</summary>
public sealed class GltfPictureTests : Scene3d, IDisposable
{
	private readonly GltfBuilder _gltf = new();

	private (int, int, int) Counts => (_h.Images.Count, Meshes.Count, Standard.Count);

	/// <summary>The textured cube as a file.</summary>
	private Gltf LoadCube()
	{
		var cube = Mesh.Cuboid();
		Png.Write(Path.Combine(_gltf.Folder, "my picture.png"), Quarters, 2);
		_gltf.Images.Add("""{"uri":"my%20picture.png"}""");
		_gltf.Samplers.Add("""{"magFilter":9728,"wrapS":33071,"wrapT":33071}""");
		_gltf.Textures.Add("""{"source":0,"sampler":0}""");
		_gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0},"metallicFactor":0.25,"roughnessFactor":0.5}}""");
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats(cube.Positions)},\"NORMAL\":{_gltf.Floats(cube.Normals!)},\"TEXCOORD_0\":{_gltf.Floats(cube.Uvs!)}",
			$",\"indices\":{_gltf.Indices([.. cube.Indices!.Select(i => (ushort)i)])},\"material\":0");
		_gltf.Nodes.Add("""{"mesh":0}""");
		return Gltf.FromFile(_gltf.WriteGltf(), _h.Images, Meshes, Standard);
	}

	private static readonly byte[] Quarters = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 200, 200, 200, 255];
	private static readonly Transform Turned = new() { Rotation = Quaternion.CreateFromYawPitchRoll(.6f, .5f, 0), Scale = new(2) };

	private ulong SpawnModel(Gltf gltf)
	{
		var root = 0ul;
		_h.App.AddSystem((Commands commands) =>
		{
			if (root == 0)
				root = gltf.Spawn(commands).Insert(Turned).Id;
		}).InStage(Stage.Update).Build();
		Frame();
		return root;
	}

	private (int, int, int, int)[] Shot()
	{
		var pixels = new (int, int, int, int)[64 * 64];
		for (var i = 0; i < pixels.Length; i++)
			pixels[i] = Pixel(i % 64, i / 64);
		return pixels;
	}

	[GpuFact]
	public void LoadedCubeLooksRight()
	{
		World.Entity().Set(new DirectionalLight { Illuminance = 3000 }).Set(LookingFrom(1, 2, 3));
		var image = Image.FromPixels(2, 2, Quarters);
		(image.Filter, image.Mipmaps) = (ImageFilter.Nearest, true);
		var byHand = Cube(new() { BaseColorTexture = _h.Images.Add(image), Metallic = .25f, PerceptualRoughness = .5f }, Turned);
		Frame();
		var wanted = Shot();
		Assert.True(wanted.Count(p => p != Black) > 500 && wanted.Distinct().Count() > 6);
		World.Delete(byHand);
		Frame();
		Assert.All(Shot(), p => Assert.Equal(Black, p));

		var gltf = LoadCube();
		Assert.Empty(gltf.Warnings);
		SpawnModel(gltf);
		Assert.Equal(wanted, Shot());
	}

	[GpuFact]
	public void UnloadRemovesEverything()
	{
		var before = Counts;
		var gltf = LoadCube();
		SpawnModel(gltf);
		Assert.NotEqual(Black, Pixel());
		gltf.Unload(_h.Images, Meshes, Standard);
		Frame();
		Assert.Equal(Black, Pixel());
		Assert.Equal(before, Counts);
		Frame();
	}

	/// <summary>A light and a camera look along the -Z of their node.</summary>
	[GpuFact]
	public void LightAndCameraOfAFileLookAlongTheirNode()
	{
		World.Get<Camera>(_camera).IsActive = false;
		_h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		_gltf.Cameras.Add("""{"type":"perspective","perspective":{"yfov":0.8,"znear":0.1}}""");
		_gltf.Root.Add("\"extensions\":{\"KHR_lights_punctual\":{\"lights\":[{\"type\":\"directional\",\"intensity\":3000}]}}");
		// Both on the +X side and turned a quarter to the left, so that they look along -X.
		_gltf.Nodes.Add("""{"translation":[5,0,0],"rotation":[0,0.70710678,0,0.70710678],"camera":0,"extensions":{"KHR_lights_punctual":{"light":0}}}""");
		var gltf = Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Standard);
		Cube(Color.White);
		var root = SpawnModel(gltf);
		World.Get<Transform>(root) = new();
		foreach (var node in World.Get<Children>(root))
		{
			ref var camera = ref World.Get<Camera>(node);
			(camera.IsActive, camera.Target, camera.ClearColor) = (true, new() { Image = _h.Target }, ClearColorConfig.Custom(Color.Black));
		}
		Frame();
		Assert.True(Pixel().R > 100, $"{Pixel()}");
		Assert.Equal(Black, Pixel(2, 2));
	}

	public new void Dispose()
	{
		base.Dispose();
		_gltf.Dispose();
	}
}
