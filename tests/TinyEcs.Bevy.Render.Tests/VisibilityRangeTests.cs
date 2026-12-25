using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes that are there between two distances from the camera.</summary>
public sealed class VisibilityRangeTests : Scene3d
{
	/// <summary>Each has a list, a shader or a phase of its own.</summary>
	public enum Kind { Usual, Mask, Bent, Face, Lightmapped, Blend, Glass, Wires }

	private static VisibilityRange Fading(float start, float whole, float goes, float end) => new() { StartMargin = new(start, whole), EndMargin = new(goes, end) };

	[Fact]
	public void SaysWhereItIs()
	{
		var range = VisibilityRange.Abrupt(2, 5);
		Assert.Equal(new() { StartMargin = new(2, 2), EndMargin = new(5, 5) }, range);
		Assert.True(range.IsAbrupt);
		Assert.Equal([false, true, true, false], new[] { 1.99f, 2, 4.99f, 5 }.Select(range.IsVisibleAtAll));
		range = Fading(2, 3, 5, 6);
		Assert.False(range.IsAbrupt);
		Assert.False(Fading(2, 2, 5, 6).IsAbrupt);
		Assert.Equal([true, false, false, true], new[] { 1.99f, 2, 5.99f, 6 }.Select(range.IsCulled));
		// As that of Bevy.
		Assert.True(default(VisibilityRange).IsCulled(0));
		Assert.False(range.UseAabb);
	}

	/// <summary>A wall at the origin that fills the picture from 60 metres away.</summary>
	private EntityView Wall(Color color, VisibilityRange? range, Kind kind = Kind.Usual)
	{
		var mesh = Mesh.Rectangle(60, 60);
		var material = Unlit(color);
		material.AlphaMode = kind switch { Kind.Mask => AlphaMode.Mask(0.5f), Kind.Blend => AlphaMode.Blend, _ => default };
		if (kind == Kind.Glass)
			material.SpecularTransmission = 1;
		if (kind == Kind.Lightmapped)
			mesh.Uvs1 = mesh.Uvs;
		if (kind == Kind.Bent)
			(mesh.Joints, mesh.JointWeights) = (new VertexJoints[4], [.. Enumerable.Repeat(Vector4.UnitX, 4)]);
		if (kind == Kind.Face)
			mesh.MorphTargets = [new() { Positions = new Vector3[4] }];
		var wall = World.Entity(Spawn(Meshes.Add(mesh), material));
		if (range is { } of)
			wall.Set(of);
		if (kind == Kind.Lightmapped)
			wall.Set(new Lightmap { Image = Picture(1, 1, 255, 255, 255, 255) });
		if (kind == Kind.Bent)
			wall.Set(SkinScene.Skin(World, new()));
		if (kind == Kind.Face)
			wall.Set(new MorphWeights(0.5f)).Set(new MeshMorphWeights());
		if (kind == Kind.Wires)
			wall.Set<Wireframe>();
		return wall;
	}

	private void Look(float distance) => World.Get<Transform>(_camera) = LookingFrom(0, 0, distance);

	private int Count((int, int, int, int) color) => Enumerable.Range(0, 64 * 64).Count(i => Pixel(i % 64, i / 64) == color);

	public static TheoryData<Kind, bool, bool> Kinds()
	{
		TheoryData<Kind, bool, bool> data = [];
		foreach (var kind in Enum.GetValues<Kind>().Where(kind => kind != Kind.Wires))
		{
			foreach (var isOnGpu in new[] { false, true })
				data.Add(kind, isOnGpu, isOnGpu != kind is Kind.Usual or Kind.Bent or Kind.Lightmapped);
		}
		return data;
	}

	[GpuTheory]
	[MemberData(nameof(Kinds))]
	public void EachPixelIsOfOneOfTwo(Kind kind, bool isOnGpu, bool hasPrepass)
	{
		_h.CullsOnGpu(isOnGpu);
		if (hasPrepass)
			World.Entity(_camera).Set(Msaa.Off).Set(new ScreenSpaceAmbientOcclusion());
		Wall(Color.Red, Fading(4, 4, 10, 26), kind);
		Wall(Color.Green, Fading(10, 26, 40, 50), kind);
		const int All = 64 * 64;
		foreach (var (distance, red, green) in new[]
		{
			(3.9f, 0, 0), (4.1f, All, 0), (9.9f, All, 0), (11, All / 16 * 15, All / 16), (18, All / 2, All / 2), (25, All / 16, All / 16 * 15), (26.1f, 0, All), (39.9f, 0, All), (45, 0, All / 2), (50.1f, 0, 0),
		})
		{
			Look(distance);
			Frame();
			Assert.Equal((distance, red, green), (distance, Count(Red), Count(Green)));
		}
	}

