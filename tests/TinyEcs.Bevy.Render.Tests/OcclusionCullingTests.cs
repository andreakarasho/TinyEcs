using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A camera with <see cref="OcclusionCulling"/> shows what one without it does, and draws less.</summary>
public sealed class OcclusionCullingTests : IDisposable
{
	private const int Width = 101, Height = 67;

	// For more of them than there is time for in each run: TINYECS_OCCLUSION_SCENES=1000,7 has a thousand of each kind, others than with another second number.
	private static readonly int[] s_asked = [.. (Environment.GetEnvironmentVariable("TINYECS_OCCLUSION_SCENES") ?? "25,0").Split(',').Select(int.Parse)];
	private static int Scenes => s_asked[0];
	private static int Seed => s_asked[1] * 10;

	/// <summary>The same scene twice: with it, and without.</summary>
	private readonly List<RenderHarness> _both = [];

	public void Dispose() => _both.ForEach(h => h.Dispose());

	/// <summary>Whether the frame that comes does not reach the GPU.</summary>
	private sealed class Drops
	{
		public bool Next;
	}

	private static RenderHarness Create(RenderDevice? device = null)
	{
		RenderHarness h = new(Width, Height, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new WireframePlugin()), device: device);
		h.Render.App.AddResource(new Drops());
		h.Render.App.AddSystem((ResMut<Drops> drops, Res<RenderDevice> device) =>
		{
			if (drops.Value.Next)
				device.Value.AddMistake("test", "dropped");
			drops.Value.Next = false;
		}).InStage(RenderSteps.Queue).Build();
		return h;
	}

	private static EntityView Add(RenderHarness h, Handle<Mesh> mesh, StandardMaterial material, Transform at)
		=> h.App.GetWorld().Entity().Set(at).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(material) });

	private static Handle<Mesh> Add(RenderHarness h, Mesh mesh) => h.App.GetResource<Assets<Mesh>>().Add(mesh);

	private static EntityView AddCamera(RenderHarness h, Transform at, int order = 0, Viewport? viewport = null)
		=> h.App.GetWorld().Entity().Set(at).Set(new Camera3d()).Set(new Camera { Order = order, ClearColor = order > 0 ? ClearColorConfig.None : ClearColorConfig.Custom(Color.Black), Viewport = viewport, Target = new() { Image = h.Target } });

	private static Mesh3dDrawer<StandardMaterial> Drawer(RenderHarness h) => h.Render.App.GetResource<Mesh3dDrawer<StandardMaterial>>();

	[StructLayout(LayoutKind.Sequential)]
	private readonly record struct Draw(int Indices, int Instances, int FirstIndex, int BaseVertex, int FirstInstance);

	/// <summary>How many things with usual meshes the prepass of a camera drew late, and how many the camera drew.</summary>
	private static (int Late, int All) Shown(RenderHarness h, int view = 0)
	{
		var draws = MemoryMarshal.Cast<byte, Draw>(BufferProbe.Read(h.Render.Device, Drawer(h).UnhiddenOf(view)!.Draws, h.Render.App.GetResource<MeshList<StandardMaterial>>().Table.Groups.Count * 2 * CullBuffers.DrawSize)).ToArray();
		return (draws[..(draws.Length / 2)].Sum(draw => draw.Instances), draws[(draws.Length / 2)..].Sum(draw => draw.Instances));
	}

	private void Frame(bool drops = false)
	{
		foreach (var h in _both)
		{
			if (drops)
				h.Render.App.GetResource<Drops>().Next = true;
			h.Frame();
			h.Errors.RemoveAll(error => drops && error.Source == "test");
			Assert.Empty(h.Errors);
		}
	}

	private string? Difference()
	{
		var (with, without) = (_both[0].Render.ReadImage(_both[0].Target), _both[1].Render.ReadImage(_both[1].Target));
		if (with.AsSpan().SequenceEqual(without))
			return null;
		var pixels = Enumerable.Range(0, Width * Height).Where(i => !with.AsSpan(i * 4, 4).SequenceEqual(without.AsSpan(i * 4, 4))).ToArray();
		return $"{pixels.Length} pixels differ: {string.Join(" ", pixels.Take(6).Select(i => $"({i % Width},{i / Width}) {Convert.ToHexString(with.AsSpan(i * 4, 4))} not {Convert.ToHexString(without.AsSpan(i * 4, 4))}"))}";
	}

	/// <summary>What a scene has, chosen by numbers that are the same for both.</summary>
	private sealed class Scene
	{
		private readonly RenderHarness _h;
		private readonly Random _random;
		private readonly bool _hides;
		private readonly List<(ulong Entity, Vector3 Way, Vector3 Turn)> _things = [];
		private readonly Handle<Mesh>[] _meshes;
		private readonly List<Handle<StandardMaterial>> _materials = [];
		private readonly Handle<Mesh> _bar, _face, _plastered, _square;
		private readonly Handle<Image> _holes;
		private readonly ulong[] _cameras;
		private readonly bool _isOrthographic;
		private readonly List<ulong> _lights = [];

		private World World => _h.App.GetWorld();
		private Assets<StandardMaterial> Assets => _h.App.GetResource<Assets<StandardMaterial>>();

		public Scene(RenderHarness h, int seed, bool hides, Msaa msaa, bool hasEffects, bool hasAir, bool hasLayers)
		{
			(_h, _random, _hides) = (h, new(seed), hides);
			_meshes = [Add(h, Mesh.Cuboid()), Add(h, Mesh.UvSphere(0.6f)), Add(h, Mesh.Torus(0.3f, 0.6f)), Add(h, Mesh.Rectangle(1, 1))];
			(_bar, _face) = (Add(h, SkinScene.Bar()), Add(h, SkinScene.Face(SkinScene.Bar(), hasJoints: false)));
			var plastered = Mesh.Cuboid();
			plastered.Uvs1 = plastered.Uvs;
			(_plastered, _square) = (Add(h, plastered), Add(h, Mesh.Plane3d()));
			_holes = h.Images.Add(new Image { Width = 4, Height = 4, Format = ImageFormat.Rgba8UnormSrgb, Data = [.. Enumerable.Range(0, 64).Select(i => (byte)(i % 4 == 3 && i / 4 % 3 == 0 ? 0 : 255))] });
			_isOrthographic = _random.Next(3) == 0;
			var sun = World.Entity().Set(Transform.FromXYZ(2, 5, 3).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
			_lights.Add(sun.ID);
			_cameras = [.. Enumerable.Range(0, _random.Next(3) == 0 ? 2 : 1).Select(i => AddCamera(h, new(), i, i == 0 ? null : new() { X = 60, Y = 3, Width = 37, Height = 33 }).ID)];
			foreach (var camera in _cameras)
			{
				World.Entity(camera).Set(msaa);
				if (_isOrthographic)
					World.Entity(camera).Set(new Projection { Scale = 0.15f, Near = 0.1f, Far = 100 });
				if (hasEffects)
					World.Entity(camera).Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing()).Set(new MotionBlur());
				if (hides)
					World.Entity(camera).Set<OcclusionCulling>();
				if (hasAir)
					World.Entity(camera).Set(new VolumetricFog { StepCount = 8 }).Set(new AtmosphereSettings()).Set(new Exposure { Ev100 = 13 });
				if (hasLayers)
					World.Entity(camera).Set<Hdr>().Set(new AutoExposure());
				if (hasLayers && msaa == Msaa.Off)
					World.Entity(camera).Set(new ScreenSpaceReflections()).Set(new OrderIndependentTransparencySettings());
			}
			if (hasAir)
			{
				sun.Set<VolumetricLight>().Set(new DirectionalLight { ShadowMapsEnabled = true, Illuminance = 50_000 });
				_lights.Add(World.Entity().Set(new Atmosphere()).ID);
				_lights.Add(World.Entity().Set(new FogVolume { DensityFactor = 0.3f }).Set(new Transform { Translation = AnyWhere(3), Rotation = Quaternion.Identity, Scale = new(8) }).ID);
				for (var i = 0; i < 2; i++)
					_lights.Add(World.Entity().Set(new RectLight { Intensity = 1e9f, Width = 3 }).Set(new Transform { Translation = AnyWhere(6) }.LookingAt(AnyWhere(2), Vector3.UnitY)).ID);
				for (var i = 0; i < 20; i++)
					Spawn(_meshes[_random.Next(_meshes.Length)], new() { BaseColor = AnyColor(), SpecularTransmission = 0.9f, Thickness = 0.3f, PerceptualRoughness = _random.NextSingle() });
			}
			// Large ones that hide the others.
			for (var i = 0; i < 6; i++)
				Spawn(_meshes[_random.Next(2)], new() { BaseColor = AnyColor() }, isLarge: true);
			for (var i = 0; i < 150; i++)
				SpawnAny();
			for (var i = 0; hasLayers && i < 12; i++)
			{
				// What mirrors, panes, pictures on what is behind them, and what fades below pictures.
				Spawn(_meshes[_random.Next(2)], new() { BaseColor = AnyColor(), Metallic = 1, PerceptualRoughness = 0.1f + 0.3f * _random.NextSingle() }, isLarge: i < 3);
				Spawn(_meshes[_random.Next(_meshes.Length)], new() { BaseColor = AnyColor() with { A = _random.NextSingle() }, AlphaMode = AlphaMode.Blend, CullMode = CullMode.None });
				var decal = Spawn(_square, new() { BaseColor = AnyColor(), BaseColorTexture = _holes, DepthFadeFactor = 2 * _random.NextSingle() }, isLarge: true).Set<ForwardDecal>();
				if (i % 3 == 0)
					decal.Set(new VisibilityRange { StartMargin = new(3, 6), EndMargin = new(10, 14) });
				Spawn(_meshes[_random.Next(2)], new() { BaseColor = AnyColor() }).Set(new VisibilityRange { StartMargin = new(2, 7), EndMargin = new(8, 16) });
				if (i % 4 == 0)
					_lights.Add(World.Entity().Set(new ClusteredDecal { BaseColorTexture = _holes }).Set(new Transform { Translation = AnyWhere(4), Rotation = Quaternion.CreateFromYawPitchRoll(Any(3), Any(3), 0), Scale = new(6) }).ID);
			}
			MoveCameras(jumps: true);
		}

		private float Any(float most) => (_random.NextSingle() * 2 - 1) * most;

		private Vector3 AnyWhere(float most) => new(Any(most), Any(most), Any(most));

		private Color AnyColor() => Color.Srgb(_random.NextSingle(), _random.NextSingle(), _random.NextSingle());

		private EntityView Spawn(Handle<Mesh> mesh, StandardMaterial material, bool isLarge = false)
		{
			var size = isLarge ? new Vector3(3 + Any(2), 3 + Any(2), 1.5f + Any(1)) : new Vector3(0.1f) + new Vector3(_random.NextSingle(), _random.NextSingle(), _random.NextSingle()) * 0.8f;
			if (_random.Next(6) == 0)
				size.X = -size.X;
			var thing = Add(_h, mesh, material, new() { Translation = AnyWhere(6), Rotation = Quaternion.CreateFromYawPitchRoll(Any(3), Any(3), Any(3)), Scale = size });
			_materials.Add(thing.Get<MeshMaterial3d<StandardMaterial>>().Material);
			// Most stand still.
			var moves = _random.Next(3) == 0;
			_things.Add((thing.ID, moves ? AnyWhere(0.3f) : default, moves ? AnyWhere(0.3f) : default));
			return thing;
		}

		private void SpawnAny()
		{
			StandardMaterial material = new() { BaseColor = AnyColor(), Unlit = _random.Next(2) == 0 };
			var mesh = _meshes[_random.Next(_meshes.Length)];
			switch (_random.Next(14))
			{
				case 0:
					Spawn(mesh, material with { BaseColorTexture = _holes, AlphaMode = AlphaMode.Mask(0.5f), CullMode = CullMode.None });
					break;
				case 1:
					Spawn(mesh, material with { BaseColor = material.BaseColor with { A = 0.5f }, AlphaMode = AlphaMode.Blend });
					break;
				case 2:
					Spawn(mesh, material with { SpecularTransmission = 0.8f, Thickness = 0.2f });
					break;
				case 3:
					Spawn(mesh, material with { DepthBias = Any(3000) });
					break;
				case 4:
					Spawn(mesh, material).Set<Wireframe>();
					break;
				case 5:
					Spawn(_plastered, material).Set(new Lightmap { Image = _holes, UvRect = new() { Max = Vector2.One } });
					break;
				case 6:
					Spawn(_bar, material).Set(SkinScene.Skin(World, new() { Translation = AnyWhere(6), Scale = new(0.5f) }));
					break;
				case 7:
					Spawn(_face, material).Set(new MorphWeights(_random.NextSingle(), 0, _random.NextSingle())).Set(new MeshMorphWeights());
					break;
				case 8:
					Spawn(mesh, material).Set(new VisibilityRange { StartMargin = new(3, 6), EndMargin = new(10, 14) });
					break;
				default:
					Spawn(mesh, material);
					break;
			}
		}

		private void MoveCameras(bool jumps)
		{
			foreach (var camera in _cameras)
			{
				ref var at = ref World.Get<Transform>(camera);
				if (jumps)
					at = new Transform { Translation = AnyWhere(9) }.LookingAt(AnyWhere(3), Vector3.UnitY);
				else
				{
					at.Translation += AnyWhere(0.4f);
					at.Rotation = Quaternion.Normalize(at.Rotation * Quaternion.CreateFromYawPitchRoll(Any(0.1f), Any(0.1f), Any(0.1f)));
				}
			}
		}

		public void Move(int frame)
		{
			// Every third stands still but for the first.
			if (frame % 3 != 2)
				MoveCameras(_random.Next(8) == 0);
			for (var i = 0; i < _things.Count; i++)
			{
				var (entity, way, turn) = _things[i];
				if (way == default)
					continue;
				ref var at = ref World.Get<Transform>(entity);
				at.Translation += way;
				at.Rotation = Quaternion.Normalize(at.Rotation * Quaternion.CreateFromYawPitchRoll(turn.X, turn.Y, turn.Z));
			}
			if (_random.Next(4) == 0)
			{
				var last = _things[_random.Next(6, _things.Count)];
				_things.Remove(last);
				World.Entity(last.Entity).Delete();
				SpawnAny();
			}
			// It may lie nearer than its box from now on.
			if (_random.Next(4) == 0)
				Assets.GetMut(World.Get<MeshMaterial3d<StandardMaterial>>(_things[_random.Next(_things.Count)].Entity).Material).DepthBias = Any(3000);
			if (_random.Next(4) == 0)
				World.Entity(_things[_random.Next(6)].Entity).Set(_random.Next(2) == 0 ? Visibility.Hidden : Visibility.Inherited);
			// Neither may what a camera has kept from before it was off, or before it had another size, hide anything.
			foreach (var camera in _cameras)
			{
				ref var of = ref World.Get<Camera>(camera);
				of.IsActive = _random.Next(12) != 0;
				if (of.Order > 0 && _random.Next(6) == 0)
					of.Viewport = new() { X = 60, Y = 3, Width = _random.Next(1, 41), Height = _random.Next(1, 60) };
				var changes = _random.Next(12) == 0;
				if (_hides && (changes || !World.Has<OcclusionCulling>(camera)))
				{
					if (changes)
						World.Entity(camera).Unset<OcclusionCulling>();
					else
						World.Entity(camera).Set<OcclusionCulling>();
				}
			}
		}

		public void Clear()
		{
			foreach (var (entity, _, _) in _things)
				World.Entity(entity).Delete();
			foreach (var camera in _cameras)
				World.Entity(camera).Delete();
			foreach (var light in _lights)
				World.Entity(light).Delete();
			foreach (var material in _materials)
				Assets.Remove(material);
			foreach (var mesh in (Handle<Mesh>[])[.. _meshes, _bar, _face, _plastered, _square])
				_h.App.GetResource<Assets<Mesh>>().Remove(mesh);
			_h.Images.Remove(_holes);
		}
	}

	[GpuTheory]
	[InlineData(1, Msaa.Off, false, false, false)]
	[InlineData(2, Msaa.Sample4, false, false, false)]
	[InlineData(3, Msaa.Off, true, false, false)]
	[InlineData(4, Msaa.Off, true, true, false)]
	[InlineData(5, Msaa.Sample4, false, true, false)]
	[InlineData(6, Msaa.Off, true, true, true)]
	[InlineData(7, Msaa.Off, false, false, true)]
	[InlineData(8, Msaa.Sample4, false, false, true)]
	public void ThePictureIsTheSame(int seed, Msaa msaa, bool hasEffects, bool hasAir, bool hasLayers)
	{
		_both.AddRange([Create(), Create()]);
		_both.ForEach(h => h.App.AddResource(new Time { Frame = 1 / 60f }));
		var (seen, late, all) = (0, 0, 0);
		// With 4 samples DX12 draws a few pixels of glass anew in each frame, at random and also without occlusion culling. What is hidden wrongly differs each time.
		var tries = msaa == Msaa.Off ? 1 : 5;
		for (var i = 0; i < Scenes; i++)
		{
			string? difference = null;
			for (var k = 0; k < tries && (k == 0 || difference is not null); k++)
				difference = Play(i);
			Assert.True(difference is null, difference);
		}

		string? Play(int i)
		{
			Scene[] scenes = [.. _both.Select((h, at) => new Scene(h, (seed + Seed) * 1000 + i, at == 0, msaa, hasEffects, hasAir, hasLayers))];
			string? difference = null;
			for (var frame = 0; frame < 12 && difference is null; frame++)
			{
				if (frame > 0)
				{
					foreach (var scene in scenes)
						scene.Move(frame);
				}
				Frame(drops: frame == 6 && i % 3 == 0);
				if (Difference() is { } found)
					difference = $"scene {i}, frame {frame}: {found}";
				if (frame % 4 != 3 || Drawer(_both[0]).UnhiddenOf(0) is null)
					continue;
				var (some, shown) = Shown(_both[0]);
				(late, all, seen) = (late + some, all + shown, seen + 1);
			}
			foreach (var scene in scenes)
				scene.Clear();
			return difference;
		}
		// Else nothing was tested.
		Assert.InRange(late, 1, all);
		Assert.InRange(all, 1, seen * 100);
	}

	private static readonly Transform s_eye = Transform.FromXYZ(0, 0, 10);

	/// <summary>A wall before the camera, and 100 boxes behind it.</summary>
	private static (EntityView Camera, EntityView Wall) AddHidden(RenderHarness h, bool hides = true)
	{
		var cube = Add(h, Mesh.Cuboid());
		var wall = Add(h, cube, Color.Red, new() { Scale = new(7, 6, 1) });
		for (var i = 0; i < 100; i++)
			Add(h, cube, Color.Green, new() { Translation = new(i % 10 * 0.5f - 2.25f, i / 10 * 0.5f - 2.25f, -5), Scale = new(0.3f) });
		var camera = AddCamera(h, s_eye);
		if (hides)
			camera.Set<OcclusionCulling>();
		return (camera, wall);
	}

	[GpuFact]
	public void WhatIsHiddenIsNotDrawn()
	{
		var h = Create();
		_both.Add(h);
		var (camera, wall) = AddHidden(h);
		// Nothing is known of a frame before: all is drawn into the prepass, and then not into the picture.
		Frame();
		Assert.Equal((0, 1), Shown(h));
		Frame();
		Assert.Equal((0, 1), Shown(h));
		// What the last frame hid comes late, in the same frame, and then no more.
		wall.Get<Transform>().Translation.Y = 100;
		Frame();
		Assert.Equal((100, 100), Shown(h));
		Frame();
		Assert.Equal((0, 100), Shown(h));
		// The wall comes back: in this frame the boxes are in the prepass once more.
		wall.Get<Transform>().Translation.Y = 0;
		Frame();
		Assert.Equal((0, 1), Shown(h));
		camera.Get<Transform>().Translation.X = 60;
		Frame();
		Assert.Equal((0, 0), Shown(h));
	}

	[GpuFact]
	public void SmallTablesTooAreForTheGpuThen()
	{
		var h = Create();
		_both.Add(h);
		var (camera, _) = AddHidden(h);
		Frame();
		Assert.True(Drawer(h).IsOnGpu);
		camera.Unset<OcclusionCulling>();
		Frame();
		Assert.False(Drawer(h).IsOnGpu);
	}

	[Theory]
	[InlineData(false, true)]
	[InlineData(true, false)]
	public void WithoutWhatItNeedsAllIsDrawn(bool hasPrepass, bool hasIndirect)
	{
		var device = new BlankDevice { HasPrepass = hasPrepass, HasIndirect = hasIndirect };
		var h = Create(device);
		_both.Add(h);
		AddHidden(h);
		for (var i = 0; i < 3; i++)
			h.Frame();
		var error = Assert.Single(h.Errors);
		Assert.Equal(("cameras", "This GPU cannot find in compute shaders what is drawn, which OcclusionCulling needs: it is left out, and what is hidden is drawn too."), (error.Source, error.Error.Message));
		Assert.Empty(device.Mistakes);
		Assert.Equal(["camera pass", "clear pass", "blit pass"], device.PassesBut(false));
	}

	[Fact]
	public void NothingOfItWhereTheCpuCulls()
	{
		var device = new BlankDevice();
		var h = Create(device);
		_both.Add(h);
		h.CullsOnGpu(false);
		AddHidden(h);
		Frame();
		Frame();
		Assert.Equal(["camera pass", "clear pass", "blit pass"], device.PassesBut(false));
	}

	[Fact]
	public void IsReleasedWithTheCamera()
	{
		var device = new BlankDevice();
		var h = Create(device);
		_both.Add(h);
		var (camera, _) = AddHidden(h, hides: false);
		h.CullsOnGpu(true);
		List<string[]> left = [];
		for (var i = 0; i < 3; i++)
		{
			camera.Set<OcclusionCulling>();
			Frame();
			Frame();
			Assert.Equal(["mesh culling", "prepass", "occlusion culling", "prepass", "camera pass", "clear pass", "blit pass"], device.Passes);
			Assert.Single(device.Live, "depth pyramid levels");
			if (i < 2)
				camera.Unset<OcclusionCulling>();
			else
				camera.Delete();
			Frame();
			Frame();
			left.Add([.. device.Live.Order()]);
			Assert.DoesNotContain("depth pyramid levels", device.Live);
			Assert.DoesNotContain("occlusion culling views", device.Live);
		}
		// The first time adds pipelines and uniforms that stay.
		Assert.Equal(left[0], left[1]);
		Assert.Empty(device.Mistakes);
		h.Render.Dispose();
		Assert.Empty(device.Live);
	}

	// The prepass, and with it what is kept of the camera, is there for the other effect all along.
	[Fact]
	public void IsReleasedWhereAnotherEffectStays()
	{
		var device = new BlankDevice();
		var h = Create(device);
		_both.Add(h);
		var (camera, _) = AddHidden(h, hides: false);
		camera.Set(Msaa.Off).Set(new MotionBlur());
		h.CullsOnGpu(true);
		for (var i = 0; i < 3; i++)
		{
			camera.Set<OcclusionCulling>();
			Frame();
			Assert.Single(device.Live, "depth pyramid levels");
			camera.Unset<OcclusionCulling>();
			Frame();
			Assert.DoesNotContain("depth pyramid levels", device.Live);
			Assert.Contains("prepass", device.Passes);
		}
		Assert.Empty(device.Mistakes);
		h.Render.Dispose();
		Assert.Empty(device.Live);
	}

	[Theory]
	[InlineData("depth pyramid")]
	[InlineData("depth pyramid levels")]
	[InlineData("occlusion culling views")]
	[InlineData("occlusion culling group")]
	public void Refused(string label)
	{
		var device = new BlankDevice { Refuses = made => made == label };
		var h = Create(device);
		_both.Add(h);
		var (camera, _) = AddHidden(h);
		h.Frame();
		device.Refuses = null;
		for (var i = 0; i < 3; i++)
			h.Frame();
		// Once for what was refused, and what that means.
		Assert.Contains(h.Errors, error => error.Source == label);
		Assert.Single(h.Errors, error => error.Error.Message == "The GPU refused what OcclusionCulling needs: until a camera gets it anew, what is hidden is drawn for it too.");
		Assert.Equal(2, h.Errors.Count);
		Assert.Empty(device.Mistakes);
		Assert.Equal(["camera pass", "clear pass", "blit pass"], device.PassesBut(false));
		Assert.DoesNotContain("depth pyramid levels", device.Live);
		// Another has it all the same, and that one too when it is given anew.
		AddCamera(h, s_eye, order: 1).Set<OcclusionCulling>();
		Frame2();
		Assert.Single(device.Live, "depth pyramid levels");
		camera.Unset<OcclusionCulling>();
		Frame2();
		Assert.Single(device.Live, "depth pyramid levels");
		camera.Set<OcclusionCulling>();
		Frame2();
		Assert.Equal(2, device.Live.Count(live => live == "depth pyramid levels"));
		Assert.Equal(2, h.Errors.Count);
		Assert.Empty(device.Mistakes);
		h.Render.Dispose();
		Assert.Empty(device.Live);

		void Frame2()
		{
			h.Frame();
			h.Frame();
		}
	}
}
