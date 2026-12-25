using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// One picture of 128x128 with everything of 3D in it, sprites, tiles, a text, gizmos and a UI: a sky, its light, fog, bloom and FXAA, materials of each kind, a light of each kind that casts shadows, a camera into an image that a
/// mesh shows, two cameras beside each other and one for the sprites over them, two bars that a clip bends, and two faces that it moves, one of them on a skeleton.
/// </summary>
internal static class WholeScene
{
	public const int Size = 128;

	private static readonly AnimationTargetId Shines = AnimationTargetId.FromNames("shines");

	/// <param name="device">As for a <see cref="RenderHarness"/>.</param>
	/// <param name="hasEffects">Glass, bloom, and with it <see cref="Hdr"/>, for the camera with the sky and that of the sprites, FXAA and blurs for the first, all four effects of a prepass for the one from above, and a mask that moves by itself: what takes passes of its own.</param>
	/// <param name="workers">Threads beside the caller. They get all that can be done in parts, as if it were much.</param>
	/// <param name="hasJoints">Whether it has the bars and the faces, and with them the animations: also of a light and a sprite.</param>
	/// <param name="isLarge">Whether it has what is for very large scenes: some of its meshes appear or go by their distance, one of each kind, and with effects the camera from above does not draw what is hidden.</param>
	public static RenderHarness Create(RenderDevice? device = null, bool hasEffects = true, int workers = 4, bool hasJoints = true, bool isLarge = true)
	{
		var h = new RenderHarness(Size, Size, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device, executor: new ThreadedSystemExecutor(workers));
		var (app, world) = (h.App, h.App.GetWorld());
		app.FewThings = 1;
		var (images, shaders) = (h.Images, h.Shaders);
		app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = new() { Image = h.Target } });
		app.AddPlugin(new UiMaterialPlugin<DocExamples.CooldownMaterial> { FragmentShader = shaders.Add(new Shader { Source = DocExamples.CooldownMaterial.Shader }) });
		// The graph alone: a new number is a new string.
		app.AddPlugin(new FpsOverlayPlugin { Config = new() { Enabled = false, TextConfig = new() { Size = 4 } } });
		app.AddPlugin(new WireframePlugin());
		app.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });

		var screen = images.Add(Image.NewRenderTarget(32, 32));
		Handle<Image> Paint(Func<int, (int R, int G, int B)> of, ImageFormat format) => images.Add(new Image
		{
			Width = 8, Height = 8, Format = format, Mipmaps = true,
			Data = [.. Enumerable.Range(0, 64).SelectMany(i => (byte[])[(byte)of(i).R, (byte)of(i).G, (byte)of(i).B, (byte)(i % 3 == 0 ? 60 : 255)])],
		});
		var photo = Paint(i => (i * 4, 255 - i * 4, i % 8 * 32), ImageFormat.Rgba8UnormSrgb);
		var surface = Paint(i => (255 - i, 100 + i * 2, i % 2 * 255), ImageFormat.Rgba8Unorm);
		var bumps = Paint(i => (128 + i % 8 * 8, 128 - i / 8 * 8, 230), ImageFormat.Rgba8Unorm);

		ulong Add<T>(Mesh mesh, T material, Vector3 at, Vector3? scale = null) where T : struct, IMaterial<T>
			=> world.Entity().Set(new Transform { Translation = at, Rotation = Quaternion.CreateFromYawPitchRoll(at.X, 0, 0), Scale = scale ?? Vector3.One })
				.Set(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(mesh) })
				.Set(new MeshMaterial3d<T> { Material = app.GetResource<Assets<T>>().Add(material) }).ID;
		Add<StandardMaterial>(Mesh.Plane3d(12, 12), Color.Srgb(0.7f, 0.7f, 0.7f), Vector3.Zero);
		var crate = Mesh.Cuboid();
		crate.GenerateTangents();
		StandardMaterial all = new()
		{
			BaseColorTexture = photo, MetallicRoughnessTexture = surface, OcclusionTexture = surface, EmissiveTexture = photo, Emissive = new(0.1f), NormalMapTexture = bumps,
		};
		Add(crate, all, new(-1.2f, 0.6f, 0));
		Add(crate, all, new(-2.4f, 0.6f, -1), new(-1, 1, 1));
		Add(crate, all with
		{
			Clearcoat = 1, ClearcoatTexture = surface, ClearcoatRoughnessTexture = surface, ClearcoatNormalTexture = bumps, AnisotropyStrength = 0.6f, AnisotropyTexture = surface, DepthMap = surface,
			SpecularTexture = surface, SpecularTintTexture = photo,
		}, new(2.5f, 0.6f, -1.2f));
		Add(Mesh.Sphere(0.5f), new DocExamples.Stripes3d(), new(0.2f, 0.5f, 0.3f));
		var mask = Add(Mesh.Torus(0.3f, 0.6f), new StandardMaterial { BaseColorTexture = photo, AlphaMode = AlphaMode.Mask(0.5f), CullMode = CullMode.None, DoubleSided = true }, new(1.4f, 0.6f, 0.6f));
		world.Entity(mask).Set<Wireframe>();
		Add<StandardMaterial>(Mesh.UvSphere(0.6f), Color.Srgb(0.2f, 0.4f, 1, 0.5f), new(0.9f, 1, 1.4f));
		Add(Mesh.Capsule3d(0.3f), new StandardMaterial { BaseColor = Color.Srgb(0.4f, 0.1f, 0.1f, 0.5f), AlphaMode = AlphaMode.Add }, new(-0.6f, 1, 1.6f));
		Add(Mesh.Rectangle(2, 1.5f), new StandardMaterial { BaseColorTexture = screen, Unlit = true }, new(0, 2, -2));

		var plastered = Mesh.Cuboid();
		plastered.Uvs1 = plastered.Uvs;
		foreach (var (material, at, isBicubic) in new[] { (all, new Vector3(-0.6f, 0.4f, -1.8f), false), (all, new(-1.4f, 0.4f, -2.2f), true), (Color.Srgb(0.8f, 0.8f, 0.4f, 0.5f), new(0.9f, 0.4f, -1.6f), false) })
			world.Entity(Add(plastered, material with { NormalMapTexture = default, LightmapExposure = 500 }, at, new(0.5f)))
				.Set(new Lightmap { Image = photo, UvRect = new() { Min = isBicubic ? new(0.5f) : default, Max = Vector2.One }, BicubicSampling = isBicubic });

		var plays = 0ul;
		if (hasJoints)
		{
			app.AddPlugin(new AnimatedComponentPlugin<PointLight>()).AddPlugin(new AnimatedComponentPlugin<Sprite>());
			// The clock of the harness stands.
			app.GetResource<Time>().Frame = 1f / 64;
			var id = AnimationTargetId.FromNames("bends");
			var clip = new AnimationClip();
			clip.AddCurve(id, AnimationCurve.Rotation([0, 1, 2], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1), Quaternion.Identity]));
			var smiles = AnimationTargetId.FromNames("smiles");
			clip.AddCurve(smiles, AnimationCurve.Weights([0, 1, 2], [0, 0, 0, 1, 0.5f, 0, 0, 0, 0], 3));
			clip.AddCurve(Shines, AnimationCurve.Field(new AnimatedField<PointLight, float>((ref PointLight light) => ref light.Intensity), [0, 1, 2], [50_000, 100_000, 50_000]).Eased(EaseFunction.SineInOut));
			clip.AddCurve(Shines, AnimationCurve.Field(new AnimatedField<Sprite, Color>((ref Sprite sprite) => ref sprite.Color), [0, 1, 2], [Color.White, Color.Red, Color.White]));
			var graph = AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node);
			AnimationPlayer player = new();
			player.Play(node).Repeat();
			plays = world.Entity().Set(player).Set(new AnimationGraphHandle { Graph = app.GetResource<Assets<AnimationGraph>>().Add(graph) }).ID;
			SkinnedMesh Bends(Vector3 at)
			{
				var skin = SkinScene.Skin(world, new() { Translation = at, Scale = new(0.6f) });
				world.Entity(skin.Joints[1]).Set(id).Set(new AnimatedBy { Player = plays });
				return skin;
			}
			foreach (var (at, material) in new[] { (new Vector3(2.4f, 0, 0.8f), new StandardMaterial { BaseColorTexture = photo }), (new(-1.7f, 0, 1.6f), Color.Srgb(0.9f, 0.8f, 0.1f, 0.5f)) })
				world.Entity(Add(SkinScene.Bar(), material, Vector3.Zero)).Set(Bends(at));
			var face = world.Entity(Add(SkinScene.Face(SkinScene.Bar()), new StandardMaterial { BaseColorTexture = photo }, Vector3.Zero)).Set(Bends(new(-1.9f, 0, 0.7f)))
				.Set(new MorphWeights(0, 0, 0)).Set(new MeshMorphWeights()).Set(smiles).Set(new AnimatedBy { Player = plays });
			// This one shows the weights of the other.
			world.Entity(Add<StandardMaterial>(SkinScene.Face(SkinScene.Bar(), hasJoints: false), Color.Srgb(0.9f, 0.4f, 0.6f, 0.5f), new(1.9f, 0, 1.6f), new(0.5f))).Set(new MeshMorphWeights { Reference = face.ID });
		}

		if (isLarge)
		{
			// Around the distance of the first camera: some of it is there, and some of what takes its place.
			VisibilityRange Until(float end) => new() { EndMargin = new(end, end + 4) };
			var plaster = world.Entity(Add(plastered, new StandardMaterial(), new(-1, 0.3f, 2.2f), new(0.4f))).Set(new Lightmap { Image = photo, UvRect = new() { Max = Vector2.One } });
			foreach (var entity in new[] { world.Entity(mask), plaster, world.Entity(Add(crate, all, new(0.3f, 0.3f, -0.8f), new(0.5f))), world.Entity(Add<StandardMaterial>(crate, Color.Red with { A = 0.5f }, new(-0.2f, 0.3f, 2.4f), new(0.3f))) })
				entity.Set(Until(4));
			world.Entity(Add(Mesh.UvSphere(0.3f), all with { NormalMapTexture = default }, new(0.3f, 0.3f, -0.8f))).Set(new VisibilityRange { StartMargin = new(4, 8), EndMargin = new(50, 50), UseAabb = true });
			if (hasJoints)
				world.Entity(Add(SkinScene.Bar(), all with { NormalMapTexture = default }, Vector3.Zero)).Set(SkinScene.Skin(world, new() { Translation = new(1.2f, 0, -0.6f), Scale = new(0.4f) })).Set(Until(5));
			world.Entity().Set(Transform.FromXYZ(0, 2, 3)).Set<ShadowLodOrigin>();
		}

		// Behind the cameras: its shadow is in view.
		Add<StandardMaterial>(Mesh.Cuboid(), Color.Green, new(-2, 5, 5.5f));

		EntityView[] lights = [
			world.Entity().Set(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { Illuminance = 2000, ShadowMapsEnabled = true }),
			world.Entity().Set(Transform.FromXYZ(1.5f, 2.5f, 2)).Set(new PointLight { Intensity = 100_000, Color = Color.Srgb(1, 0.7f, 0.4f), ShadowMapsEnabled = true }).Set(Shines).Set(new AnimatedBy { Player = plays }),
			world.Entity().Set(Transform.FromXYZ(2.5f, 3, -1).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new SpotLight { Intensity = 300_000, Color = Color.Srgb(0.4f, 0.7f, 1), ShadowMapsEnabled = true })];
		// More than the 64 that there was room for once.
		for (var i = 0; i < 100; i++)
			world.Entity().Set(Transform.FromXYZ(i % 10 - 4.5f, 0.3f, i / 10 - 4.5f)).Set(new PointLight { Intensity = 1000, Range = 1.5f, Color = Color.Srgb(i % 3 / 2f, i % 4 / 3f, 1) });

		EntityView Camera<T>(T marker, int order, Transform at, ClearColorConfig clear, Viewport? viewport = null, Handle<Image>? target = null) where T : struct
			=> world.Entity().Set(at).Set(marker).Set(new Camera { Order = order, ClearColor = clear, Viewport = viewport, Target = new() { Image = target ?? h.Target } });
		Camera(new Camera3d(), -1, Transform.FromXYZ(3, 2, 3).LookingAt(Vector3.Zero, Vector3.UnitY), ClearColorConfig.Custom(Color.Blue), target: screen);
		var sky = images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Srgb(0.3f, 0.2f, 0.1f)));
		var main = Camera(new Camera3d(), 0, Transform.FromXYZ(0.5f, 2.5f, 5.5f).LookingAt(new(0, 0.7f, 0), Vector3.UnitY), ClearColorConfig.Default)
			.Set(new Skybox { Image = sky }).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky, Intensity = 300 })
			.Set(new DistanceFog { Color = Color.Srgb(0.6f, 0.7f, 0.8f), DirectionalLightColor = Color.White with { A = 0.5f }, Falloff = FogFalloff.FromVisibility(40) });
		var above = Camera(new Camera3d(), 1, Transform.FromXYZ(0, 7, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ), ClearColorConfig.Default, new() { X = 84, Y = 4, Width = 40, Height = 40 }).Set(ClusterConfig.XYZ(12, 12, 2));
		var sprites = Camera(new Camera2d(), 2, new(), ClearColorConfig.None);
		if (hasEffects)
		{
			app.AddResource(new Time { Frame = 1 / 60f });
			main.Set(new Bloom()).Set(new AutoExposure { CompensationCurve = app.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-8, -2), new(8, 1))) }).Set(new Fxaa()).Set(new MotionBlur()).Set(new DepthOfField { Mode = DepthOfFieldMode.Bokeh });
			above.Set(Msaa.Off).Set(new Smaa()).Set(new ContrastAdaptiveSharpening()).Set(new OrderIndependentTransparencySettings()).Set<Hdr>().Set(new ScreenSpaceReflections()).Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing()).Set(new MotionBlur()).Set(new DepthOfField { FocalDistance = 5, ApertureFStops = 1 / 8f });
			if (isLarge)
				above.Set<OcclusionCulling>();
			sprites.Set(new ChromaticAberration { ColorLut = photo }).Set(new LensDistortion()).Set(new Vignette()).Set(new Bloom()).Set(new ColorGrading { Global = new() { Exposure = 0.2f, Hue = 0.1f } }).Set(DebandDither.Enabled).Set(Tonemapping.AgX);
			main.Set(new VolumetricFog { StepCount = 8 }).Set(new AtmosphereSettings());
			world.Entity().Set(new Atmosphere());
			world.Entity().Set(new LightProbe()).Set(Transform.FromXYZ(2, 0, 0)).Set(new AtmosphereEnvironmentMapLight());
			above.Set(new VolumetricFog { StepCount = 8, Jitter = 1 });
			foreach (var light in lights)
				light.Set<VolumetricLight>();
			world.Entity().Set(new Transform { Translation = new(0, 1, 0), Scale = new(5, 2, 5) }).Set(new FogVolume { DensityFactor = 0.2f });
			world.Entity().Set(Transform.FromXYZ(1, 1, 2)).Set(new FogVolume { DensityTexture = images.Add(new() { Width = 2, Height = 2, ArrayLayers = 3, Data = [.. Enumerable.Range(0, 48).Select(i => (byte)(i * 5))] }) });
			main.Set(new ScreenSpaceTransmission { Steps = 2, Quality = ScreenSpaceTransmissionQuality.Low });
			StandardMaterial glass = new() { SpecularTransmission = 0.9f, DiffuseTransmission = 0.5f, Thickness = 0.3f, AttenuationDistance = 0.5f, AttenuationColor = Color.Green, PerceptualRoughness = 0.2f };
			Add(Mesh.UvSphere(0.4f), glass, new(0.2f, 0.9f, 2.2f));
			Add(crate, glass with { SpecularTransmissionTexture = surface, DiffuseTransmissionTexture = surface, ThicknessTexture = surface, NormalMapTexture = bumps }, new(-0.4f, 0.4f, 1.2f), new(0.6f));
			foreach (var (at, scale) in new[] { (new Vector3(-1, 1, 0), new Vector3(3, 2, 4)), (new(1, 1, 0), new(3)) })
				world.Entity().Set(new Transform { Translation = at, Scale = scale }).Set(new LightProbe { Falloff = new(0.2f) }).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
			world.Entity().Set(new Transform { Translation = new(0, 0.5f, 1), Scale = new(4) }).Set(new LightProbe { Falloff = new(0.5f) })
				.Set(new IrradianceVolume { Voxels = images.Add(new() { Width = 4, Height = 4, ArrayLayers = 6, Data = [.. Enumerable.Range(0, 384).Select(i => (byte)(i * 7))] }) });
			world.Entity().Set(new Transform { Translation = new(1, 0.05f, 2.5f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f), Scale = new(1.5f) }).Set<ForwardDecal>()
				.Set(new MeshMaterial3d<StandardMaterial> { Material = app.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColorTexture = photo, DepthFadeFactor = 1 }) });
			for (var i = 0; i < 3; i++)
				world.Entity().Set(new Transform { Translation = new(i - 1, 0.3f, 2), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Scale = new(0.8f) })
					.Set(new ClusteredDecal { BaseColorTexture = photo, NormalMapTexture = i > 0 ? bumps : default, MetallicRoughnessTexture = i > 1 ? surface : default, EmissiveTexture = i == 0 ? screen : default });
			world.Entity().Set(Transform.FromXYZ(-2, 2, 2).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new RectLight { Intensity = 50_000, Color = Color.Srgb(1, 0.4f, 0.8f) });
			// Where all else moves, the cameras move along, and nothing moves across the picture.
			var frame = 0;
			app.AddSystem((Query<Data<Transform>> all) =>
			{
				all.Get(mask).Deconstruct(out Ptr<Transform> transform);
				transform.Ref.Translation.Z += frame++ % 20 < 10 ? 0.05f : -0.05f;
			}).InStage(Stage.Update).Build();
		}

		world.Entity().Set(Transform.FromXY(-50, -50)).Set(new Sprite { Image = photo, CustomSize = new(20, 20) }).Set(Shines).Set(new AnimatedBy { Player = plays });
		world.Entity().Set(Transform.FromXYZ(-44, -46, 1)).Set(Sprite.FromColor(Color.Green with { A = 0.5f }, new(20, 20)));
		world.Entity().Set(Transform.FromXYZ(-44, -46, 2)).Set(new Text2d("2D\ntext") { Font = app.GetResource<Assets<Font>>().Add(FontTests.Roboto), FontSize = 12, Justify = Justify.Center })
			.AddChild(world.Entity().Set(new Text2dSpan("!") { FontSize = 20, Color = Color.Red }).ID);
		var tiles = Paint(i => (i * 4, 40, 200), ImageFormat.Rgba8UnormSrgb);
		world.Entity().Set(Transform.FromXY(-56, 50)).Set(new TilemapChunk { ChunkSize = new(3, 2), TileDisplaySize = new(5), Tileset = images.Add(images.GetMut(tiles).GridToArray(4, 4)), AlphaMode = AlphaMode2d.Blend })
			.Set(new TilemapChunkTileData { Tiles = [new(0), new(1) { Orientation = TileOrientation.Rotate90 }, new(2) { Color = Color.Red }, new(3), default, new(9)] });
		app.GetResource<GizmoConfigStore>().Group<AabbGizmoConfigGroup>().DrawAll = true;
		app.AddSystem((Gizmos gizmos) =>
		{
			gizmos.Axes(Transform.FromXYZ(-1.2f, 1.2f, 0), 1);
			gizmos.Line(new(0, 0, 20), new(0, 0.5f, -5), Color.Red); // from behind the camera
		}).InStage(Stage.PreUpdate).Build();
		world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(4), Top = Val.Px(4), Width = Val.Px(60), Height = Val.Px(16) })
			.Set(new BackgroundColor(new UiColor(20, 30, 40, 180))).Set(new Text("3D \u05D0(\u05D1) \u6F22\u5B57")).Set(new TextFont { Size = 14 }).Set(new TextColor(UiColor.White))
			.Set(TextShadow.Default).Set(new Outline { Color = UiColor.Red, Width = 1, Offset = 1 })
			.Set(new Underline()).Set(new Strikethrough()).Set(new StrikethroughColor(UiColor.Red)).Set(new TextBackgroundColor(UiColor.Black));
		world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(50), Top = Val.Px(4), Width = Val.Px(12), Height = Val.Px(12) })
			.Set(new MaterialNode<DocExamples.CooldownMaterial> { Material = app.GetResource<Assets<DocExamples.CooldownMaterial>>().Add(new() { Color = Color.Red, Left = 0.7f }) });
		var turned = world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(64), Top = Val.Px(4), Width = Val.Px(14), Height = Val.Px(10), Overflow = Overflow.Clip })
			.Set(new BackgroundColor(UiColor.Blue)).Set(new UiTransform { Rotation = 0.4f, Scale = new(1.2f) });
		world.Entity().Set(UiNode.Default with { Width = Val.Percent(50), Height = Val.Px(8) }).Set(new BackgroundColor(UiColor.Green)).Set(new Text("own")).Set(new TextFont { Size = 8 })
			.Set(new UiTargetCamera(above.ID));
		var ghost = world.Entity().Set(new GhostNode());
		turned.AddChild(ghost.ID);
		ghost.AddChild(world.Entity().Set(UiNode.Default with { Width = Val.Px(5), Height = Val.Px(6), Border = UiRect.All(1) }).Set(new BorderGradient([new() { ColorSpace = TinyEcs.Bevy.UI.Paint.InterpolationColorSpace.OklchaLong, Stops = [(0, UiColor.Red), (1, UiColor.Green)] }]))
			.Set(new BoxShadow { Color = UiColor.Black, OffsetX = 1, More = [new() { Color = UiColor.Red, OffsetX = 2 }] }).ID);
		ghost.AddChild(world.Entity().Set(UiNode.Default with { Width = Val.Px(2), Height = Val.Px(6) }).Set(new BackgroundColor(UiColor.Red)).Set(Visibility.Hidden).ID);
		turned.AddChild(world.Entity().Set(UiNode.Default with { Width = Val.Px(30), Height = Val.Px(6) }).Set(new Text("turned")).Set(new TextFont { Size = 8 }).ID);
		return h;
	}
}
