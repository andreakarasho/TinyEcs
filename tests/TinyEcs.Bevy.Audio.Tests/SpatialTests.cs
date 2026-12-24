using System.Numerics;

namespace TinyEcs.Bevy.Audio.Tests;

public class SpatialTests
{
	private static readonly PlaybackSettings Spatially = PlaybackSettings.Loop with { Spatial = true };

	private static ulong PlayAt(AudioScene scene, Vector3 at, SpatialScale? scale = null)
	{
		var entity = scene.Play(1, Spatially with { SpatialScale = scale });
		scene.World.Set(entity, new Transform { Translation = at });
		return entity;
	}

	private static void AssertEars(float left, float right, EarGains? actual)
	{
		Assert.NotNull(actual);
		Assert.Equal(left, actual.Value.Left, 1e-6f);
		Assert.Equal(right, actual.Value.Right, 1e-6f);
	}

	[Theory]
	[InlineData(3, 0.02f, 1)]
	[InlineData(-3, 1, 0.02f)]
	[InlineData(50, 0.00018491f, 0.00043403f)] // rodio 0.22 has these two the other way round
	public void GainsOfTheEars(float x, float left, float right)
		=> AssertEars(left, right, Spatial.Gains(new(x, 0, 0), new(-2, 0, 0), new(2, 0, 0)));

	[Fact]
	public void WhatIsInFrontIsTheSameForBoth()
	{
		var gains = Spatial.Gains(new(0, 0, 10), new(-2, 0, 0), new(2, 0, 0));
		Assert.Equal(gains.Left, gains.Right);
		Assert.Equal(0.75f / 104, gains.Left, 1e-6f);
	}

	[Fact]
	public void NoPlaceGivesAnInvalidGain()
	{
		Assert.Equal(new(0.75f, 0.75f), Spatial.Gains(Vector3.Zero, Vector3.Zero, Vector3.Zero));
		Assert.Equal(new(1, 0.03125f), Spatial.Gains(new(-2, 0, 0), new(-2, 0, 0), new(2, 0, 0)));
		Assert.Equal(new(0, 0), Spatial.Gains(new(float.NaN, 0, 0), new(-2, 0, 0), new(2, 0, 0)));
		Assert.Equal(new(0, 0), Spatial.Gains(new(float.PositiveInfinity, 0, 0), new(-2, 0, 0), new(2, 0, 0)));
	}

	[Fact]
	public void EarsCountFromTheStart()
	{
		using var scene = new AudioScene();
		var entity = PlayAt(scene, new(3, 0, 0));
		var plain = scene.Play(1);
		scene.Frames(1);

		AssertEars(0.02f, 1, Assert.Single(scene.Fake.Live, voice => voice.Settings.Ears is not null).Settings.Ears);
		Assert.Single(scene.Fake.Live, voice => voice.Settings.Ears is null);
		Assert.True(scene.World.Has<SpatialAudioSink>(entity) && !scene.World.Has<AudioSink>(entity));
		Assert.True(scene.World.Has<AudioSink>(plain) && !scene.World.Has<SpatialAudioSink>(plain));
		Assert.Empty(scene.Reports);
	}

	[Fact]
	public void TheListenerTurns()
	{
		using var scene = new AudioScene();
		PlayAt(scene, new(13, 0, 0));
		var listener = scene.World.Entity().Set(new SpatialListener()).Set(new Transform { Translation = new(10, 0, 0) });
		scene.Frames(1);
		AssertEars(0.02f, 1, scene.Fake.Live[0].Ears);

		listener.Get<Transform>().Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
		scene.Frames(1);
		AssertEars(1, 0.02f, scene.Fake.Live[0].Ears);
	}

	[Fact]
	public void AListenerNeedsNoTransformOfItsOwn()
	{
		using var scene = new AudioScene();
		var listener = scene.World.Entity().Set(new SpatialListener(6)).ID;
		scene.Frames(1);

		Assert.True(scene.World.Has<Transform>(listener));
		Assert.Equal((new Vector3(-3, 0, 0), new Vector3(3, 0, 0)), (scene.World.Get<SpatialListener>(listener).LeftEarOffset, scene.World.Get<SpatialListener>(listener).RightEarOffset));
		Assert.Equal((new Vector3(-2, 0, 0), new Vector3(2, 0, 0)), (new SpatialListener().LeftEarOffset, new SpatialListener().RightEarOffset));
	}

	[Fact]
	public void FollowsItsParentInTheSameFrame()
	{
		using var scene = new AudioScene();
		var parent = scene.World.Entity().Set(new Transform());
		parent.AddChild(scene.World.Entity(PlayAt(scene, new(3, 0, 0))));
		scene.Frames(1);
		AssertEars(0.02f, 1, scene.Fake.Live[0].Ears);

		parent.Get<Transform>().Translation = new(-6, 0, 0);
		scene.Frames(1);
		AssertEars(1, 0.02f, scene.Fake.Live[0].Ears);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TheScaleFitsTheUnits(bool byDefault)
	{
		var scale = SpatialScale.New2d(0.01f);
		using var scene = new AudioScene(scale: byDefault ? scale : null);
		PlayAt(scene, new(300, 0, 5000), byDefault ? null : scale);
		scene.Frames(1);

		// The ears are scaled too: 0.04 apart.
		var expected = Spatial.Gains(new(3, 0, 0), new(-0.02f, 0, 0), new(0.02f, 0, 0));
		AssertEars(expected.Left, expected.Right, scene.Fake.Live[0].Ears);
		Assert.True(expected.Right > expected.Left && expected.Left > 0.01f);
	}

	[Fact]
	public void AScaleOfItsOwnComesFirst()
	{
		using var scene = new AudioScene(scale: SpatialScale.New(0));
		PlayAt(scene, new(3, 0, 0), SpatialScale.New(1));
		scene.Frames(1);
		AssertEars(0.02f, 1, scene.Fake.Live[0].Ears);
	}

	[Fact]
	public void OfTwoListenersTheFirstHears()
	{
		using var scene = new AudioScene();
		PlayAt(scene, new(3, 0, 0));
		scene.World.Entity().Set(new SpatialListener()).Set(new Transform());
		scene.World.Entity().Set(new SpatialListener()).Set(new Transform { Translation = new(6, 0, 0) });
		scene.Frames(10);

		AssertEars(0.02f, 1, scene.Fake.Live[0].Ears);
		Assert.Contains("SpatialListener", Assert.Single(scene.Reports));
	}

	[Fact]
	public void WithoutATransformItIsAtTheOrigin()
	{
		using var scene = new AudioScene();
		scene.World.Entity().Set(new SpatialListener()).Set(new Transform { Translation = new(-3, 0, 0) });
		scene.Play(1, Spatially);
		scene.Play(1, Spatially);
		scene.Frames(10);

		Assert.All(scene.Fake.Live, voice => AssertEars(0.02f, 1, voice.Ears));
		Assert.Contains("Transform", Assert.Single(scene.Reports));
	}

	[Fact]
	public void NothingIsSetWhileNothingMoves()
	{
		using var scene = new AudioScene();
		var entity = PlayAt(scene, new(3, 0, 0));
		scene.Frames(10);
		Assert.Equal(0, scene.Fake.EarsSet);

		scene.World.Get<Transform>(entity).Translation.X = 2;
		scene.Frames(10);
		Assert.Equal(1, scene.Fake.EarsSet);
	}
}
