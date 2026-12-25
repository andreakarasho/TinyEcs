using System.Numerics;
using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Chunks of tiles and tilesets, without a GPU.</summary>
public class TilemapTests
{
	[Fact]
	public void DefaultTileIsNone()
	{
		Assert.Equal(8, Unsafe.SizeOf<TileData>());
		Assert.False(default(TileData).Visible);
		Assert.Equal((3, Color.White, true, TileOrientation.Default), (new TileData(3).TilesetIndex, new TileData(3).Color, new TileData(3).Visible, new TileData(3).Orientation));
		Assert.Equal(new TileData(0), new TileData());
		Assert.Equal(Color.Srgb(1, 0, 0, 1), new TileData { Color = Color.Srgb(3, -1, float.NaN, 1) }.Color);
	}

	[Fact]
	public void RowsFromTheTopAreTurned()
	{
		TileData[] tiles = [new(0), new(1), new(2), new(3), new(4), new(5)];
		var data = TilemapChunkTileData.FromYDownTiles(new(2, 3), tiles);
		Assert.Equal([4, 5, 2, 3, 0, 1], data.Tiles.Select(tile => (int)tile.TilesetIndex));
		Assert.Equal(new TileData(1), data.TileDataFromTilePos(new(2, 3), new(1, 2)));
		foreach (var (x, y) in new[] { (-1, 0), (2, 0), (0, 3), (0, -1) })
			Assert.Equal(default, data.TileDataFromTilePos(new(2, 3), new(x, y)));
		Assert.Equal(default, default(TilemapChunkTileData).TileDataFromTilePos(new(2, 3), new(0, 0)));
		Assert.Equal(default, data.TileDataFromTilePos(new(9, 9), new(8, 8)));
		Assert.Throws<ArgumentException>(() => TilemapChunkTileData.FromYDownTiles(new(2, 2), tiles));
		Assert.Throws<ArgumentException>(() => TilemapChunkTileData.FromYDownTiles(new(-2, -3), tiles));
	}

	[Fact]
	public void TransformOfATile()
	{
		var chunk = new TilemapChunk { ChunkSize = new(4, 3), TileDisplaySize = new(8, 10) };
		Assert.Equal(new(-12, -10, 0), chunk.CalculateTileTransform(new(0, 0)).Translation);
		Assert.Equal(new(12, 10, 0), chunk.CalculateTileTransform(new(3, 2)).Translation);
		for (var i = 0; i < 12; i++)
		{
			var at = chunk.CalculateTileTransform(new(i % 4, i / 4)).Translation;
			Assert.True(chunk.TryGetTilePos(new(at.X + 3.9f, at.Y - 4.9f), out var position));
			Assert.Equal(new(i % 4, i / 4), position);
		}
		foreach (var point in new Vector2[] { new(-16.1f, 0), new(16, 0), new(0, 15), new(0, -15.1f), new(float.NaN, 0) })
			Assert.False(chunk.TryGetTilePos(point, out _));
		Assert.False(default(TilemapChunk).TryGetTilePos(default, out _));
	}

	[Fact]
	public void ChunkHasBounds()
	{
		var app = new App(new World(), ThreadingMode.Single);
		TilemapPlugin.AddBounds(app);
		var chunk = app.GetWorld().Entity().Set(new TilemapChunk { ChunkSize = new(4, 2), TileDisplaySize = new(8, 10) });
		app.Update();
		Assert.Equal((new Vector2(-16, -10), new Vector2(16, 10)), (chunk.Get<Bounds2d>().Min, chunk.Get<Bounds2d>().Max));
		Assert.True(chunk.Has<Transform>() && chunk.Has<ViewVisibility>() && chunk.Has<TilemapChunkTileData>());
		// It is seen to change without a mark.
		chunk.Get<TilemapChunk>().ChunkSize = new(2, 2);
		app.Update();
		Assert.Equal(new(8, 10), chunk.Get<Bounds2d>().Max);
	}

