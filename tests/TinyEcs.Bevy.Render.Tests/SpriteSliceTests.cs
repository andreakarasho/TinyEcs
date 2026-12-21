using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

public class SpriteSliceTests
{
	private readonly Assets<TextureAtlasLayout> _layouts = new();
	private readonly List<SpriteQuad> _quads = [];

	// Any handle but the default: the geometry gets the size of the image, not the image.
	private static readonly Handle<Image> SomeImage = new(0, 1);

	private static Sprite Drawn(float width, float height, SpriteImageMode mode)
		=> new() { Image = SomeImage, CustomSize = new(width, height), ImageMode = mode };

	private static Rect R(float left, float bottom, float right, float top) => new() { Min = new(left, bottom), Max = new(right, top) };

	private List<SpriteQuad> Quads(in Sprite sprite, float imageWidth, float imageHeight, Vector2 anchor = default)
	{
		_quads.Clear();
		SpriteSlices.AppendQuads(sprite, anchor, new Vector2(imageWidth, imageHeight), _layouts, _quads);
		return _quads;
	}

	// The UV rectangle in pixels of the image: Min at the quad's top left, Max at its bottom right.
	private static void HasQuad(List<SpriteQuad> quads, Rect area, Rect source, float imageWidth, float imageHeight)
	{
		var pixels = new Vector2(imageWidth, imageHeight);
		Assert.Contains(quads, quad => Vector2.Distance(area.Min, quad.Area.Min) < 1e-3f && Vector2.Distance(area.Max, quad.Area.Max) < 1e-3f
			&& Vector2.Distance(source.Min, quad.Uv.Min * pixels) < 1e-3f && Vector2.Distance(source.Max, quad.Uv.Max * pixels) < 1e-3f);
	}

	private void IsQuad(in Sprite sprite, float imageWidth, float imageHeight, Rect area, Rect source, Vector2 anchor = default)
	{
		var quads = Quads(sprite, imageWidth, imageHeight, anchor);
		Assert.Single(quads);
		HasQuad(quads, area, source, imageWidth, imageHeight);
	}

	private static SpriteImageMode Bordered(float border, float maxCornerScale = 1, SliceScaleMode center = default, SliceScaleMode sides = default)
		=> SpriteImageMode.Sliced(new()
		{
			Border = BorderRect.All(border),
			MaxCornerScale = maxCornerScale,
			CenterScaleMode = center,
			SidesScaleMode = sides,
		});

	[Fact]
	public void NineSlices()
	{
		var quads = Quads(Drawn(100, 50, Bordered(10)), 30, 30);
		Assert.Equal(9, quads.Count);
		HasQuad(quads, R(-50, 15, -40, 25), R(0, 0, 10, 10), 30, 30);
		HasQuad(quads, R(40, 15, 50, 25), R(20, 0, 30, 10), 30, 30);
		HasQuad(quads, R(-50, -25, -40, -15), R(0, 20, 10, 30), 30, 30);
		HasQuad(quads, R(40, -25, 50, -15), R(20, 20, 30, 30), 30, 30);
		HasQuad(quads, R(-40, -15, 40, 15), R(10, 10, 20, 20), 30, 30);
		HasQuad(quads, R(-40, 15, 40, 25), R(10, 0, 20, 10), 30, 30);
		HasQuad(quads, R(-40, -25, 40, -15), R(10, 20, 20, 30), 30, 30);
		HasQuad(quads, R(-50, -15, -40, 15), R(0, 10, 10, 20), 30, 30);
		HasQuad(quads, R(40, -15, 50, 15), R(20, 10, 30, 20), 30, 30);
	}

	[Fact]
	public void EachSideHasItsBorder()
	{
		var slicer = new TextureSlicer { Border = new() { MinInset = new(1, 2), MaxInset = new(3, 4) } };
		var quads = Quads(Drawn(100, 50, SpriteImageMode.Sliced(slicer)), 30, 30);
		Assert.Equal(9, quads.Count);
		HasQuad(quads, R(-50, 23, -49, 25), R(0, 0, 1, 2), 30, 30);
		HasQuad(quads, R(47, -25, 50, -21), R(27, 26, 30, 30), 30, 30);
	}

