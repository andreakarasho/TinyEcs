using TinyEcs.Bevy.UI.Paint;
using Xunit;

namespace TinyEcs.Tests;

public class ColorMixingTests
{
	private static readonly Color Clear = new(0, 0, 0, 0), Half = new(0, 0, 255, 127.5f);

	// Those of CSS's color-mix(), but for colours out of gamut, which are cut here.
	public static readonly TheoryData<InterpolationColorSpace, Color, Color, float, Color> Mixes = new()
	{
		{ InterpolationColorSpace.Srgba, Color.Red, Color.Blue, 0.5f, new(127.5f, 0, 127.5f) },
		{ InterpolationColorSpace.Oklaba, Color.Red, Color.Blue, 0.5f, new(140, 83, 162) },
		{ InterpolationColorSpace.LinearRgba, Color.Black, Color.White, 0.5f, new(187.5f, 187.5f, 187.5f) },
		{ InterpolationColorSpace.Hsla, Color.Red, Color.Blue, 0.5f, new(255, 0, 255) },
		{ InterpolationColorSpace.HslaLong, Color.Red, Color.Blue, 0.5f, new(0, 255, 0) },
		{ InterpolationColorSpace.Hsla, Color.Blue, Color.Red, 0.25f, new(127.5f, 0, 255) },
		{ InterpolationColorSpace.HslaLong, Color.Red, Color.Red, 0.5f, new(0, 255, 255) },
		{ InterpolationColorSpace.Hsla, Color.White, Color.Red, 0.5f, new(223.125f, 159.375f, 159.375f) },
		{ InterpolationColorSpace.HslaLong, Color.White, Color.Red, 0.5f, new(223.125f, 159.375f, 159.375f) },
		{ InterpolationColorSpace.Hsva, Color.White, Color.Blue, 0.5f, new(127.5f, 127.5f, 255) },
		{ InterpolationColorSpace.HsvaLong, Color.Black, Color.Blue, 0.5f, new(63.75f, 63.75f, 127.5f) },
		{ InterpolationColorSpace.Oklcha, Color.White, Color.Black, 0.5f, new(99, 99, 99) },
		{ InterpolationColorSpace.Oklcha, Color.Red, Half, 0.0f, Color.Red },
	};

	[Theory]
	[MemberData(nameof(Mixes))]
	public void Two_colours_are_mixed_in_a_space(InterpolationColorSpace space, Color from, Color to, float by, Color expected)
		=> Near(expected, from.Mix(to, by, space));

	[Fact]
	public void The_ends_are_the_two_colours_and_what_fades_out_keeps_its_own()
	{
		foreach (var space in Enum.GetValues<InterpolationColorSpace>())
		{
			foreach (var color in new[] { Color.Red, Color.Black, Color.White, Color.Gray, new(10, 200, 30, 90), new(250, 128, 3), Half })
			{
				Near(color, color.Mix(Color.Green, 0, space));
				Near(color, Color.Green.Mix(color, 1, space));
				Near(color with { A = color.A / 4 }, color.Mix(Clear, 0.75f, space));
				Near(color with { A = color.A / 4 }, Clear.Mix(color, 0.25f, space));
			}
			Assert.Equal(0, Clear.Mix(Clear, 0.5f, space).A);
			// Never out of range, also where the way leaves what a screen can show.
			for (var i = 0; i <= 100; i++)
			{
				var mixed = Color.Red.Mix(Color.Blue, i / 100f, space);
				Assert.All(new[] { mixed.R, mixed.G, mixed.B }, c => Assert.InRange(c, 0, 255));
			}
		}
	}

	private static void Near(Color expected, Color actual)
	{
		Assert.Equal(expected.R, actual.R, 1f);
		Assert.Equal(expected.G, actual.G, 1f);
		Assert.Equal(expected.B, actual.B, 1f);
		Assert.Equal(expected.A, actual.A, 0.1f);
	}
}
