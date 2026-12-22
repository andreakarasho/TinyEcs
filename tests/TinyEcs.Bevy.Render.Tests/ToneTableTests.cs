using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The table of <see cref="Tonemapping.TonyMcMapface"/>, as far as it needs no GPU.</summary>
public sealed class ToneTableTests
{
	private static byte[] File()
	{
		using var file = ToneTable.Open();
		var bytes = new byte[file.Length];
		file.ReadExactly(bytes);
		return bytes;
	}

	[Theory]
	[InlineData(0, 0, 0, 0.0001f, 0.0001f, 0.0001f)]
	[InlineData(47, 47, 47, 0.998f, 0.998f, 0.998f)]
	[InlineData(24, 0, 0, 0.6992f, 0.0293f, 0.0156f)]
	[InlineData(0, 24, 0, 0.0508f, 0.543f, 0.0273f)]
	[InlineData(0, 0, 24, 0, 0.0391f, 0.6719f)]
	public void Decode(int red, int green, int blue, float r, float g, float b)
	{
		var table = ToneTable.Decode(new MemoryStream(File()));
		Assert.Equal(48 * 48 * 48, table.Length);
		var color = table[red + 48 * (green + 48 * blue)];
		Assert.Equal(r, color.X, 0.0002f);
		Assert.Equal(g, color.Y, 0.0002f);
		Assert.Equal(b, color.Z, 0.0002f);
	}

	[Fact]
	public void OtherFileIsRefused()
	{
		static void Refused(byte[] file) => Assert.Throws<InvalidDataException>(() => ToneTable.Decode(new MemoryStream(file)));
		static byte[] With(int offset, params byte[] value)
		{
			var file = File();
			value.CopyTo(file, offset);
			return file;
		}

		Refused([]);
		Refused(File()[..100]);
		Refused(File()[..^1]);
		Refused(With(0, 0)); // no DDS
		Refused(With(84, 0)); // an older one, without the header that names the format
		Refused(With(128, 2)); // R32G32B32A32_FLOAT
		foreach (var side in (int[])[12, 16, 24])
			Refused(With(side, 32));
	}

	[Fact]
	public void OnlyWhenWanted()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(Tonemapping.ReinhardLuminance).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } }).ID;
		foreach (var curve in new[] { Tonemapping.None, Tonemapping.Reinhard, Tonemapping.AcesFitted })
			world.Entity().Set(curve).Set(new Camera3d()).Set<Hdr>().Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = h.Target } });
		h.SpawnCamera(2, ClearColorConfig.None);
		// One without Hdr has no curve, whatever it says, and one that is not drawn needs none.
		world.Entity(h.SpawnCamera(3, ClearColorConfig.None)).Set(Tonemapping.TonyMcMapface);
		world.Entity().Set(new Camera3d()).Set(new Camera { IsActive = false, Target = new() { Image = h.Target } });

		void Has(int tables)
		{
			for (var i = 0; i < 2; i++)
				h.Frame();
			Assert.Empty(h.Errors);
			Assert.Empty(device.Mistakes);
			Assert.Equal(tables * 2, device.Live.Count(label => label == "tone table")); // the texture and its view
		}
		Has(0);
		world.Get<Tonemapping>(camera) = Tonemapping.TonyMcMapface;
		Has(1);
		var version = h.Render.App.GetResource<ToneTable>().Version;
		world.Get<Tonemapping>(camera) = Tonemapping.Reinhard;
		Has(1);
		world.Get<Tonemapping>(camera) = Tonemapping.TonyMcMapface;
		Has(1);
		Assert.Equal(version, h.Render.App.GetResource<ToneTable>().Version);
	}

	[Fact]
	public void A2dCameraWithHdrWantsIt()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		h.App.GetWorld().Entity(h.Camera).Set<Hdr>().Set(Tonemapping.TonyMcMapface);
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
		Assert.Contains("tone table", device.Live);
	}
}

/// <summary>What a camera with <see cref="Tonemapping.TonyMcMapface"/> shows.</summary>
public sealed class TonyMcMapfaceTests : LitScene
{
	private Handle<StandardMaterial> _wall;

