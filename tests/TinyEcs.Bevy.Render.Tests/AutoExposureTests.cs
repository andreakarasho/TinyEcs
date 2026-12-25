using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="AutoExposure"/> needs no GPU.</summary>
public sealed class AutoExposureParts
{
	[Fact]
	public void CurveIsStraightBetweenItsPoints()
	{
		var curve = AutoExposureCompensationCurve.FromPoints(new(-4, -2), new(0, 0), new(1, 3));
		Assert.Equal(new(-4, 1), curve.Range);
		Assert.Equal((-2, 3), (curve.Stops[0], curve.Stops[^1]));
		Assert.Equal(-1.5f, curve.Stops[51], 0.001f); // -3 is a fifth of the way
		Assert.Equal(0, curve.Stops[204], 0.001f);
		Assert.Equal(1.5f, curve.Stops[229] + (curve.Stops[230] - curve.Stops[229]) / 2, 0.001f);
	}

	[Fact]
	public void CurveThatMakesNoSense()
	{
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints());
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints(new Vector2(1, 1)));
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints(new(1, 1), new(1, 2)));
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints(new(0, 1), new(2, 2), new(1, 2)));
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints(new(0, 1), new(1, float.NaN)));
		Assert.Throws<ArgumentException>(() => AutoExposureCompensationCurve.FromPoints(new(float.NegativeInfinity, 1), new(1, 1)));
	}

	private static int Passes(BlankDevice device) => device.Passes.Count(pass => pass == "auto exposure");

	[Fact]
	public void MeterStaysAsLongAsTheComponent()
	{
		var device = new BlankDevice();
		var h = new RenderHarness(device: device);
		var camera = h.App.GetWorld().Entity(h.Camera).Set(new AutoExposure());
		h.Frame();
		h.Frame();
		Assert.Equal(1, Passes(device));
		Assert.Contains("AUTO_EXPOSURE", device.Defines);
		device.Calls.Clear();
		for (var i = 0; i < 10; i++)
			h.Frame();
		Assert.Equal(20, device.Calls.Count(call => call.StartsWith("Make"))); // the groups of the two passes
		foreach (var odd in new[] { default, new AutoExposure { Range = new(1, 1) }, new() { SpeedDarken = float.NaN }, new() { ExponentialTransitionDistance = 0 }, new() { Filter = new(0.5f, 1.1f) } })
		{
			h.Get<AutoExposure>(h.Camera) = odd;
			h.Frame();
			Assert.Equal(0, Passes(device));
			Assert.DoesNotContain("auto exposure meter", device.Live);
		}
		h.Get<AutoExposure>(h.Camera) = new();
		h.Frame();
		Assert.Equal(1, Passes(device));
		camera.Set(Tonemapping.None);
		h.Frame();
		Assert.Equal(0, Passes(device));
		camera.Unset<AutoExposure>();
		h.Frame();
		Assert.Empty(h.Errors);
		h.Dispose();
		Assert.Empty(device.Live);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void MeterStaysWhileTheCameraDrawsNothing()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var camera = h.App.GetWorld().Entity(h.Camera).Set(new AutoExposure());
		h.Frame();
		h.Frame();
		h.Get<Camera>(h.Camera).IsActive = false;
		for (var i = 0; i < 2; i++)
		{
			h.Frame();
			Assert.Equal(0, Passes(device));
			Assert.Contains("auto exposure meter", device.Live);
		}
		h.Get<Camera>(h.Camera).IsActive = true;
		h.Frame();
		Assert.Equal(1, Passes(device));
		// Not longer than it is of use.
		h.Get<Camera>(h.Camera).IsActive = false;
		camera.Unset<AutoExposure>();
		h.Frame();
		Assert.DoesNotContain("auto exposure meter", device.Live);
		camera.Set(new AutoExposure());
		h.Get<Camera>(h.Camera).IsActive = true;
		h.Frame();
		Assert.Contains("auto exposure meter", device.Live);
		h.Get<Camera>(h.Camera).IsActive = false;
		h.Frame();
		camera.Delete();
		h.Frame();
		Assert.DoesNotContain("auto exposure meter", device.Live);
		Assert.Empty(h.Errors);
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void WithoutComputeShadersItIsLeftOut(bool hasCompute, bool hasIndirect)
	{
		var device = new BlankDevice { HasCompute = hasCompute, HasIndirect = hasIndirect };
		using var h = new RenderHarness(device: device);
		h.App.GetWorld().Entity(h.Camera).Set(new AutoExposure());
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Contains(nameof(AutoExposure), Assert.Single(h.Errors).Error.Message);
		Assert.Equal(0, Passes(device));
		Assert.Contains("blit pass", device.Passes);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[InlineData("auto exposure")]
	[InlineData("auto exposure meter")]
	[InlineData("auto exposure result view")]
	[InlineData("auto exposure settings")]
	[InlineData("auto exposure mask view")]
	[InlineData("final pass with effects")]
	[InlineData("final effects")]
	public void WhatTheGpuRefusesIsReportedAndLeftOut(string label)
	{
		var device = new BlankDevice { Refuses = wanted => wanted == label };
		using var h = new RenderHarness(device: device);
		h.App.GetWorld().Entity(h.Camera).Set(new AutoExposure());
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(label, h.Errors.Select(e => e.Source).Distinct().Single());
		Assert.Contains("blit pass", device.Passes);
		Assert.Empty(device.Mistakes);
	}
}

/// <summary>What <see cref="AutoExposure"/> shows.</summary>
public sealed class AutoExposureTests : LitScene
{
	private void Glows(float light)
	{
		World.Get<Tonemapping>(_camera) = Tonemapping.Linear;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Black);
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), new StandardMaterial { BaseColor = Color.Black, Emissive = new(light) });
	}

	private void Frames(int count, float seconds)
	{
		if (!_h.App.HasResource<Time>())
			_h.App.AddResource(new Time());
		_h.App.GetResource<Time>().Frame = seconds;
		for (var i = 0; i < count; i++)
			Frame();
	}

	private float Shown(int x = 32, int y = 32) => LinearOf(Pixel(x, y)).X;

	// The light of a bin is that of its lower end at worst, and a bin is a quarter of a stop.
	private static void IsAbout(float stops, float shown, float light) => Assert.InRange(MathF.Log2(shown / light), stops - 0.3f, stops + 0.3f);

	[GpuTheory]
	[InlineData(0.02f, 1)] // dark, and slowly brighter
	[InlineData(30, 3)] // bright, and fast darker
	public void GoesOnAtItsSpeed(float light, float speed)
	{
		// The end is out of reach of a screen, so an exposure below it.
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-1) });
		Glows(light);
		var way = MathF.Log2(0.5f / light);
		Frames(1, 0);
		// Nothing goes on in a frame of no time.
		if (light < 1)
			Assert.Equal(light, Shown(), 0.003f);
		Frames(4, 0.25f);
		if (light < 1)
			IsAbout(MathF.CopySign(speed, way), Shown(), light);
		else
			Assert.Equal(1, Shown());
		Frames(60, 0.25f);
		IsAbout(way, Shown(), light);
		var settled = Pixel();
		Frames(3, 1000);
		Assert.Equal(settled, Pixel()); // it does not go past the end
	}

	private Handle<AutoExposureCompensationCurve> Flat(float stops)
		=> _h.App.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-8, stops), new(8, stops)));

	[GpuFact]
	public void CurveKeepsTheNightDark()
	{
		var curve = _h.App.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-6, -5), new(0, -1)));
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = curve });
		Glows(1 / 64f);
		Frames(80, 0.25f);
		IsAbout(1, Shown(), 1 / 64f); // 6 stops up, 5 of them taken back
	}

	[GpuFact]
	public void MaskAndFilterSayWhatCounts()
	{
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-2), Filter = new(0, 1), MeteringMask = Picture(2, 1, 0, 0, 0, 255, 255, 255, 255, 255) });
		Glows(0.125f);
		// The left half is 16 times as bright.
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), new StandardMaterial { BaseColor = Color.Black, Emissive = new(2) }, At(-10, 0, 1));
		Frames(80, 0.25f);
		Assert.Equal(1, Shown(8));
		IsAbout(1, Shown(56), 0.125f); // to a quarter
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-2), Filter = new(0.6f, 1) });
		Frames(80, 0.25f);
		IsAbout(-3, Shown(8), 2);
		// All of it: the mean of the two, in stops.
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-2), Filter = new(0, 1) });
		Frames(80, 0.25f);
		IsAbout(-1, Shown(56), 0.125f);
	}

	[GpuFact]
	public void AddsToTheGradingAndCountsBeforeIt()
	{
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-3) }).Set(new ColorGrading { Global = new() { Exposure = 1 } }).Set(new Bloom { Intensity = 0.001f });
		Glows(0.5f);
		Frames(80, 0.25f);
		IsAbout(-1, Shown(), 0.5f);
	}

	[GpuFact]
	public void GoesOnWhereItWasAfterAPause()
	{
		World.Entity(_camera).Set(new AutoExposure { CompensationCurve = Flat(-1) });
		Glows(1 / 16f);
		Frames(80, 0.25f);
		var settled = Pixel();
		World.Get<Camera>(_camera).IsActive = false;
		Frames(1, 1 / 60f);
		World.Get<Camera>(_camera).IsActive = true;
		Frames(1, 1 / 60f);
		Assert.Equal(settled, Pixel());
	}

	[GpuFact]
	public void WorksIn2d()
	{
		using var h = new RenderHarness();
		h.App.GetWorld().Entity(h.Camera).Set(new AutoExposure { CompensationCurve = h.App.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-8, -2), new(8, -2))) });
		h.Spawn(Sprite.FromColor(Color.White, new(64, 64)));
		h.App.AddResource(new Time { Frame = 1 });
		for (var i = 0; i < 30; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		IsAbout(-2, LinearOf(h.Pixel(32, 32)).X, 1);
	}
}