	[Fact]
	public void SliceWithoutBorderIsNoQuad()
		=> Assert.Single(Quads(Drawn(100, 50, Bordered(0)), 30, 30));

	// 100x60 is 3.33 times as wide and 2 times as high as the image: corners grow twice at most.
	[Theory]
	[InlineData(1, 10)]
	[InlineData(1.5f, 15)]
	[InlineData(9, 20)]
	public void MaxCornerScaleClamps(float maxCornerScale, float corner)
	{
		var quads = Quads(Drawn(100, 60, Bordered(10, maxCornerScale)), 30, 30);
		HasQuad(quads, R(-50, 30 - corner, -50 + corner, 30), R(0, 0, 10, 10), 30, 30);
	}

	[Fact]
	public void CornersShrinkWithASmallSprite()
	{
		var quads = Quads(Drawn(15, 60, Bordered(10)), 30, 30);
		HasQuad(quads, R(-7.5f, 25, -2.5f, 30), R(0, 0, 10, 10), 30, 30);
	}

	[Theory]
	[InlineData(15)]
	[InlineData(40)]
	public void BorderTooLargeIsOnePlainQuad(float border)
		=> IsQuad(Drawn(100, 50, Bordered(border)), 30, 30, R(-50, -25, 50, 25), R(0, 0, 30, 30));

	[Fact]
	public void CenterTiles()
	{
		// The centre is 25x10, of a 10x10 part of the image.
		var quads = Quads(Drawn(45, 30, Bordered(10, center: SliceScaleMode.Tile(1))), 30, 30);
		Assert.Equal(8 + 3, quads.Count);
		HasQuad(quads, R(-12.5f, -5, -2.5f, 5), R(10, 10, 20, 20), 30, 30);
		HasQuad(quads, R(7.5f, -5, 12.5f, 5), R(10, 10, 15, 20), 30, 30);
	}

	[Fact]
	public void SidesTileAlongTheirLength()
	{
		var quads = Quads(Drawn(45, 40, Bordered(10, sides: SliceScaleMode.Tile(1))), 30, 30);
		Assert.Equal(4 + 1 + 2 * 3 + 2 * 2, quads.Count);
		HasQuad(quads, R(7.5f, 10, 12.5f, 20), R(10, 0, 15, 10), 30, 30);
		HasQuad(quads, R(12.5f, -10, 22.5f, 0), R(20, 10, 30, 20), 30, 30);
	}

	[Fact]
	public void SlicesFlipAsOnePicture()
	{
		var sprite = Drawn(100, 50, SpriteImageMode.Sliced(new() { Border = new() { MinInset = new(5, 6), MaxInset = new(10, 12) } }));
		sprite.FlipX = sprite.FlipY = true;
		var quads = Quads(sprite, 30, 30);
		Assert.Equal(9, quads.Count);
		// The image's top left corner, at the bottom right, turned over.
		HasQuad(quads, R(45, -25, 50, -19), R(5, 6, 0, 0), 30, 30);
	}

	[Fact]
	public void TilesCutTheLast()
	{
		var quads = Quads(Drawn(25, 10, SpriteImageMode.Tiled(true, true, 1)), 10, 10);
		Assert.Equal(3, quads.Count);
		HasQuad(quads, R(-12.5f, -5, -2.5f, 5), R(0, 0, 10, 10), 10, 10);
		HasQuad(quads, R(-2.5f, -5, 7.5f, 5), R(0, 0, 10, 10), 10, 10);
		HasQuad(quads, R(7.5f, -5, 12.5f, 5), R(0, 0, 5, 10), 10, 10);
	}

	[Fact]
	public void TilesStartAtTheTopLeft()
	{
		var quads = Quads(Drawn(10, 15, SpriteImageMode.Tiled(false, true, 1)), 10, 10);
		Assert.Equal(2, quads.Count);
		HasQuad(quads, R(-5, -2.5f, 5, 7.5f), R(0, 0, 10, 10), 10, 10);
		HasQuad(quads, R(-5, -7.5f, 5, -2.5f), R(0, 0, 10, 5), 10, 10);
	}

