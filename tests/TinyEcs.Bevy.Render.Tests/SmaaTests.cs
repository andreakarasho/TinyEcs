using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="Smaa"/> and <see cref="ContrastAdaptiveSharpening"/> needs no GPU: their passes and textures.</summary>
public sealed class SmaaPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;

	public SmaaPassTests()
	{
		_h = new(device: _device);
		_h.Frame(); // the first frame clears a new target sooner
	}

	private EntityView Camera => _h.App.GetWorld().Entity(_h.Camera);

	private int Passes()
	{
		_h.Frame();
		return _device.Passes.Count(pass => pass == "blit pass");
	}

	private string[] Textures() => [.. _device.Live.Where(label => label is "camera finished" or "camera smoothed" or "smaa edges" or "smaa weights").Order()];

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void PassesAndTextures(bool isHdr)
	{
		if (isHdr)
			Camera.Set<Hdr>();
		var one = isHdr ? 1 : 0;
		string[] finished = isHdr ? ["camera finished"] : [];
		Assert.Equal((1, 0), (Passes(), Textures().Length));
		Camera.Set(new ContrastAdaptiveSharpening());
		Assert.Equal(1 + one, Passes());
		Assert.Equal(finished, Textures());
		Camera.Set(new Smaa());
		Assert.Equal(4 + one, Passes());
		Assert.Equal([.. finished, "camera smoothed", "smaa edges", "smaa weights"], Textures());
		// In the place of the other one.
		Camera.Set(new Fxaa());
		Assert.Equal(4 + one, Passes());
		Camera.Unset<Smaa>();
		Assert.Equal(2 + one, Passes());
		Assert.Equal([.. finished, "camera smoothed"], Textures());
		Camera.Unset<Fxaa>().Unset<ContrastAdaptiveSharpening>().Set(new Smaa { Preset = (SmaaPreset)77 });
		Assert.Equal(3 + one, Passes());
		Assert.Equal([.. finished, "smaa edges", "smaa weights"], Textures());
		Assert.Contains("ULTRA", _device.Defines);
		Camera.Unset<Smaa>();
		Assert.Equal((1, 0), (Passes(), Textures().Length));
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void SharpeningThatDoesNothingMakesNoPass()
	{
		Camera.Set<Hdr>();
		foreach (var none in new ContrastAdaptiveSharpening[] { default, new() { Enabled = false }, new() { SharpeningStrength = 0 }, new() { SharpeningStrength = float.NaN }, new() { SharpeningStrength = -1 } })
		{
			Camera.Set(none);
			Assert.Equal(1, Passes());
		}
		Assert.Equal(1, new ContrastAdaptiveSharpening { SharpeningStrength = 7 }.Strength);
	}

	[Theory]
	[InlineData("smaa", 3)] // it is only sharpened
	[InlineData("smaa edges", 3)]
	[InlineData("camera smoothed", 2)]
	[InlineData("sharpening", 4)]
	[InlineData("camera finished", 1)]
	public void WhatTheGpuRefusesIsLeftOut(string label, int passes)
	{
		_device.Refuses = wanted => wanted == label;
		Camera.Set<Hdr>().Set(new Smaa()).Set(new Fxaa()).Set(new ContrastAdaptiveSharpening());
		for (var i = 0; i < 3; i++)
			Assert.Equal(passes, Passes());
		Assert.Equal([label], _h.Errors.Select(error => error.Source).Distinct());
	}
}

/// <summary>What <see cref="Smaa"/> and <see cref="ContrastAdaptiveSharpening"/> show.</summary>
public sealed class SmaaTests : LitScene
{
	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	// From 0 to 1, linear.
	private static float[] LightOf(byte[] picture) => [.. Enumerable.Range(0, 64 * 64).Select(i => Color.Srgb(picture[i * 4] / 255f, 0, 0).ToLinear().X)];

	private static readonly StandardMaterial s_white = new() { BaseColor = Color.White, Unlit = true }, s_black = s_white with { BaseColor = Color.Black };

	/// <summary>What is below a line through the picture is white, seen without smoothing. The line has a height for each column.</summary>
	private Func<float, float> Below(float slope, float height)
	{
		Wall(s_black);
		var scale = 5 * MathF.Tan(MathF.PI / 8) / 32 * (4.99f / 5);
		var angle = MathF.Atan(slope);
		// In pixels from the middle of the picture, up being up.
		var middle = new Vector2(0, height) + 40 * new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
		Spawn(Meshes.Add(Mesh.Rectangle(200 * scale, 80 * scale)), Standard.Add(s_white), new() { Translation = new(middle * scale, 0.01f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle), Scale = Vector3.One });
		return x => height + slope * x;
	}

