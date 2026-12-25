using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A wall that is not lit, with a texture that says where in it a pixel looks: red to the right, green down.</summary>
public sealed class ParallaxTests : LitScene
{
	private const float Scale = 0.1f;

	// The wall is 6 wide, and so is the texture.
	private static Vector2 UvOf(Vector3 onWall) => new(onWall.X / 6 + 0.5f, 0.5f - onWall.Y / 6);

	private Handle<Image> Coordinates() => _h.Images.Add(new Image
	{
		Width = 64, Height = 64, Format = ImageFormat.Rgba8Unorm, AddressMode = ImageAddressMode.ClampToEdge,
		Data = [.. Enumerable.Range(0, 64 * 64).SelectMany(i => (byte[])[(byte)(i % 64 * 4), (byte)(i / 64 * 4), 0, 255])],
	});

	private static Vector3 At(Vector2 uv) => new((uv.X * 64 - 0.5f) * 4 / 255, (uv.Y * 64 - 0.5f) * 4 / 255, 0);

	private Handle<Image> Depths(params byte[] row) => _h.Images.Add(new Image
	{
		Width = row.Length, Height = 1, Format = ImageFormat.Rgba8Unorm, Filter = ImageFilter.Nearest, AddressMode = ImageAddressMode.ClampToEdge,
		Data = [.. row.SelectMany(depth => (byte[])[depth, 0, 0, 255])],
	});

	private ulong _wall;

	private Handle<StandardMaterial> Relief(Handle<Image> depths, ParallaxMappingMethod method, float layers = 16, bool hasTangents = true)
	{
		var mesh = Mesh.Rectangle(6, 6);
		if (hasTangents)
			mesh.GenerateTangents();
		var material = Standard.Add(new() { BaseColorTexture = Coordinates(), Unlit = true, DepthMap = depths, ParallaxMappingMethod = method, MaxParallaxLayerCount = layers, ParallaxDepthScale = Scale });
		_wall = Spawn(Meshes.Add(mesh), material);
		return material;
	}

	private static ParallaxMappingMethod MethodOf(bool isRelief) => isRelief ? ParallaxMappingMethod.Relief(8) : ParallaxMappingMethod.Occlusion;

	// The same everywhere, so it is a wall farther behind: the ray says where it is met.
	[GpuTheory]
	[InlineData(false, 0, 1, 1)]
	[InlineData(true, 0, 1, 1)]
	[InlineData(false, 90, 1, 1)]
	[InlineData(false, -37, 1, 1)]
	[InlineData(true, 180, 1, 1)]
	[InlineData(false, 0, -1, 1)]
	[InlineData(true, 90, 1, -1)]
	// Half as large, the texture is half as deep too.
	[InlineData(false, 0, 2, 2)]
	[InlineData(false, 30, -2, 2)]
	public void EvenDepthIsAWallFartherBehind(bool isRelief, float degrees, float u, float v)
	{
		// About the middle.
		var moved = Matrix3x2.CreateTranslation(-0.5f, -0.5f) * Matrix3x2.CreateScale(u, v) * Matrix3x2.CreateRotation(degrees * MathF.PI / 180) * Matrix3x2.CreateTranslation(0.5f, 0.5f);
		// From aside, so that the shift is a large one.
		World.Get<Transform>(_camera) = Transform.FromXYZ(3, 2, 4).LookingAt(Vector3.Zero, Vector3.UnitY);
		var eye = new Vector3(3, 2, 4);
		var turn = World.Get<Transform>(_camera).Rotation;
		Standard.GetMut(Relief(Depths(153), MethodOf(isRelief))).UvTransform = moved;
		Frame();
		var most = 0f;
		foreach (var (x, y) in new[] { (32, 32), (26, 30), (38, 36), (30, 26), (34, 40) })
		{
			var ray = Vector3.Transform(RayOf(x, y), turn);
			// 0.6 of the depth of the texture, that is 0.1 of its width of 6.
			var behind = UvOf(eye + ray * ((eye.Z + 0.6f * Scale * 6 / MathF.Abs(v)) / -ray.Z));
			most = MathF.Max(most, (UvOf(eye + ray * (eye.Z / -ray.Z)) - behind).Length());
			ShowsAbout(At(Vector2.Transform(behind, moved)), x, y);
		}
		Assert.True(most * MathF.Abs(v) > 0.04f, $"{most}");
	}

