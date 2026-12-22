using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class ColorTests
{
	[Fact]
	public void SrgbToLinear()
	{
		var linear = Color.Srgb(.5f, .5f, .5f, .25f).ToLinear();
		Assert.Equal(0.2140f, linear.X, precision: 4);
		Assert.Equal(linear.X, linear.Y);
		Assert.Equal(linear.X, linear.Z);
		Assert.Equal(.25f, linear.W);
		Assert.Equal(0.50196f, Color.FromHex(0xFF8000FF).G, precision: 5);
	}

	[Fact]
	public void FromHexReadsEveryChannel()
	{
		var c = Color.FromHex(0x336699CC);
		Assert.Equal((0x33 / 255f, 0x66 / 255f, 0x99 / 255f, 0xCC / 255f), (c.R, c.G, c.B, c.A));
	}

	[Fact]
	public void NewColorIsWhiteAndTransparentIsZero()
	{
		Assert.True(new Color() == Color.White);
		Assert.Equal(Vector4.One, new Color().ToLinear());
		Assert.Equal(Vector4.Zero, Color.Transparent.ToLinear());
	}

	[Fact]
	public void NamedColors()
	{
		Assert.Equal(Vector4.One, Color.White.ToLinear());
		Assert.Equal(Vector4.UnitW, Color.Black.ToLinear());
		Assert.Equal(Vector4.Zero, Color.Transparent.ToLinear());
		Assert.Equal(new Vector4(1, 0, 0, 1), Color.Red.ToLinear());
		Assert.Equal(new Vector4(0, 1, 0, 1), Color.Green.ToLinear());
		Assert.Equal(new Vector4(0, 0, 1, 1), Color.Blue.ToLinear());
	}
}