	// A lamp of its own kind gives everything other shaders.
	[GpuTheory]
	[InlineData(Kind.Usual)]
	[InlineData(Kind.Mask)]
	[InlineData(Kind.Bent)]
	[InlineData(Kind.Lightmapped)]
	[InlineData(Kind.Blend)]
	[InlineData(Kind.Glass)]
	public void EachPixelIsOfOneOfTwoInTheLightOfARectangle(Kind kind)
	{
		World.Entity().Set(new RectLight()).Set(Transform.FromXYZ(0, 0, 5));
		EachPixelIsOfOneOfTwo(kind, isOnGpu: true, hasPrepass: false);
	}

	// So do pictures that are stamped on things, and transparency in order.
	[GpuTheory]
	[InlineData(Kind.Usual)]
	[InlineData(Kind.Mask)]
	[InlineData(Kind.Bent)]
	[InlineData(Kind.Lightmapped)]
	[InlineData(Kind.Blend)]
	[InlineData(Kind.Glass)]
	public void EachPixelIsOfOneOfTwoWithDecalsAndLists(Kind kind)
	{
		var clear = _h.Images.Add(new Image { Width = 1, Height = 1, Format = ImageFormat.Rgba8UnormSrgb, Data = new byte[4] });
		World.Entity().Set(new ClusteredDecal { BaseColorTexture = clear }).Set(new Transform { Rotation = Quaternion.Identity, Scale = new(100) });
		World.Entity(_camera).Set(Msaa.Off).Set(new OrderIndependentTransparencySettings());
		EachPixelIsOfOneOfTwo(kind, isOnGpu: true, hasPrepass: false);
	}