	[Fact]
	public void BoundsAreOrdered()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddResource(new Assets<Image>());
		Text2dPlugin.AddBounds(app);
		Mesh2dPlugin.AddBounds(app);
		TilemapPlugin.AddBounds(app);
		SpritePlugin.AddBounds(app);
		Assert.Empty(app.FindAmbiguities());
	}

	// The runs of tiles that are sent, as "first-end".
	[Theory]
	[InlineData("")]
	[InlineData("0-1", 0)]
	[InlineData("1999-2000", 1999)]
	[InlineData("0-2000", 0, 500, 1000, 1500, 1999)]
	[InlineData("5-1018", 5, 505, 1017)] // 511 between the last two
	[InlineData("5-6 600-601", 5, 600)]
	[InlineData("7-8 520-522", 7, 520, 521)] // 512 between them
	public void ChangesNearEachOtherAreSentTogether(string runs, params int[] changed)
	{
		var (now, before) = (new TileData[2000], new TileData[2000]);
		foreach (var i in changed)
			now[i] = new(1);
		var found = new List<string>();
		for (var at = 0; TilemapDrawer.TryGetChange(now, before, ref at, out var first);)
			found.Add($"{first}-{at}");
		Assert.Equal(runs, string.Join(' ', found));
	}

	[Fact]
	public void GridToArray()
	{
		// 5x3 pixels, each with its number: two tiles of 2x3 or, of 2x1, six.
		var picture = Image.FromPixels(5, 3, [.. Enumerable.Range(0, 15).SelectMany(i => (byte[])[(byte)i, 0, 0, 255])], ImageFormat.Rgba8Unorm);
		(picture.Filter, picture.Mipmaps) = (ImageFilter.Nearest, true);
		static int[] Numbers(Image image) => [.. image.Data!.Where((_, i) => i % 4 == 0).Select(red => (int)red)];
		var tiles = picture.GridToArray(2, 3);
		Assert.Equal((2, 3, 2, ImageFilter.Nearest, true, ImageFormat.Rgba8Unorm), (tiles.Width, tiles.Height, tiles.ArrayLayers, tiles.Filter, tiles.Mipmaps, tiles.Format));
		Assert.Equal([0, 1, 5, 6, 10, 11, 2, 3, 7, 8, 12, 13], Numbers(tiles));
		tiles = picture.GridToArray(2, 1);
		Assert.Equal(6, tiles.ArrayLayers);
		Assert.Equal([0, 1, 2, 3, 5, 6, 7, 8, 10, 11, 12, 13], Numbers(tiles));

		foreach (var (width, height) in new[] { (0, 1), (1, -1), (6, 1), (1, 4) })
			Assert.Throws<ArgumentOutOfRangeException>(() => picture.GridToArray(width, height));
		foreach (var none in new[] { tiles, Image.NewRenderTarget(4, 4), new Image { Width = 4, Height = 4, Data = new byte[4 * 4 * 4 * 6], IsCube = true }, new Image { Width = 4, Height = 4, Data = new byte[63] } })
			Assert.Throws<InvalidOperationException>(() => none.GridToArray(1, 1));
		Assert.Throws<InvalidOperationException>(() => tiles.Write(RectInt.FromSize(default, new(1, 1)), new byte[4]));
		Assert.Throws<InvalidOperationException>(() => new Image { Width = 2, Height = 1, Data = new byte[8], ArrayLayers = 1 }.PanoramaToCube());
	}
}

/// <summary>What of chunks reaches the device: without a GPU.</summary>
public sealed class TilemapSendTests : IDisposable
{
	private readonly BlankDevice _device = new() { KeepsData = true };
	private readonly RenderHarness _h;
	private readonly Handle<Image> _tileset;