	[Fact]
	public void AnAxisThatDoesNotTileStretches()
	{
		var quads = Quads(Drawn(20, 50, SpriteImageMode.Tiled(true, false, 1)), 10, 10);
		Assert.Equal(2, quads.Count);
		HasQuad(quads, R(-10, -25, 0, 25), R(0, 0, 10, 10), 10, 10);
		IsQuad(Drawn(20, 50, SpriteImageMode.Tiled(false, false, 1)), 10, 10, R(-10, -25, 10, 25), R(0, 0, 10, 10));
	}

	[Fact]
	public void StretchValueScalesTheTile()
	{
		Assert.Equal(10, Quads(Drawn(25, 10, SpriteImageMode.Tiled(true, true, 0.5f)), 10, 10).Count);
		// A tile larger than the sprite is cut too, not squeezed.
		IsQuad(Drawn(5, 10, SpriteImageMode.Tiled(true, true, 1)), 10, 10, R(-2.5f, -5, 2.5f, 5), R(0, 0, 5, 10));
	}

	[Fact]
	public void TilesOfAPart()
	{
		var sprite = Drawn(15, 10, SpriteImageMode.Tiled(true, true, 1)) with { Rect = R(20, 10, 30, 20), FlipX = true };
		var quads = Quads(sprite, 40, 40);
		Assert.Equal(2, quads.Count);
		HasQuad(quads, R(-2.5f, -5, 7.5f, 5), R(30, 10, 20, 20), 40, 40);
		HasQuad(quads, R(-7.5f, -5, -2.5f, 5), R(25, 10, 20, 20), 40, 40);
	}

	// Tiles far under a pixel, or without end, must neither hang nor fill the memory.
	[Theory]
	[InlineData(1e6f, 0)]
	[InlineData(float.PositiveInfinity, 1)]
	[InlineData(100, float.NaN)]
	public void TooManyTilesAreOneQuad(float width, float stretch)
		=> Assert.Single(Quads(Drawn(width, 1000, SpriteImageMode.Tiled(true, true, stretch)), 10, 10));

	[Theory]
	[InlineData(SpriteScalingMode.FillCenter, -5, -5, 5, 5, 5, 0, 15, 10)]
	[InlineData(SpriteScalingMode.FillStart, -5, -5, 5, 5, 0, 0, 10, 10)]
	[InlineData(SpriteScalingMode.FillEnd, -5, -5, 5, 5, 10, 0, 20, 10)]
	[InlineData(SpriteScalingMode.FitCenter, -5, -2.5f, 5, 2.5f, 0, 0, 20, 10)]
	[InlineData(SpriteScalingMode.FitStart, -5, 0, 5, 5, 0, 0, 20, 10)]
	[InlineData(SpriteScalingMode.FitEnd, -5, -5, 5, 0, 0, 0, 20, 10)]
	public void WideImageScales(SpriteScalingMode mode, float left, float bottom, float right, float top, float u0, float v0, float u1, float v1)
		=> IsQuad(Drawn(10, 10, SpriteImageMode.Scale(mode)), 20, 10, R(left, bottom, right, top), R(u0, v0, u1, v1));

	[Theory]
	[InlineData(SpriteScalingMode.FillCenter, -5, -5, 5, 5, 0, 5, 10, 15)]
	[InlineData(SpriteScalingMode.FillStart, -5, -5, 5, 5, 0, 0, 10, 10)]
	[InlineData(SpriteScalingMode.FillEnd, -5, -5, 5, 5, 0, 10, 10, 20)]
	[InlineData(SpriteScalingMode.FitCenter, -2.5f, -5, 2.5f, 5, 0, 0, 10, 20)]
	[InlineData(SpriteScalingMode.FitStart, -5, -5, 0, 5, 0, 0, 10, 20)]
	[InlineData(SpriteScalingMode.FitEnd, 0, -5, 5, 5, 0, 0, 10, 20)]
	public void HighImageScales(SpriteScalingMode mode, float left, float bottom, float right, float top, float u0, float v0, float u1, float v1)
		=> IsQuad(Drawn(10, 10, SpriteImageMode.Scale(mode)), 10, 20, R(left, bottom, right, top), R(u0, v0, u1, v1));