	[GpuTheory]
	[BothWays]
	public void APictureOnTheGroundFadesToo(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var materials = _h.App.GetResource<Assets<StandardMaterial>>();
		Wall(Color.Red, new() { EndMargin = new(1000, 1000) }, Kind.Usual);
		World.Entity().Set<ForwardDecal>().Set(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(new() { BaseColor = Color.Green, Unlit = true, DepthFadeFactor = 1000 }) })
			.Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2), Scale = new(200) }).Set(Fading(0, 0, 10, 26));
		foreach (var (distance, green) in new[] { (9.9f, 64 * 64), (18, 64 * 64 / 2), (26.1f, 0) })
		{
			Look(distance);
			Frame();
			Assert.Equal((distance, green, 64 * 64 - green), (distance, Count(Green), Count(Red)));
		}
	}

	// What its prepass has and its picture has not would be a hole in all that is behind it.
	[GpuTheory]
	[InlineData(Kind.Usual)]
	[InlineData(Kind.Mask)]
	[InlineData(Kind.Bent)]
	[InlineData(Kind.Face)]
	[InlineData(Kind.Lightmapped)]
	public void ThePrepassLeavesOutTheSame(Kind kind)
	{
		using var probe = new PrepassProbe(_h);
		World.Entity(_camera).Set(new DepthOfField { ApertureFStops = 1e6f });
		Wall(Color.Red, Fading(0, 20, 30, 30), kind);
		Look(5);
		Frame();
		var drawn = Enumerable.Range(0, 64 * 64).Where(i => probe.IsDrawn(i % 64, i / 64)).ToArray();
		Assert.Equal(64 * 64 / 4, drawn.Length);
		Assert.Equal(drawn, Enumerable.Range(0, 64 * 64).Where(i => Pixel(i % 64, i / 64) == Red));
	}

	[GpuTheory]
	[BothWays]
	public void WiresGoWithTheirMesh(bool isOnGpu)
	{
		_h.App.AddPlugin(new WireframePlugin());
		_h.CullsOnGpu(isOnGpu);
		World.Entity(_camera).Set(Msaa.Off);
		// Turned, as the diagonal of its triangles would lie along the pattern.
		Wall(Color.Red, Fading(0, 0, 10, 26), Kind.Wires).Get<Transform>().Rotation = Quaternion.CreateFromYawPitchRoll(0, 0, 0.3f);
		Look(9);
		Frame();
		var wires = Count(White);
		Assert.InRange(wires, 40, 200);
		Look(18);
		Frame();
		Assert.InRange(Count(White), wires / 4, wires * 3 / 4);
		Look(27);
		Frame();
		Assert.Equal(64 * 64, Count(Black));
	}

	[GpuTheory]
	[BothWays]
	public void OfThoseThatFollowEachOtherOneIsSeen(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var random = new Random(3);
		Handle<Mesh> small = Meshes.Add(Mesh.Cuboid()), other = Meshes.Add(Mesh.UvSphere(0.6f));
		(int, int, int, int)[] colors = [Red, Green, Blue];
		var materials = new[] { Color.Red, Color.Green, Color.Blue }.Select(color => Standard.Add(Unlit(color))).ToArray();
		float[] ends = [0, 7.3f, 11.1f, 100];
		for (var i = 0; i < 3; i++)
		{
			World.Entity(Spawn(i == 1 ? other : small, materials[i], Transform.FromXYZ(0.1f, 0.2f, 0.3f))).Set(VisibilityRange.Abrupt(ends[i], ends[i + 1]));
			// The same meshes and materials with others, and with none.
			World.Entity(Spawn(small, materials[i], Transform.FromXYZ(0.1f, 0.2f, 0.3f))).Set(VisibilityRange.Abrupt(200, 300));
		}
		Spawn(small, materials[0], Transform.FromXYZ(500, 0, 0));
		var seen = new int[3];
		for (var i = 0; i < 60; i++)
		{
			var way = Vector3.Normalize(new(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
			// Some of them as near as numbers are to where they change.
			var distance = i % 3 == 0 ? ends[1 + i / 3 % 2] : 2 + random.NextSingle() * 12;
			var at = new Vector3(0.1f, 0.2f, 0.3f);
			World.Get<Transform>(_camera) = new Transform { Translation = at + way * distance }.LookingAt(at, Vector3.UnitY);
			Frame();
			var number = Array.IndexOf(colors, Pixel());
			Assert.True(number >= 0, $"at {distance} there is {Pixel()}");
			var expected = distance < ends[1] ? 0 : distance < ends[2] ? 1 : 2;
			Assert.True(number == expected || i % 3 == 0 && number == expected - 1, $"at {distance} there is {number}");
			seen[number]++;
		}
		Assert.DoesNotContain(0, seen);
	}

	[GpuTheory]
	[BothWays]
	public void ItGoesByTheOriginOrTheMiddleOfItsBox(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var mesh = Mesh.Cuboid();
		for (var i = 0; i < mesh.Positions.Length; i++)
			mesh.Positions[i].X += 30;
		var cube = World.Entity(Spawn(Meshes.Add(mesh), Unlit(Color.Red), Transform.FromXYZ(-30, 0, 0))).Set(VisibilityRange.Abrupt(0, 10));
		Frame();
		Assert.Equal(Black, Pixel());
		cube.Set(VisibilityRange.Abrupt(0, 10) with { UseAabb = true });
		Frame();
		Assert.Equal(Red, Pixel());
		cube.Set(VisibilityRange.Abrupt(29, 32));
		Frame();
		Assert.Equal(Red, Pixel());
		// Its box or not, the range holds.
		cube.Set(new NoFrustumCulling()).Set(VisibilityRange.Abrupt(0, 10));
		Frame();
		Assert.Equal(Black, Pixel());
		cube.Unset<VisibilityRange>();
		Frame();
		Assert.Equal(Red, Pixel());
	}

	[GpuTheory]
	[BothWays]
	public void EachCameraForItself(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var far = SpawnCamera(LookingFrom(0, 0, 20), 1, new() { X = 32, Width = 32, Height = 64 });
		Cube(Unlit(Color.Red));
		var near = Wall(Color.Blue, VisibilityRange.Abrupt(0, 10));
		Frame();
		Assert.Equal((Blue, Red), (Pixel(4), Pixel(48)));
		Assert.True(near.Get<ViewVisibility>().Value);
		World.Get<Transform>(_camera).Translation.Z = 10;
		Frame();
		Assert.Equal((Black, Red), (Pixel(4), Pixel(48)));
		Assert.False(near.Get<ViewVisibility>().Value);
		World.Get<Transform>(far).Translation.Z = 9;
		Frame();
		Assert.True(near.Get<ViewVisibility>().Value);
		// Not for its children, and not for what is of 2D.
		var child = World.Entity(Cube(Unlit(Color.Green), Transform.FromXYZ(0, 0, 1)));
		World.Entity(Wall(Color.Blue, default(VisibilityRange)).ID).AddChild(child.ID);
		Frame();
		Assert.True(child.Get<ViewVisibility>().Value);
	}

	[Theory]
	[InlineData("directional", null, 5.4f, true)]
	[InlineData("directional", null, 5.3f, false)]
	[InlineData("directional", 1f, 5.3f, false)]
	[InlineData("spot", null, 5.4f, true)]
	[InlineData("spot", null, 5.3f, false)]
	[InlineData("spot", 1f, 1.1f, true)]
	[InlineData("spot", 6f, 5.4f, false)]
	[InlineData("point", null, 5.4f, true)]
	[InlineData("point", 6f, 5.4f, false)]
	public void Shadows(string light, float? origin, float end, bool casts)
	{
		if (!WgpuDevice.IsAvailable)
			return;
		foreach (var isOnGpu in new[] { false, true })
		{
			_h.CullsOnGpu(isOnGpu);
			World.Get<Transform>(_camera) = Transform.FromXYZ(0, 1, 5).LookingAt(Vector3.Zero, Vector3.UnitY);
			Spawn(Meshes.Add(Mesh.Plane3d(20, 20)), new StandardMaterial());
			var lamp = World.Entity().Set(Transform.FromXYZ(0, 6, 0).LookingAt(Vector3.Zero, Vector3.UnitZ));
			_ = light switch
			{
				"directional" => lamp.Set(new DirectionalLight { Illuminance = 5000, ShadowMapsEnabled = true }),
				"spot" => lamp.Set(new SpotLight { Intensity = 1_000_000, ShadowMapsEnabled = true }),
				_ => lamp.Set(new PointLight { Intensity = 1_000_000, ShadowMapsEnabled = true }),
			};
			// Above the picture: the square root of 29 away.
			var cube = World.Entity(Cube(new(), Transform.FromXYZ(0, 3, 0)));
			if (origin is { } away)
				World.Entity().Set(Transform.FromXYZ(0, 3, away)).Set<ShadowLodOrigin>();
			Frame();
			var dark = Pixel().G;
			cube.Set(VisibilityRange.Abrupt(0, 0.1f));
			Frame();
			var bright = Pixel().G;
			Assert.True(bright > dark + 50, $"{bright} is not brighter than {dark}");
			// Its shadow is whole while it goes.
			cube.Set(Fading(0, 0, 0.1f, end));
			Frame();
			Assert.Equal(casts ? dark : bright, Pixel().G);
			foreach (var (entity, _) in World.Query<Data<Transform>>())
			{
				if (entity.Ref != _camera)
					World.Entity(entity.Ref).Delete();
			}
		}
	}

	[Fact]
	public void BatchesOfRanges()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var (app, world) = (h.App, h.App.GetWorld());
		world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var material = app.GetResource<Assets<StandardMaterial>>().Add(new());
		var meshes = Enumerable.Range(1, 3).Select(i => app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(i, 1, 1))).ToArray();
		var things = Enumerable.Range(0, 60).Select(i => world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = meshes[i % 3] }).Set(new MeshMaterial3d<StandardMaterial> { Material = material })).ToArray();
		var list = h.Render.App.GetResource<MeshList<StandardMaterial>>();
		void Expect(int groups, int batches, int ranges, int draws, int remakes)
		{
			device.Draws.ToString();
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.Empty(device.Mistakes);
			// And one that shows the picture.
			Assert.Equal((groups, batches, ranges, draws + 1, remakes), (list.Table.Groups.Count, list.Batches.Count, list.Table.Ranges.Count, device.Draws, list.Remakes));
		}
		Expect(3, 1, 0, 3, 1);
		// Two ranges beside none: what does not fade is one batch. One of them is not where the camera is.
		for (var i = 0; i < 40; i++)
			things[i].Set(VisibilityRange.Abrupt(0, i < 20 ? 20 : 4));
		Expect(9, 1, 9, 6, 2);
		Expect(9, 1, 9, 6, 2);
		// What fades has its range in a buffer.
		for (var i = 0; i < 40; i++)
			things[i].Get<VisibilityRange>().EndMargin = new(1, i < 20 ? 20 : 4);
		Expect(9, 3, 9, 6, 3);
		foreach (var thing in things)
			thing.Unset<VisibilityRange>();
		Expect(3, 1, 0, 3, 4);
	}

	// Numbers that are none are nowhere to be seen, and nothing else suffers.
	[GpuTheory]
	[BothWays]
	public void BadNumbers(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Cube(Unlit(Color.Green), Transform.FromXYZ(0, 0, -3));
		var cube = World.Entity(Cube(Unlit(Color.Red)));
		foreach (var (range, isSeen) in new[]
		{
			(VisibilityRange.Abrupt(float.NaN, 9), false), (VisibilityRange.Abrupt(0, float.NaN), false), (VisibilityRange.Abrupt(-5, float.PositiveInfinity), true), (VisibilityRange.Abrupt(9, 1), false),
			(VisibilityRange.Abrupt(float.NegativeInfinity, 9), true), (Fading(float.NaN, 1, 9, 10), false), (default, false), (Fading(0, 1, 9, float.PositiveInfinity), true),
		})
		{
			cube.Set(range);
			Frame();
			Assert.Equal((range, isSeen ? Red : Green), (range, Pixel()));
			Assert.Equal(isSeen, cube.Get<ViewVisibility>().Value);
		}
	}
}