	/// <summary>How far, on average over the pixels at the line, a picture is from what each pixel should show: how much of it is below the line.</summary>
	private static float ErrorOf(float[] light, Func<float, float> line)
	{
		var (sum, count) = (0f, 0);
		for (var y = 8; y < 56; y++)
		for (var x = 8; x < 56; x++)
		{
			var covered = Enumerable.Range(0, 16).Average(i => Math.Clamp(line(x + (i + 0.5f) / 16 - 32) - (31 - y), 0, 1));
			if (covered is 0 or 1)
				continue;
			(sum, count) = (sum + MathF.Abs(light[y * 64 + x] - covered), count + 1);
		}
		return sum / count;
	}

	[GpuTheory]
	[InlineData(0.1f, false, 0.4f)]
	[InlineData(-0.1f, true, 0.4f)]
	[InlineData(0.25f, false, 0.45f)]
	[InlineData(-0.35f, false, 0.55f)]
	[InlineData(3.5f, false, 0.55f)]
	[InlineData(-8, true, 0.4f)]
	[InlineData(1, false, 0.75f)]
	[InlineData(-1, true, 0.75f)]
	[InlineData(0.9f, false, 0.6f)]
	[InlineData(-1.1f, false, 0.6f)]
	public void LinesAreCloserToWhatTheyShouldBe(float slope, bool isHdr, float share)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>().Set(Tonemapping.None);
		var line = Below(slope, 0.3f);
		var without = ErrorOf(LightOf(Picture()), line);
		World.Entity(_camera).Set(new Smaa());
		var with = ErrorOf(LightOf(Picture()), line);
		Assert.True(with < without * share, $"{without} {with}");
	}

	// Each pixel beside a stair of steps of one pixel: a quarter, as the one line may go through the one or the other. Without diagonals each step is an edge of its own.
	[GpuTheory]
	[InlineData(SmaaPreset.High, 0.25f, 1)]
	[InlineData(SmaaPreset.High, 0.25f, -1)]
	[InlineData(SmaaPreset.Medium, 0.125f, 1)]
	public void Diagonals(SmaaPreset preset, float share, int slope)
	{
		Below(slope, 0.3f);
		var without = LightOf(Picture());
		World.Entity(_camera).Set(new Smaa { Preset = preset });
		var with = LightOf(Picture());
		for (var x = 24; x < 40; x++)
		{
			var y = Enumerable.Range(1, 62).Single(y => without[y * 64 + x] == 0 && without[(y + 1) * 64 + x] == 1);
			Assert.True(MathF.Abs(with[y * 64 + x] - share) < 0.01f && MathF.Abs(with[(y + 1) * 64 + x] - (1 - share)) < 0.01f, $"{x}: {with[y * 64 + x]} {with[(y + 1) * 64 + x]}");
		}
	}

	[GpuTheory]
	[InlineData(SmaaPreset.Low)]
	[InlineData(SmaaPreset.Medium)]
	[InlineData(SmaaPreset.High)]
	[InlineData(SmaaPreset.Ultra)]
	public void OnlyPixelsAtEdgesChange(SmaaPreset preset)
	{
		Below(0.37f, 2);
		var without = Picture();
		World.Entity(_camera).Set(new Smaa { Preset = preset });
		var with = Picture();
		var changed = 0;
		for (var y = 1; y < 63; y++)
		for (var x = 1; x < 63; x++)
		{
			byte At(int dx, int dy) => without[((y + dy) * 64 + x + dx) * 4];
			var isFlat = At(0, 0) == At(1, 0) && At(0, 0) == At(-1, 0) && At(0, 0) == At(0, 1) && At(0, 0) == At(0, -1);
			var same = with[(y * 64 + x) * 4] == At(0, 0);
			Assert.True(same || !isFlat, $"({x}, {y})");
			changed += same ? 0 : 1;
		}
		Assert.InRange(changed, 50, 200);
		Assert.All(with.Where((_, i) => i % 4 == 3), alpha => Assert.Equal(255, alpha));
	}

	// A box could have been a round thing: its sides bend towards the corners by a half with the lower presets, and by a quarter of that with those that know corners.
	[GpuTheory]
	[InlineData(SmaaPreset.Medium, 0.4f, 0.5f)]
	[InlineData(SmaaPreset.High, 0.1f, 0.125f)]
	public void CornersOfABox(SmaaPreset preset, float least, float most)
	{
		Wall(s_black);
		var size = 32 * 5 * MathF.Tan(MathF.PI / 8) / 32 * (4.99f / 5);
		Spawn(Meshes.Add(Mesh.Rectangle(size, size)), Standard.Add(s_white), At(0, 0, 0.01f));
		var without = LightOf(Picture());
		World.Entity(_camera).Set(new Smaa { Preset = preset });
		var changes = LightOf(Picture()).Zip(without, (with, before) => MathF.Abs(with - before)).ToArray();
		Assert.InRange(changes.Max(), least, most);
		foreach (var (x, y) in new[] { (16, 16), (47, 16), (16, 47), (47, 47) })
			Assert.InRange(changes[y * 64 + x], least, most);
		// In the middle of a side there is nothing to do.
		foreach (var (x, y) in new[] { (31, 16), (16, 32), (47, 31), (32, 47), (31, 15), (48, 32) })
			Assert.InRange(changes[y * 64 + x], 0, 0.03f);
	}

	/// <summary>The formula, on linear greys.</summary>
	private static float Sharpened(Func<int, int, float> at, float strength, bool denoise)
	{
		var (middle, up, left, right, down) = (at(0, 0), at(0, -1), at(-1, 0), at(1, 0), at(0, 1));
		var (least, most) = (MathF.Min(MathF.Min(up, left), MathF.Min(right, down)), MathF.Max(MathF.Max(up, left), MathF.Max(right, down)));
		var share = Math.Clamp(MathF.Max(-least / MathF.Max(4 * most, 1e-5f), (10 - most) / (4 * least - 40)), -0.1875f, 0) * strength;
		if (denoise)
		{
			var range = MathF.Max(MathF.Max(most, middle) - MathF.Min(least, middle), 1e-5f);
			share *= 1 - 0.5f * Math.Clamp(MathF.Abs((up + left + right + down) / 4 - middle) / range, 0, 1);
		}
		return (share * (up + left + right + down) + middle) / (4 * share + 1);
	}

	[GpuTheory]
	[InlineData(0.6f, false, false)]
	[InlineData(1f, false, true)]
	[InlineData(1f, true, false)]
	public void SharpensByTheFormula(float strength, bool denoise, bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>().Set(Tonemapping.None);
		// Greys that differ from pixel to pixel, and none that is cut off.
		var greys = new byte[64 * 64 * 4];
		for (var i = 0; i < greys.Length; i++)
			greys[i] = i % 4 == 3 ? (byte)255 : (byte)(130 + 30 * MathF.Sin(i / 4 % 64 * 0.9f) + 20 * MathF.Cos(i / 256 * 1.3f));
		var side = 10 * MathF.Tan(MathF.PI / 8);
		Spawn(Meshes.Add(Mesh.Rectangle(side, side)), Standard.Add(s_white with { BaseColorTexture = _h.Images.Add(Image.FromPixels(64, 64, greys)) }));
		var without = LightOf(Picture());
		World.Entity(_camera).Set(new ContrastAdaptiveSharpening { SharpeningStrength = strength, Denoise = denoise });
		Frame();
		var changed = 0;
		for (var y = 0; y < 64; y += 3)
		for (var x = 0; x < 64; x++)
		{
			var expected = Sharpened((dx, dy) => without[Math.Clamp(y + dy, 0, 63) * 64 + Math.Clamp(x + dx, 0, 63)], strength, denoise);
			ShowsAbout(new(expected), x, y);
			changed += Math.Abs(Srgb(expected) - Srgb(without[y * 64 + x])) > 5 ? 1 : 0;
		}
		Assert.True(changed > 100, $"{changed}");
	}

	[GpuFact]
	public void AfterWhatSmooths()
	{
		Below(0.3f, 0);
		World.Entity(_camera).Set(new Smaa());
		var smooth = Picture();
		World.Entity(_camera).Set(new ContrastAdaptiveSharpening { SharpeningStrength = 1 });
		var sharp = Picture();
		static int Between(byte[] picture) => picture.Where((value, i) => i % 4 == 0 && value is > 5 and < 250).Count();
		Assert.NotEqual(smooth, sharp);
		Assert.True(Between(sharp) > 20, $"{Between(sharp)}");
	}

	[GpuFact]
	public void In2D()
	{
		var camera = World.Entity().Set(new Camera2d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = _h.Target }, Order = 5 }).Set(new Smaa()).Set(new ContrastAdaptiveSharpening());
		World.Entity().Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 18), Scale = Vector3.One }).Set(Sprite.FromColor(Color.White, new(31, 31)));
		var picture = Picture();
		Assert.True(picture.Where((value, i) => i % 4 == 0 && value is > 30 and < 225).Count() > 40);
		Assert.True(camera.Exists());
	}
}