	// A flip turns over what the mode shows, where it shows it.
	[Fact]
	public void FlipKeepsWhatScaleShows()
	{
		IsQuad(Drawn(10, 10, SpriteImageMode.Scale(SpriteScalingMode.FillStart)) with { FlipX = true }, 20, 10,
			R(-5, -5, 5, 5), R(10, 0, 0, 10));
		IsQuad(Drawn(10, 10, SpriteImageMode.Scale(SpriteScalingMode.FitStart)) with { FlipY = true }, 20, 10,
			R(-5, 0, 5, 5), R(0, 10, 20, 0));
	}

	// The whole size is anchored, not the part of it that the image fits.
	[Fact]
	public void FittedImageStaysInTheAnchoredSize()
		=> IsQuad(Drawn(10, 10, SpriteImageMode.Scale(SpriteScalingMode.FitStart)), 20, 10,
			R(0, -5, 10, 0), R(0, 0, 20, 10), Anchor.TopLeft.Value);

	[Fact]
	public void ModesNeedACustomSize()
	{
		var plain = R(-15, -15, 15, 15);
		foreach (var mode in new[] { Bordered(10, 0.5f), SpriteImageMode.Tiled(true, true, 0.5f), SpriteImageMode.Scale(SpriteScalingMode.FillEnd) })
			IsQuad(new Sprite { Image = SomeImage, ImageMode = mode }, 30, 30, plain, R(0, 0, 30, 30));
	}

	[Fact]
	public void AutoIsTheImage()
	{
		IsQuad(new Sprite { Image = SomeImage }, 20, 10, R(-10, -5, 10, 5), R(0, 0, 20, 10));
		IsQuad(Drawn(50, 60, SpriteImageMode.Auto), 20, 10, R(-25, -30, 25, 30), R(0, 0, 20, 10));
	}

	[Fact]
	public void FlipsSwapTheUv()
	{
		IsQuad(new Sprite { Image = SomeImage, FlipX = true }, 20, 10, R(-10, -5, 10, 5), R(20, 0, 0, 10));
		IsQuad(new Sprite { Image = SomeImage, FlipY = true }, 20, 10, R(-10, -5, 10, 5), R(0, 10, 20, 0));
	}

	[Fact]
	public void NegativeCustomSizeMirrors()
	{
		var sprite = Drawn(-20, 10, SpriteImageMode.Auto);
		IsQuad(sprite, 20, 10, R(-10, -5, 10, 5), R(20, 0, 0, 10));
		IsQuad(sprite with { FlipX = true }, 20, 10, R(-10, -5, 10, 5), R(0, 0, 20, 10));
		IsQuad(sprite, 20, 10, R(-20, 0, 0, 10), R(20, 0, 0, 10), Anchor.BottomLeft.Value);
	}

	[Theory]
	[InlineData(0, 10)]
	[InlineData(10, 0)]
	[InlineData(float.NaN, 10)]
	public void EmptyCustomSizeIsNoQuad(float width, float height)
		=> Assert.Empty(Quads(Drawn(width, height, SpriteImageMode.Auto), 20, 10));

	[Fact]
	public void AnchorsPlaceTheQuad()
	{
		(Anchor Anchor, float X, float Y)[] all =
		[
			(Anchor.BottomLeft, 0, 0), (Anchor.BottomCenter, -10, 0), (Anchor.BottomRight, -20, 0),
			(Anchor.CenterLeft, 0, -5), (Anchor.Center, -10, -5), (Anchor.CenterRight, -20, -5),
			(Anchor.TopLeft, 0, -10), (Anchor.TopCenter, -10, -10), (Anchor.TopRight, -20, -10),
		];
		foreach (var (anchor, x, y) in all)
			IsQuad(new Sprite { Image = SomeImage }, 20, 10, R(x, y, x + 20, y + 10), R(0, 0, 20, 10), anchor.Value);
	}

	[Fact]
	public void RectShowsPart()
	{
		var sprite = new Sprite { Image = SomeImage, Rect = R(5, 2, 15, 8) };
		IsQuad(sprite, 20, 10, R(-5, -3, 5, 3), R(5, 2, 15, 8));
		Assert.Equal(new Vector2(10, 6), SpriteSlices.Size(sprite, new Vector2(20, 10), _layouts));
		Assert.Empty(Quads(sprite with { Rect = new Rect() }, 20, 10));
	}

