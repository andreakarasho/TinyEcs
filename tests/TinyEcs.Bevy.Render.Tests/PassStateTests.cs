using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a pass sets, and that it draws the same as if it set everything each time.</summary>
public sealed class PassStateTests : IDisposable
{
	private static readonly (int, int, int, int) Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	private int Sets => _h.Render.App.GetResource<RenderFrame>().Pass.Sets;

	private Handle<Image> One(byte r, byte g, byte b) => _h.Images.Add(Image.FromPixels(1, 1, [r, g, b, 255]));

	private void Sprite(Handle<Image> image, float x, float z) => _h.Spawn(new Sprite { Image = image, CustomSize = new(8) }, Transform.FromXYZ(x, 0, z));

	private void Mesh(Handle<Mesh> mesh, Handle<ColorMaterial> material, float x, float z)
		=> _h.App.GetWorld().Entity().Set(new Mesh2d { Mesh = mesh }).Set(new MeshMaterial2d<ColorMaterial> { Material = material }).Set(Transform.FromXYZ(x, 0, z));

	private Handle<ColorMaterial> Material(Color color) => _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = color, AlphaMode = AlphaMode2d.Blend });

	private Handle<Mesh> Square() => _h.App.GetResource<Assets<Mesh>>().Add(Render.Mesh.Rectangle(8, 8));

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void SpritesSetOnlyTheImageAgain()
	{
		var (red, green) = (One(255, 0, 0), One(0, 255, 0));
		for (var i = 0; i < 6; i++)
			Sprite(i % 2 == 0 ? red : green, i * 10 - 28, i);
		Frame();
		// The view, the pipeline and the instances once.
		Assert.Equal(3 + 6, Sets);
		for (var i = 0; i < 6; i++)
			Assert.Equal(i % 2 == 0 ? Red : Green, _h.Pixel(i * 10 + 4, 32));
	}

	[GpuFact]
	public void MeshesSetOnlyTheMaterialAgain()
	{
		var square = Square();
		for (var i = 0; i < 6; i++)
			Mesh(square, Material(i % 2 == 0 ? Color.Red : Color.Green), i * 10 - 28, i);
		Frame();
		// The view, the pipeline, two vertex buffers and the indices once; two groups for each material.
		Assert.Equal(5 + 6 * 2, Sets);
		for (var i = 0; i < 6; i++)
			Assert.Equal(i % 2 == 0 ? Red : Green, _h.Pixel(i * 10 + 4, 32));
	}

	// They share the numbers of groups and vertex buffers, not what is in them.
	[GpuFact]
	public void SpritesAndMeshesByTurnsDrawRight()
	{
		var (green, square, red, blue) = (One(0, 255, 0), Square(), Material(Color.Red), Material(Color.Blue));
		for (var i = 0; i < 6; i++)
		{
			if (i % 2 == 0)
				Sprite(green, i * 10 - 28, i);
			else
				Mesh(square, i == 3 ? blue : red, i * 10 - 28, i);
		}
		Frame();
		foreach (var (i, color) in new[] { (0, Green), (1, Red), (2, Green), (3, Blue), (4, Green), (5, Red) })
			Assert.Equal(color, _h.Pixel(i * 10 + 4, 32));
	}

	// QuadDrawer sets everything through the raw encoder.
	[GpuFact]
	public void WhatADrawerDidWithTheEncoderIsNotAssumed()
	{
		var green = One(0, 255, 0);
		Sprite(green, -28, 0);
		_h.Spawn(new Quad { Center = new(-18, 0), Size = new(8), Z = 1, Color = new(1, 0, 0, 1) });
		Sprite(green, -8, 2);
		_h.Spawn(new Quad { Center = new(2, 0), Size = new(8), Z = 3, Color = new(0, 0, 1, 1) });
		Sprite(green, 12, 4);
		Frame();
		foreach (var (i, color) in new[] { (0, Green), (1, Red), (2, Green), (3, Blue), (4, Green) })
			Assert.Equal(color, _h.Pixel(i * 10 + 4, 32));
	}

	[GpuFact]
	public void EachPassSetsEverythingAgain()
	{
		Sprite(One(0, 255, 0), 0, 0);
		Frame();
		Assert.Equal(4, Sets);
		_h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black));
		Frame();
		Assert.Equal(4, Sets);
		Assert.Equal(Green, _h.Pixel(32, 32));
	}
}