	public TilemapSendTests()
	{
		_h = new(device: _device);
		_tileset = _h.Images.Add(new Image { Width = 4, Height = 4, Data = new byte[4 * 4 * 4 * 3], ArrayLayers = 3 });
	}

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Mistakes);
	}

	private ulong Spawn(int width, int height, float x = 0, Handle<Image>? tileset = null, int? tiles = null) => _h.App.GetWorld().Entity().Set(Transform.FromXY(x, 0))
		.Set(new TilemapChunk { ChunkSize = new(width, height), TileDisplaySize = new(1, 1), Tileset = tileset ?? _tileset })
		.Set(new TilemapChunkTileData { Tiles = [.. Enumerable.Range(0, tiles ?? width * height).Select(i => new TileData((ushort)(i % 3)))] }).ID;

	private ref TileData Tile(ulong chunk, int i) => ref _h.Get<TilemapChunkTileData>(chunk).Tiles[i];

	private (ulong Offset, int Bytes)[] SentIn(Action change)
	{
		_device.Writes.Clear();
		change();
		_h.Frame();
		return [.. _device.Writes.Where(write => write.Label.Contains("tiles")).Select(write => (write.Offset, write.Bytes))];
	}

	[Fact]
	public void OnlyWhatChangedIsSent()
	{
		var first = 0ul;
		Assert.Equal(64 * 64 * 8, SentIn(() => first = Spawn(64, 64)).Sum(write => write.Bytes));
		var second = 0ul;
		SentIn(() => second = Spawn(8, 8));
		Assert.Empty(SentIn(() => { }));
		Assert.Equal([(100 * 8, 8)], SentIn(() => Tile(first, 100).TilesetIndex = 2));
		Assert.Equal([((4096 + 9) * 8, 8)], SentIn(() => Tile(second, 9).Orientation = TileOrientation.MirrorH));
		Assert.Empty(SentIn(() => Tile(second, 9).Orientation = TileOrientation.MirrorH));
		// Moved, it has the same tiles.
		Assert.Empty(SentIn(() => _h.Get<Transform>(first).Translation.X = 3));
		// Another array of the same tiles.
		Assert.Empty(SentIn(() => _h.Get<TilemapChunkTileData>(first).Tiles = [.. _h.Get<TilemapChunkTileData>(first).Tiles]));
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void OutOfViewIsNotDrawnAndNotSent()
	{
		ulong near = Spawn(8, 8), far = 0;
		_h.Frame();
		var draws = _device.Draws;
		Assert.Empty(SentIn(() => far = Spawn(8, 8, x: 500)));
		Assert.Empty(SentIn(() => Tile(far, 0).TilesetIndex = 2));
		Assert.Single(_h.Render.App.GetResource<RenderPhases>()[0].Opaque);
		// It comes into view with all that changed meanwhile.
		Assert.Equal(64 * 8, SentIn(() => _h.Get<Transform>(far).Translation.X = 0).Sum(write => write.Bytes));
		Assert.Equal(2, _h.Render.App.GetResource<RenderPhases>()[0].Opaque.Count);
		Assert.Equal(1, _device.Drawn.Count(call => call.Instances == 2));
		Assert.NotEqual(near, far);
		Assert.True(draws > 0);
	}

	[Fact]
	public void MapOfManyChunksIsOneDraw()
	{
		for (var i = 0; i < 100; i++)
			Spawn(16, 16, x: i % 10);
		_h.Frame();
		_device.Drawn.Clear();
		_h.Frame();
		Assert.Contains(_device.Drawn, call => call.Instances == 100);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void WrongNumberOfTilesIsReportedOnce()
	{
		var chunk = Spawn(4, 4, tiles: 15);
		var none = Spawn(0, 4, tiles: 0);
		var negative = Spawn(-2, -2, tiles: 4);
		Spawn(4, 4);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(3, _h.Errors.Count);
		Assert.Contains("15 tiles for 4x4", _h.Errors.Single(error => error.Source.EndsWith($" {chunk}")).Error.Message);
		Assert.Contains(_h.Errors, error => error.Source.EndsWith($" {none}"));
		Assert.Contains(_h.Errors, error => error.Source.EndsWith($" {negative}"));
		Assert.Single(_h.Render.App.GetResource<RenderPhases>()[0].Opaque);

		_h.Get<TilemapChunkTileData>(chunk).Tiles = new TileData[16];
		_h.Frame();
		Assert.Equal(2, _h.Render.App.GetResource<RenderPhases>()[0].Opaque.Count);
		Assert.Equal(3, _h.Errors.Count);
	}

	// While both load.
	[Fact]
	public void NothingThereYetIsNoError()
	{
		_h.App.GetWorld().Entity().Set(new TilemapChunk { ChunkSize = new(4, 4), TileDisplaySize = new(1), Tileset = _tileset });
		Spawn(4, 4, tileset: new(77, 1));
		_h.Frame();
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.DoesNotContain(_device.Drawn, call => call.Buffers.Values.Any(buffer => buffer.Length == 48));
	}

	[Fact]
	public void PictureIsNoTileset()
	{
		var picture = _h.Images.Add(Image.FromPixels(4, 4, new byte[64]));
		Spawn(4, 4, tileset: picture);
		_h.Spawn(new Sprite { Image = _tileset });
		_h.Frame();
		_h.Frame();
		Assert.Equal(["it is an array, where a picture belongs: what shows it is not drawn", "it is a picture, where an array belongs: what shows it is not drawn"], _h.Errors.Select(error => error.Error.Message).OrderDescending());
	}

	[Theory]
	[InlineData("a render target is no array", 0, true, false, 3)]
	[InlineData("a cube is no array", 64 * 6, false, true, 6)]
	[InlineData("an array has at least one layer, not 0", 0, false, false, 0)]
	[InlineData("an array of 3 4x4 Rgba8UnormSrgb images takes 192 bytes, not 64", 64, false, false, 3)]
	public void WrongArrays(string message, int bytes, bool isTarget, bool isCube, int layers)
	{
		_h.Images.Add(new Image { Width = 4, Height = 4, Data = isTarget ? null : new byte[bytes], IsRenderTarget = isTarget, IsCube = isCube, ArrayLayers = layers });
		_h.Frame();
		Assert.Contains(message, Assert.Single(_h.Errors).Error.Message);
	}

	[Fact]
	public void DespawnedChunksGiveTheirPlaceBack()
	{
		ulong[] chunks = [.. Enumerable.Range(0, 50).Select(_ => Spawn(64, 64))];
		_h.Frame();
		var size = _device.Buffers.Where(buffer => buffer.Label.Contains("tiles")).Sum(buffer => (long)buffer.Size);
		Assert.True(size > 0);
		for (var round = 0; round < 5; round++)
		{
			foreach (var chunk in chunks)
				_h.App.GetWorld().Delete(chunk);
			_h.Frame();
			chunks = [.. Enumerable.Range(0, 50).Select(_ => Spawn(64, 64))];
			_h.Frame();
		}
		Assert.True(_device.Buffers.Where(buffer => buffer.Label.Contains("tiles")).Sum(buffer => (long)buffer.Size) <= size);
		foreach (var chunk in chunks)
			_h.App.GetWorld().Delete(chunk);
		_h.Frame();
		// One is kept for the next.
		Assert.Single(_device.Buffers, buffer => buffer.Label.Contains("tiles"));
		Assert.Empty(_h.Errors);
	}

	// A buffer gets the number of one that was released: what was bound for that one is gone.
	[Fact]
	public void BuffersThatComeAndGoAreBoundAnew()
	{
		Spawn(4, 4);
		for (var round = 0; round < 3; round++)
		{
			_h.Frame();
			var big = Spawn(600, 600);
			_h.Frame();
			Assert.Equal(2, _device.Buffers.Count(buffer => buffer.Label.Contains("tiles")));
			Assert.Equal(2, _device.HoldsWhatLives("tiles").Count());
			Assert.All(_device.HoldsWhatLives("tiles"), Assert.True);
			_h.App.GetWorld().Delete(big);
			_h.Frame();
			Assert.Single(_device.Buffers, buffer => buffer.Label.Contains("tiles"));
			Assert.All(_device.HoldsWhatLives("tiles"), Assert.True);
			Assert.Empty(_device.Mistakes);
		}
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void ChunkOfAnotherSizeAndTileset()
	{
		var chunk = Spawn(4, 4);
		_h.Frame();
		_h.Get<TilemapChunk>(chunk).ChunkSize = new(100, 100);
		_h.Get<TilemapChunkTileData>(chunk).Tiles = new TileData[10000];
		_h.Get<TilemapChunk>(chunk).Tileset = _h.Images.Add(new Image { Width = 1, Height = 1, Data = new byte[4], ArrayLayers = 1 });
		_h.Frame();
		// Written anew with more layers, and removed.
		_h.Images.GetMut(_tileset).ArrayLayers = 6;
		_h.Images.GetMut(_tileset).Data = new byte[64 * 6];
		_h.Get<TilemapChunk>(chunk).Tileset = _tileset;
		_h.Frame();
		_h.Images.Remove(_tileset);
		_h.Frame();
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void WithoutChunksNothingOfThem()
	{
		var chunk = 0ul;
		_h.Spawn(Sprite.FromColor(Color.Red, new(10, 10)));
		_h.Frame();
		_h.Frame();
		string[] OfChunks() => [.. _device.Live.Where(label => label.Contains("tile") && !label.StartsWith("image"))];
		Assert.DoesNotContain(OfChunks(), label => label.StartsWith("pipeline") || label.Contains("tiles"));
		var draws = _device.Draws;
		chunk = Spawn(4, 4);
		_h.Frame();
		Assert.Equal(draws + 1, _device.Draws);
		Assert.Contains(OfChunks(), label => label.EndsWith("tinyecs::tilemap_chunk"));
		Assert.NotEqual(0ul, chunk);
	}
}

/// <summary>Chunks on the GPU. The target is 64x64 with its centre at the origin; 1 unit is 1 pixel.</summary>
public sealed class TilemapDrawTests : IDisposable
{
	private static readonly (int R, int G, int B, int A) Black = (0, 0, 0, 255), White = (255, 255, 255, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);
	private static readonly (int R, int G, int B, int A)[] s_four = [Red, Green, Blue, White];

	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	/// <summary>Tiles of <paramref name="size"/> pixels a side, by their colours.</summary>
	private Handle<Image> Tileset(int size, int layers, Func<int, int, int, (int R, int G, int B, int A)> color, ImageFilter filter = ImageFilter.Nearest, bool mipmaps = false) => _h.Images.Add(new Image
	{
		Width = size, Height = size, ArrayLayers = layers, Filter = filter, Mipmaps = mipmaps,
		Data = [.. Enumerable.Range(0, layers * size * size).SelectMany(i => color(i / (size * size), i % size, i / size % size) is var c ? (byte[])[(byte)c.R, (byte)c.G, (byte)c.B, (byte)c.A] : [])],
	});

	/// <summary>Red, green / blue, white; layer 1 is all green.</summary>
	private Handle<Image> Quarters() => Tileset(2, 2, (layer, x, y) => layer == 1 ? Green : s_four[y * 2 + x]);

	private ulong Spawn(TilemapChunk chunk, TileData[] tiles, Transform? at = null) => _h.App.GetWorld().Entity().Set(at ?? new()).Set(chunk).Set(new TilemapChunkTileData { Tiles = tiles }).ID;

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private static void IsNear((int R, int G, int B, int A) expected, (int R, int G, int B, int A) got, int by = 1)
		=> Assert.True(Math.Abs(expected.R - got.R) <= by && Math.Abs(expected.G - got.G) <= by && Math.Abs(expected.B - got.B) <= by, $"expected {expected}, got {got}");

	[GpuFact]
	public void TilesFromTheBottomLeft()
	{
		var tileset = Tileset(1, 4, (layer, _, _) => s_four[layer]);
		Spawn(new() { ChunkSize = new(3, 2), TileDisplaySize = new(8, 16), Tileset = tileset }, [new(0), new(1), new(2), new(3), default, new(0)]);
		Frame();
		// The chunk reaches from 20 to 44, and from 16 to 48.
		Assert.Equal((Red, Green, Blue), (_h.Pixel(20, 47), _h.Pixel(32, 40), _h.Pixel(43, 32)));
		Assert.Equal((White, Black, Red), (_h.Pixel(20, 31), _h.Pixel(32, 24), _h.Pixel(43, 16)));
		foreach (var (x, y) in new[] { (19, 40), (44, 40), (24, 15), (24, 48) })
			Assert.Equal(Black, _h.Pixel(x, y));
	}

	// The four quarters of a tile, from the top left, row by row. What each word of the name does, by hand.
	[GpuTheory]
	[InlineData(TileOrientation.Default, "RGBW")]
	[InlineData(TileOrientation.Rotate90, "GWRB")]
	[InlineData(TileOrientation.Rotate180, "WBGR")]
	[InlineData(TileOrientation.Rotate270, "BRWG")]
	[InlineData(TileOrientation.MirrorH, "GRWB")]
	[InlineData(TileOrientation.MirrorHRotate90, "RBGW")]
	[InlineData(TileOrientation.MirrorHRotate180, "BWRG")]
	[InlineData(TileOrientation.MirrorHRotate270, "WGBR")]
	public void Orientations(TileOrientation orientation, string quarters)
	{
		Spawn(new() { ChunkSize = new(1, 1), TileDisplaySize = new(16), Tileset = Quarters() }, [new(0) { Orientation = orientation }]);
		Frame();
		string Name((int, int, int, int) color) => color == Red ? "R" : color == Green ? "G" : color == Blue ? "B" : color == White ? "W" : "?";
		Assert.Equal(quarters, Name(_h.Pixel(28, 28)) + Name(_h.Pixel(35, 28)) + Name(_h.Pixel(28, 35)) + Name(_h.Pixel(35, 35)));
	}

	[GpuFact]
	public void WhatIsNotDrawn()
	{
		_h.Spawn(Sprite.FromColor(Color.Blue, new(64, 64)), Transform.FromXYZ(0, 0, -1));
		Spawn(new() { ChunkSize = new(4, 1), TileDisplaySize = new(16), Tileset = Quarters() }, [new(1), new(1) { Visible = false }, new(2), new(1) { Color = Color.Srgb(1, 1, 1, 0) }]);
		Frame();
		Assert.Equal((Green, Blue, Blue, Blue), (_h.Pixel(8, 32), _h.Pixel(24, 32), _h.Pixel(40, 32), _h.Pixel(56, 32)));
	}

	[GpuFact]
	public void AlphaModes()
	{
		var tileset = Tileset(1, 2, (layer, _, _) => (255, 255, 255, layer == 0 ? 0 : 128));
		var modes = new[] { AlphaMode2d.Opaque, AlphaMode2d.Blend, AlphaMode2d.Mask(0.4f), AlphaMode2d.Mask(0.6f) };
		for (var i = 0; i < 4; i++)
			Spawn(new() { ChunkSize = new(1, 2), TileDisplaySize = new(16), Tileset = tileset, AlphaMode = modes[i] }, [new(0), new(1) { Color = Color.Red }], Transform.FromXY(i * 16 - 24, 0));
		Frame();
		for (var i = 0; i < 4; i++)
			Assert.Equal((i, Black), (i, _h.Pixel(8 + i * 16, 40)));
		Assert.Equal((Red, Red, Black), (_h.Pixel(8, 24), _h.Pixel(40, 24), _h.Pixel(56, 24)));
		// Half of the light, as a sprite does.
		_h.Spawn(new Sprite { Image = _h.Images.Add(Image.FromPixels(1, 1, [255, 0, 0, 128])), CustomSize = new(16, 16) }, Transform.FromXY(-8, -24));
		Frame();
		Assert.Equal(_h.Pixel(24, 56), _h.Pixel(24, 24));
	}

	[GpuFact]
	public void ColorsAreThoseOfSprites()
	{
		var color = Color.Srgb(0.2f, 0.6f, 0.8f);
		Spawn(new() { ChunkSize = new(1, 1), TileDisplaySize = new(16), Tileset = Tileset(1, 1, (_, _, _) => (200, 100, 50, 255)) }, [new(0) { Color = color }], Transform.FromXY(-16, 0));
		_h.Spawn(new Sprite { Image = _h.Images.Add(Image.FromPixels(1, 1, [200, 100, 50, 255])), Color = color, CustomSize = new(16, 16) }, Transform.FromXY(16, 0));
		Frame();
		IsNear(_h.Pixel(48, 32), _h.Pixel(16, 32));
		Assert.NotEqual(Black, _h.Pixel(16, 32));
	}

	[GpuFact]
	public void DepthAndLayers()
	{
		var chunk = new TilemapChunk { ChunkSize = new(1, 1), TileDisplaySize = new(16), Tileset = Quarters() };
		Spawn(chunk, [new(1)], Transform.FromXYZ(0, 0, 2));
		_h.Spawn(Sprite.FromColor(Color.Red, new(32, 32)), Transform.FromXYZ(0, 0, 1));
		var other = Spawn(chunk, [new(1)], Transform.FromXYZ(0, 24, 3));
		_h.App.GetWorld().Set(other, RenderLayers.Layer(3));
		Frame();
		Assert.Equal((Green, Red, Black), (_h.Pixel(32, 32), _h.Pixel(18, 32), _h.Pixel(32, 8)));
	}

	// As picking has it, whatever its alpha mode.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SpritesOfTheSameZAreInFront(bool isFirst)
	{
		var sprite = Sprite.FromColor(Color.Red, new(32, 32));
		if (isFirst)
			_h.Spawn(sprite);
		Spawn(new() { ChunkSize = new(3, 3), TileDisplaySize = new(16), Tileset = Quarters(), AlphaMode = AlphaMode2d.Blend }, [.. Enumerable.Repeat(new TileData(1), 9)]);
		if (!isFirst)
			_h.Spawn(sprite);
		Frame();
		Assert.Equal((Red, Green), (_h.Pixel(32, 32), _h.Pixel(10, 32)));
	}

	[GpuFact]
	public void EachCameraShowsItsLayers()
	{
		_h.Get<Camera>(_h.Camera).Viewport = new() { Width = 32, Height = 64 };
		var other = _h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black), new() { X = 32, Width = 32, Height = 64 });
		_h.App.GetWorld().Set(other, RenderLayers.Layer(1));
		var chunk = new TilemapChunk { ChunkSize = new(1, 1), TileDisplaySize = new(16), Tileset = Tileset(1, 4, (layer, _, _) => s_four[layer]) };
		foreach (var (layer, y) in new[] { (0, 16), (1, -16) })
			_h.App.GetWorld().Set(Spawn(chunk, [new((ushort)layer)], Transform.FromXY(0, y)), RenderLayers.Layer(layer));
		Frame();
		Assert.Equal((Red, Black), (_h.Pixel(16, 16), _h.Pixel(16, 48)));
		Assert.Equal((Black, Green), (_h.Pixel(48, 16), _h.Pixel(48, 48)));
	}

	private struct Layered : IMaterial2d<Layered>
	{
		public const string Shader = """
			#import tinyecs::mesh2d
			@group(2) @binding(0) var layers: texture_2d_array<f32>;
			@group(2) @binding(1) var layers_sampler: sampler;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return textureSample(layers, layers_sampler, in.uv, select(1, 2, in.uv.x > 0.5)); }
			""";

		public Handle<Image> Layers;

		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.TextureArray(0, Layers);
			builder.Sampler(1, Layers);
		}
	}

	[GpuFact]
	public void ArrayInAMaterialOfOnesOwn()
	{
		_h.App.AddPlugin(new Material2dPlugin<Layered> { FragmentShader = _h.Shaders.Add(new Shader { Source = Layered.Shader }) });
		var layers = Tileset(1, 4, (layer, _, _) => s_four[layer]);
		var material = _h.App.GetResource<Assets<Layered>>().Add(new() { Layers = layers });
		_h.Spawn(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) }, new MeshMaterial2d<Layered> { Material = material });
		Frame();
		Assert.Equal((Green, Blue), (_h.Pixel(20, 32), _h.Pixel(44, 32)));
		// A picture is none.
		_h.App.GetResource<Assets<Layered>>().GetMut(material).Layers = _h.Images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
		_h.Frame();
		_h.Frame();
		Assert.Contains("where an array belongs", Assert.Single(_h.Errors).Error.Message);
		Assert.Equal(Black, _h.Pixel(20, 32));
	}

	[GpuFact]
	public void ChangedTileShows()
	{
		var tileset = Tileset(1, 4, (layer, _, _) => s_four[layer]);
		var chunk = Spawn(new() { ChunkSize = new(64, 64), TileDisplaySize = new(1), Tileset = tileset }, [.. Enumerable.Repeat(new TileData(0), 4096)]);
		Frame();
		_h.Get<TilemapChunkTileData>(chunk).Tiles[10 * 64 + 20] = new(2);
		Frame();
		for (var i = 0; i < 4096; i++)
			Assert.Equal((i, i == 10 * 64 + 20 ? Blue : Red), (i, _h.Pixel(i % 64, 63 - i / 64)));
	}

	[GpuFact]
	public void WarmFramesAllocateNothing()
	{
		var tileset = Tileset(1, 4, (layer, _, _) => s_four[layer]);
		foreach (var x in new[] { 0, 5, 1000 })
			Spawn(new() { ChunkSize = new(64, 64), TileDisplaySize = new(1), Tileset = tileset }, [.. Enumerable.Repeat(new TileData(0), 4096)], Transform.FromXY(x, 0));
		var frame = 0;
		_h.App.AddSystem((Query<Data<TilemapChunkTileData>> chunks) =>
		{
			foreach (var (_, data) in chunks)
				data.Ref.Tiles[frame * 7 % 4096].TilesetIndex = (ushort)(++frame % 3);
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
		Assert.Empty(_h.Errors);
	}

	public static TheoryData<float, float, bool, bool> Zooms()
	{
		var all = new TheoryData<float, float, bool, bool>();
		foreach (var zoom in new[] { 0.37f, 0.83f, 1f, 1.3f, 2.71f, 7.07f })
		foreach (var angle in new[] { 0f, 0.3f })
		foreach (var smooth in new[] { false, true })
		foreach (var samples in new[] { false, true })
			all.Add(zoom, angle, smooth, samples);
		return all;
	}

	/// <summary>
	/// The classic fault of tile maps, over the seams in chunks and between them: a line of what is behind, of a tile's neighbour in the set, or of a mipmap that is too small.
	/// </summary>
	[GpuTheory]
	[MemberData(nameof(Zooms))]
	public void NoSeams(float zoom, float angle, bool isSmooth, bool hasSamples)
	{
		// Layer 1 is red; the ones beside it are green and white.
		var tileset = Tileset(8, 3, (layer, _, _) => layer == 1 ? Red : layer == 0 ? Green : White, isSmooth ? ImageFilter.Linear : ImageFilter.Nearest, mipmaps: isSmooth);
		var camera = new Transform { Scale = new(1 / zoom, 1 / zoom, 1), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle) };
		if (!hasSamples)
			_h.App.GetWorld().Set(_h.Camera, Msaa.Off);
		for (var y = -4; y < 4; y++)
		for (var x = -4; x < 4; x++)
			Spawn(new() { ChunkSize = new(4, 4), TileDisplaySize = new(8), Tileset = tileset }, [.. Enumerable.Repeat(new TileData(1), 16)], Transform.FromXY(x * 32, y * 32));
		foreach (var offset in new Vector2[] { default, new(0.5f, 0.5f), new(3.33f, -7.77f), new(0.013f, 0.49f) })
		{
			_h.App.GetWorld().Set(_h.Camera, camera with { Translation = new(offset, 0) });
			Frame();
			for (var i = 0; i < 4096; i++)
			{
				if (_h.Pixel(i % 64, i / 64) != Red)
					Assert.Fail($"{_h.Pixel(i % 64, i / 64)} at {i % 64}, {i / 64} from {offset}");
			}
		}
	}

	// Only the smallest mipmaps mix the two colours: at this size none shows, unless a jump of the coordinate at an edge asks for one.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void EdgesTakeTheMipmapOfTheRest(bool isTurned)
	{
		var tileset = Tileset(8, 1, (_, x, _) => x < 4 ? Red : Blue, mipmaps: true);
		TileData tile = new(0) { Orientation = isTurned ? TileOrientation.Rotate90 : default };
		Spawn(new() { ChunkSize = new(6, 6), TileDisplaySize = new(9.7f), Tileset = tileset }, [.. Enumerable.Repeat(tile, 36)]);
		Frame();
		for (var i = 0; i < 56 * 56; i++)
		{
			var pixel = _h.Pixel(4 + i % 56, 4 + i / 56);
			Assert.True(pixel == Red || pixel == Blue, $"{pixel} at {4 + i % 56}, {4 + i / 56}");
		}
	}

	// Smooth, a tile ends as its last pixel: nothing of its other side, and nothing of the next one.
	[GpuFact]
	public void SmoothTilesEndAtTheirEdge()
	{
		var tileset = Tileset(2, 2, (layer, x, _) => layer == 1 ? Green : x == 0 ? Red : Blue, ImageFilter.Linear);
		Spawn(new() { ChunkSize = new(3, 1), TileDisplaySize = new(20), Tileset = tileset }, [new(1), new(0), new(1)]);
		Frame();
		Assert.Equal((Green, Red, Red), (_h.Pixel(21, 32), _h.Pixel(22, 32), _h.Pixel(26, 32)));
		Assert.Equal((Blue, Blue, Green), (_h.Pixel(37, 32), _h.Pixel(41, 32), _h.Pixel(42, 32)));
	}

	// Smaller than a pixel each, tiles take the mean of their picture from its mipmaps.
	[GpuFact]
	public void SmallTilesAreAveraged()
	{
		var tileset = Tileset(8, 1, (_, x, _) => x % 2 == 0 ? White : Black, ImageFilter.Linear, mipmaps: true);
		Spawn(new() { ChunkSize = new(100, 100), TileDisplaySize = new(0.7f), Tileset = tileset }, [.. Enumerable.Repeat(new TileData(0), 10000)]);
		Frame();
		for (var i = 0; i < 64; i++)
			IsNear((188, 188, 188, 255), _h.Pixel(i, 20), 2);
	}

	// Of a random map at an odd zoom, each pixel against the tile that the CPU finds there.
	[GpuTheory]
	[InlineData(3.7f)]
	[InlineData(9.1f)]
	public void EveryPixelIsThatOfItsTile(float size)
	{
		var random = new Random(4);
		(int, int, int, int)[] colors = [.. Enumerable.Range(0, 20 * 4).Select(_ => (random.Next(256), random.Next(256), random.Next(256), 255))];
		var chunk = new TilemapChunk { ChunkSize = new(17, 19), TileDisplaySize = new(size, size * 0.9f), Tileset = Tileset(2, 20, (layer, x, y) => colors[layer * 4 + y * 2 + x]) };
		TileData[] tiles = [.. Enumerable.Range(0, 17 * 19).Select(_ => new TileData((ushort)random.Next(20)) { Orientation = (TileOrientation)random.Next(8) })];
		Spawn(chunk, tiles, Transform.FromXY(1.23f, -0.77f));
		_h.App.GetWorld().Set(_h.Camera, Msaa.Off); // or the edge of the chunk is blended
		Frame();
		var seen = 0;
		for (var i = 0; i < 4096; i++)
		{
			var at = new Vector2(i % 64 - 31.5f - 1.23f, 31.5f - i / 64 + 0.77f);
			if (!chunk.TryGetTilePos(at, out var position))
				continue;
			// Not on an edge between two pixels, where either may be right.
			var place = chunk.Place(at) * 2;
			if (Math.Abs(place.X - MathF.Round(place.X)) < 0.01f || Math.Abs(place.Y - MathF.Round(place.Y)) < 0.01f)
				continue;
			var tile = tiles[position.Y * 17 + position.X];
			var turned = tile.Orientation.Turned(new(place.X / 2 - position.X - 0.5f, position.Y + 0.5f - place.Y / 2));
			Assert.Equal((i, colors[tile.TilesetIndex * 4 + (turned.Y > 0 ? 2 : 0) + (turned.X > 0 ? 1 : 0)]), (i, _h.Pixel(i % 64, i / 64)));
			seen++;
		}
		Assert.True(seen > 3000);
	}
}