	[Fact]
	public void AtlasShowsItsTile()
	{
		var layout = _layouts.Add(TextureAtlasLayout.FromGrid(new(16, 8), 2, 2));
		var sprite = new Sprite { Image = SomeImage, Atlas = new TextureAtlas { Layout = layout, Index = 3 } };
		IsQuad(sprite, 32, 16, R(-8, -4, 8, 4), R(16, 8, 32, 16));
		Assert.Equal(new Vector2(16, 8), SpriteSlices.Size(sprite, new Vector2(32, 16), _layouts));

		// A Rect is a part of the tile.
		IsQuad(sprite with { Rect = R(1, 2, 5, 4) }, 32, 16, R(-2, -1, 2, 1), R(17, 10, 21, 12));
	}

	[Theory]
	[InlineData(4)]
	[InlineData(-1)]
	public void OutOfRangeAtlasIndexIsNothing(int index)
	{
		var layout = _layouts.Add(TextureAtlasLayout.FromGrid(new(16, 8), 2, 2));
		var sprite = new Sprite { Image = SomeImage, Atlas = new TextureAtlas { Layout = layout, Index = index } };
		Assert.Empty(Quads(sprite, 32, 16));
		Assert.Empty(Quads(sprite with { CustomSize = new(5, 5) }, 32, 16));
		Assert.Null(SpriteSlices.Size(sprite, new Vector2(32, 16), _layouts));
	}

	[Fact]
	public void RemovedLayoutIsNothing()
	{
		var layout = _layouts.Add(TextureAtlasLayout.FromGrid(new(16, 8), 2, 2));
		_layouts.Remove(layout);
		Assert.Empty(Quads(new Sprite { Image = SomeImage, Atlas = new TextureAtlas { Layout = layout } }, 32, 16));
	}

	[Fact]
	public void ColourOnlyIsOneQuad()
	{
		var sprite = Sprite.FromColor(Color.Red, new(30, 20)) with { ImageMode = SpriteImageMode.Tiled(true, true, 1), Rect = R(0, 0, 5, 5) };
		SpriteSlices.AppendQuads(sprite, default, null, _layouts, _quads);
		Assert.Equal(R(-15, -10, 15, 10), Assert.Single(_quads).Area);
		Assert.Equal(new Vector2(30, 20), SpriteSlices.Size(sprite, null, _layouts));
	}

	[Fact]
	public void WithoutAnImageThereIsNoSize()
	{
		foreach (var sprite in new[] { new Sprite(), new Sprite { Rect = R(0, 0, 5, 5) }, new Sprite { Image = SomeImage }, new Sprite { Image = SomeImage, Rect = R(0, 0, 5, 5) } })
		{
			SpriteSlices.AppendQuads(sprite, default, null, _layouts, _quads);
			Assert.Empty(_quads);
			Assert.Null(SpriteSlices.Size(sprite, null, _layouts));
		}

		// It keeps its place, and shows nothing, until the image is there.
		var sized = Drawn(5, 5, SpriteImageMode.Auto);
		SpriteSlices.AppendQuads(sized, default, null, _layouts, _quads);
		Assert.Empty(_quads);
		Assert.Equal(new Vector2(5), SpriteSlices.Size(sized, null, _layouts));
	}

	[Fact]
	public void QuadsAreAppendedWithoutAllocation()
	{
		var layout = _layouts.Add(TextureAtlasLayout.FromGrid(new(10, 10), 2, 2));
		Sprite[] sprites =
		[
			new() { Image = SomeImage, Atlas = new TextureAtlas { Layout = layout, Index = 1 } },
			Drawn(100, 50, Bordered(5, center: SliceScaleMode.Tile(1), sides: SliceScaleMode.Tile(1))),
			Drawn(100, 50, SpriteImageMode.Tiled(true, true, 1)),
			Drawn(100, 50, SpriteImageMode.Scale(SpriteScalingMode.FitEnd)),
		];
		void Append()
		{
			_quads.Clear();
			foreach (ref readonly var sprite in sprites.AsSpan())
				SpriteSlices.AppendQuads(sprite, default, new Vector2(20, 20), _layouts, _quads);
		}

		Append();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			Append();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		// 1, then 4 corners, 9 x 4 in the centre, 2 x 9 and 2 x 4 along the sides, then 5 x 3, then 1.
		Assert.Equal(1 + 4 + 36 + 18 + 8 + 15 + 1, _quads.Count);
	}
}