	private void Start(bool isHdr, Tonemapping curve = Tonemapping.TonyMcMapface)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		_wall = Wall(new() { BaseColor = Color.Black });
		Frame(); // the table comes when something was drawn without it already
		World.Get<Tonemapping>(_camera) = curve;
	}

	private void Shine(Vector3 light) => Standard.GetMut(_wall).Emissive = light;

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void Curve(bool isHdr)
	{
		Start(isHdr);
		const float half = 24 / 23f, quarter = 12 / 35f; // the pixels 24 and 12
		foreach (var (light, r, g, b) in new[]
		{
			(new Vector3(half), 199, 199, 199), (new(half, 0, 0), 218, 48, 34), (new(0, half, 0), 64, 195, 46), (new(0, 0, half), 0, 56, 214),
			(new(half, quarter, 0), 210, 138, 49), (new(quarter, 0, half), 133, 60, 204),
		})
		{
			Shine(light);
			Frame();
			var shown = Pixel();
			Assert.True(Math.Abs(shown.R - r) <= 1 && Math.Abs(shown.G - g) <= 1 && Math.Abs(shown.B - b) <= 1 && shown.A == 255, $"{light}: expected {(r, g, b)}, got {shown}");
		}
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void BetweenThePixels(bool isHdr)
	{
		Start(isHdr);
		var random = new Random(1);
		float Light() => 0.001f * MathF.Pow(60_000 / 0.001f, random.NextSingle());
		for (var i = 0; i < 40; i++)
		{
			Vector3 light = i == 0 ? new(0.001f) : i == 1 ? new(60_000) : new(Light(), Light(), Light());
			Shine(light);
			Frame();
			var (tone, shown) = (LightMath.Tone(Tonemapping.TonyMcMapface, light), Pixel());
			Assert.True(Math.Abs(shown.R - Srgb(tone.X)) <= 1 && Math.Abs(shown.G - Srgb(tone.Y)) <= 1 && Math.Abs(shown.B - Srgb(tone.Z)) <= 1,
				$"{light}: expected {(Srgb(tone.X), Srgb(tone.Y), Srgb(tone.Z))}, got {shown}");
		}
	}

	// The table has a little light for black, which is nothing to add where nothing was drawn.
	[GpuTheory]
	[InlineData(0)]
	[InlineData(5)]
	[InlineData(26)]
	[InlineData(128)]
	public void EmptyHdrCameraLeavesWhatIsBelow(int grey)
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(grey / 255f, grey / 255f, grey / 255f));
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		World.Entity(upper).Set<Hdr>().Set(Tonemapping.TonyMcMapface);
		World.Get<Camera>(upper).ClearColor = ClearColorConfig.Custom(Color.Srgb(0, 0, 0, 0));
		Frame();
		Assert.Equal((grey, grey, grey, 255), Pixel());
	}

	// A material without Hdr gives the curve all of its light.
	[GpuFact]
	public void LightBrighterThanHdrCanKeep()
	{
		Start(isHdr: false);
		foreach (var light in new Vector3[] { new(1e15f), new(1e15f, 1, 0.1f), new(0, 1e12f, 0), new(0, 0, float.PositiveInfinity) })
		{
			Shine(light);
			Frame();
			var tone = LightMath.Tone(Tonemapping.TonyMcMapface, Vector3.Min(light, new(1e15f)));
			ShowsLinear(tone.X, tone.Y, tone.Z);
		}
	}

	[GpuTheory]
	[InlineData(false, 1)] // the texture
	[InlineData(true, 1)]
	[InlineData(false, 2)] // the view of it
	[InlineData(true, 2)]
	public void RefusedTable(bool isHdr, int refused)
	{
		Start(isHdr, Tonemapping.ReinhardLuminance);
		Shine(new(3, 1, 0.25f));
		Frame();
		var expected = Pixel();
		var asked = 0;
		RenderHarness.Device.Refuses = label => label == "tone table" && ++asked == refused;
		try
		{
			World.Get<Tonemapping>(_camera) = Tonemapping.TonyMcMapface;
			for (var i = 0; i < 3; i++)
			{
				_h.Frame();
				Assert.Equal(expected, Pixel());
			}
			Assert.Equal("tone table", Assert.Single(_h.Errors).Source);
			Assert.Equal(refused, asked);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}
}
