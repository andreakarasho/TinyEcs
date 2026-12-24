namespace TinyEcs.Bevy.Audio.Tests;

public class VolumeTests
{
	// Bevy's own table.
	private static readonly (float Decibels, float Linear)[] Table =
	[
		(100, 100000), (90, 31623), (80, 10000), (70, 3162), (60, 1000), (50, 316.2f), (40, 100), (30, 31.62f), (20, 10), (10, 3.162f),
		(5.998f, 1.995f), (3.003f, 1.413f), (1.002f, 1.122f), (0, 1), (-1.002f, 0.891f), (-3.003f, 0.708f), (-5.998f, 0.501f), (-10, 0.3162f),
		(-20, 0.1f), (-30, 0.03162f), (-40, 0.01f), (-50, 0.003162f), (-60, 0.001f), (-70, 0.0003162f), (-80, 0.0001f), (-90, 0.00003162f), (-100, 0.00001f),
	];

	[Fact]
	public void ConvertsBetweenLinearAndDecibels()
	{
		foreach (var (decibels, linear) in Table)
			foreach (var volume in new[] { Volume.Linear(linear), Volume.Decibels(decibels), Volume.Linear(-linear) })
			{
				Assert.InRange(volume.ToDecibels(), decibels - 1e-2f, decibels + 1e-2f);
				Assert.InRange(volume.ToLinear() / linear, 1 - 1e-3f, 1 + 1e-3f);
			}
	}

	[Fact]
	public void SilenceIsMinusInfinityDecibels()
	{
		Assert.Equal(float.NegativeInfinity, Volume.Silent.ToDecibels());
		Assert.Equal(0, Volume.Decibels(float.NegativeInfinity).ToLinear());
		Assert.Equal(Volume.Silent, Volume.Decibels(float.NegativeInfinity));
		Assert.Equal(Volume.Silent, default);
	}

	[Fact]
	public void ChangesByPercentageAndFactor()
	{
		Assert.Equal(2, Volume.Linear(1).IncreaseByPercentage(100).ToLinear());
		Assert.Equal(1.5f, Volume.Linear(1).IncreaseByPercentage(50).ToLinear());
		Assert.Equal(0.75f, Volume.Linear(1).DecreaseByPercentage(25).ToLinear());
		Assert.Equal(0, Volume.Linear(1).DecreaseByPercentage(150).ToLinear());
		Assert.Equal(1, Volume.Linear(0.8f).ScaleToFactor(1.25f).ToLinear());
	}

	[Theory]
	[InlineData(0, 1)]
	[InlineData(0.5f, 0.5f)]
	[InlineData(1, 0)]
	[InlineData(7, 0)]
	[InlineData(-1, 1)]
	public void FadesTowardsAnother(float factor, float expected)
		=> Assert.Equal(expected, Volume.Linear(1).FadeTowards(Volume.Silent, factor).ToLinear());

	[Fact]
	public void MultipliesAndDivides()
	{
		Assert.Equal(10, (Volume.Linear(1) * Volume.Decibels(20)).ToLinear(), 1e-4f);
		Assert.Equal(0.1f, (Volume.Linear(1) / Volume.Decibels(20)).ToLinear(), 1e-4f);
		Assert.Equal(-3, (Volume.Decibels(-6) * Volume.Decibels(3)).ToDecibels());
		Assert.Equal(-9, (Volume.Decibels(-6) / Volume.Decibels(3)).ToDecibels());
		Assert.Equal(20, (Volume.Decibels(0) * Volume.Linear(10)).ToDecibels(), 1e-4f);
		Assert.Equal(0.25f, (Volume.Linear(0.5f) * Volume.Linear(0.5f)).ToLinear());
	}

	[Fact]
	public void ComparesLoudness()
	{
		Assert.True(Volume.Linear(0.5f) == Volume.Linear(-0.5f));
		Assert.True(Volume.Linear(1) == Volume.Decibels(0));
		Assert.Equal(Volume.Linear(1).GetHashCode(), Volume.Decibels(0).GetHashCode());
		Assert.Equal(Volume.Linear(0.5f).GetHashCode(), Volume.Linear(-0.5f).GetHashCode());
		Assert.True(Volume.Linear(0.5f) != Volume.Linear(0.6f));
		Assert.True(Volume.Linear(0.5f) < Volume.Decibels(0));
		Assert.True(Volume.Linear(-2) > Volume.Linear(1));
		Assert.True(Volume.Decibels(-6) <= Volume.Decibels(-6) && Volume.Decibels(-6) >= Volume.Decibels(-6));
	}

	[Fact]
	public void TheGlobalOneIsFull()
		=> Assert.Equal(Volume.Linear(1), new GlobalVolume().Volume);
}