	// Against a ray that goes ahead in very small steps.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void PillarsHideWhatIsBehindThem(bool isRelief)
	{
		World.Get<Transform>(_camera) = Transform.FromXYZ(4, 0, 4).LookingAt(Vector3.Zero, Vector3.UnitY);
		var (eye, turn) = (new Vector3(4, 0, 4), World.Get<Transform>(_camera).Rotation);
		byte[] row = [255, 255, 0, 255, 255, 0, 255, 255, 0, 255];
		Relief(Depths(row), MethodOf(isRelief), layers: 200);
		Frame();
		var (right, moved) = (0, 0);
		for (var i = 0; i < 64 * 64; i++)
		{
			var ray = Vector3.Transform(RayOf(i % 64, i / 64), turn);
			var flat = UvOf(eye + ray * (eye.Z / -ray.Z));
			if (flat.X is < 0.1f or > 0.9f || flat.Y is < 0.1f or > 0.9f)
			{
				right++;
				continue;
			}
			var uv = flat;
			for (var depth = 0f; depth < row[(int)Math.Clamp(uv.X * row.Length, 0, row.Length - 1)] / 255f; depth += 0.001f)
				uv = UvOf(eye + ray * ((eye.Z + depth * Scale * 6) / -ray.Z));
			var pixel = Pixel(i % 64, i / 64);
			// A pixel of the texture is 9 levels here.
			if (Math.Abs(pixel.R - Srgb(At(uv).X)) <= 9 && Math.Abs(pixel.G - Srgb(At(uv).Y)) <= 9)
				right++;
			if (Math.Abs(pixel.R - Srgb(At(flat).X)) > 9)
				moved++;
		}
		// Not at the very edges of the pillars.
		Assert.True(right > 64 * 64 * 0.95f && moved > 500, $"{right} right, {moved} moved");
	}

	[GpuFact]
	public void WithoutLayersOrTangentsItIsFlat()
	{
		World.Get<Transform>(_camera) = Transform.FromXYZ(3, 2, 4).LookingAt(Vector3.Zero, Vector3.UnitY);
		var material = Relief(default, default);
		Frame();
		var flat = _h.Render.ReadImage(_h.Target);
		var depths = Depths(255);
		foreach (var layers in new[] { 0, 0.9f, -3, float.NaN })
		{
			Standard.GetMut(material).DepthMap = depths;
			Standard.GetMut(material).MaxParallaxLayerCount = layers;
			Frame();
			Assert.Equal(flat, _h.Render.ReadImage(_h.Target));
		}
		// More than any GPU would want.
		Standard.GetMut(material).MaxParallaxLayerCount = float.PositiveInfinity;
		Standard.GetMut(material).ParallaxMappingMethod = ParallaxMappingMethod.Relief(uint.MaxValue);
		Frame();
		Assert.NotEqual(flat, _h.Render.ReadImage(_h.Target));

		World.Delete(_wall);
		Relief(depths, default, hasTangents: false);
		_h.Frame();
		Assert.Contains("tangents", Assert.Single(_h.Errors).Error.Message);
		Assert.Equal(flat, _h.Render.ReadImage(_h.Target));
	}

	// Holes and normals that the prepass had elsewhere would hide what is behind them, or let it through.
	[GpuFact]
	public void PrepassHasTheSameHoles()
	{
		World.Get<Transform>(_camera) = Transform.FromXYZ(4, 0, 4).LookingAt(Vector3.Zero, Vector3.UnitY);
		var material = Relief(Depths(255, 0, 255, 0, 255, 0, 255), default);
		var holes = _h.Images.Add(new Image { Width = 8, Height = 1, Filter = ImageFilter.Nearest, Data = [.. Enumerable.Range(0, 8).SelectMany(i => (byte[])[255, 255, 255, (byte)(i % 2 * 255)])] });
		Standard.GetMut(material).BaseColorTexture = holes;
		Standard.GetMut(material).AlphaMode = AlphaMode.Mask(0.5f);
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), new StandardMaterial { BaseColor = Color.Red, Unlit = true }, Transform.FromXYZ(0, 0, -2));
		Frame();
		var expected = _h.Render.ReadImage(_h.Target);
		Assert.InRange(expected.Where((_, i) => i % 4 == 1).Count(green => green > 200), 500, 3500);
		World.Entity(_camera).Set(new DepthOfField { ApertureFStops = 1000 });
		Frame();
		Assert.Contains(_h.Render.App.GetResource<Prepasses>()[0].Exists, [true]);
		Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
	}
}
