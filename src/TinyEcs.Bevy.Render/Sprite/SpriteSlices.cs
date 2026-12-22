using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>One quad of a sprite.</summary>
internal struct SpriteQuad
{
	/// <summary>In the sprite's own space, Y up.</summary>
	public Rect Area;
	/// <summary>
	/// Texture coordinates, Y down: <c>Min</c> at the top left of <see cref="Area"/>, <c>Max</c> at its
	/// bottom right. In a mirrored quad <c>Min</c> is the larger one.
	/// </summary>
	public Rect Uv;
	/// <summary>
	/// How many times <see cref="Uv"/> repeats across and down, from the corner that has its smaller coordinates;
	/// the last is cut. 0 on an axis that does not repeat, but stretches.
	/// </summary>
	public Vector2 Tiles;
	/// <summary>The ends of its tiles past which another quad goes on with the image.</summary>
	public SpriteFlags GoesOn;
}

/// <summary>Where a <see cref="Sprite"/> is in its own space, and what part of its image is where.</summary>
internal static class SpriteSlices
{
	/// <summary>The size of a sprite's image; null when it has none, or one that is not there.</summary>
	public static Vector2? ImageSize(in Sprite sprite, Assets<Image> images)
		=> images.TryGet(sprite.Image, out var image) ? new Vector2(image.Width, image.Height) : null;

	/// <summary>The size of a sprite, negative where it mirrors; null when it has none.</summary>
	/// <param name="sprite">The sprite.</param>
	/// <param name="imageSize">Its <see cref="ImageSize"/>.</param>
	/// <param name="layouts">For its atlas.</param>
	public static Vector2? Size(in Sprite sprite, Vector2? imageSize, Assets<TextureAtlasLayout> layouts)
		=> sprite.CustomSize ?? (TrySource(sprite, imageSize, layouts, out var source) ? source.Size : null);

	/// <summary>The rectangle a sprite of a size fills.</summary>
	public static Bounds2d Bounds(Vector2 size, Vector2 anchor)
	{
		var center = -anchor * size;
		var half = Vector2.Abs(size) / 2;
		return new() { Min = center - half, Max = center + half };
	}

	/// <summary>Appends what a sprite draws; nothing when its image or its atlas tile is not there.</summary>
	/// <param name="sprite">The sprite.</param>
	/// <param name="anchor">Its <see cref="Anchor.Value"/>.</param>
	/// <param name="imageSize">Its <see cref="ImageSize"/>.</param>
	/// <param name="layouts">For its atlas.</param>
	/// <param name="quads">Where they go. They do not overlap.</param>
	public static void AppendQuads(in Sprite sprite, Vector2 anchor, Vector2? imageSize, Assets<TextureAtlasLayout> layouts, List<SpriteQuad> quads)
	{
		var mode = sprite.CustomSize is null ? default : sprite.ImageMode;
		Rect source;
		if (sprite.Image == default)
		{
			// A colour: any texel of a white image will do.
			imageSize = Vector2.One;
			source = new() { Max = Vector2.One };
			mode = default;
			if (sprite.CustomSize is null)
				return;
		}
		else if (!TrySource(sprite, imageSize, layouts, out source))
			return;

		var signedSize = sprite.CustomSize ?? source.Size;
		var size = Vector2.Abs(signedSize);
		if (!IsArea(size))
			return;

		var bounds = Bounds(signedSize, anchor);
		var builder = new Builder(quads, new(bounds.Min.X, bounds.Max.Y), size, imageSize!.Value,
			sprite.FlipX != signedSize.X < 0, sprite.FlipY != signedSize.Y < 0);
		var whole = new Rect { Max = size };
		switch (mode.Mode)
		{
			case SpriteImageMode.Kind.Scale:
				builder.Scale(source, mode.Scaling);
				break;
			case SpriteImageMode.Kind.Sliced:
				builder.Slice(source, mode.Slicer);
				break;
			case SpriteImageMode.Kind.Tiled:
				builder.Tile(whole, source, mode.TileX, mode.TileY, mode.StretchValue);
				break;
			default:
				builder.Add(whole, source);
				break;
		}
	}

	// The pixels of the image that are shown; false when there are none.
	private static bool TrySource(in Sprite sprite, Vector2? imageSize, Assets<TextureAtlasLayout> layouts, out Rect source)
	{
		source = default;
		if (imageSize is not { } whole)
			return false;

		source.Max = whole;
		if (sprite.Atlas is { } atlas)
		{
			if (!layouts.TryGet(atlas.Layout, out var layout) || (uint)atlas.Index >= (uint)layout.Textures.Count)
				return false;
			source = layout.Textures[atlas.Index];
		}
		if (sprite.Rect is { } rect)
			source = new() { Min = source.Min + rect.Min, Max = source.Min + rect.Max };
		return IsArea(source.Size);
	}

	// False for NaN and infinity too.
	private static bool IsArea(Vector2 size) => size is { X: > 0 and < float.PositiveInfinity, Y: > 0 and < float.PositiveInfinity };

	// Works in boxes from the sprite's top left, Y down as in the image, before any flip.
	private readonly struct Builder(List<SpriteQuad> quads, Vector2 topLeft, Vector2 size, Vector2 pixels, bool flipX, bool flipY)
	{
		public void Add(Rect box, Rect source, Vector2 tiles = default, SpriteFlags goesOn = default)
		{
			if (!IsArea(box.Size))
				return;

			var uv = new Rect { Min = source.Min / pixels, Max = source.Max / pixels };
			if (flipX)
			{
				(box.Min.X, box.Max.X) = (size.X - box.Max.X, size.X - box.Min.X);
				(uv.Min.X, uv.Max.X) = (uv.Max.X, uv.Min.X);
			}
			if (flipY)
			{
				(box.Min.Y, box.Max.Y) = (size.Y - box.Max.Y, size.Y - box.Min.Y);
				(uv.Min.Y, uv.Max.Y) = (uv.Max.Y, uv.Min.Y);
			}

			quads.Add(new()
			{
				Area = new()
				{
					Min = new(topLeft.X + box.Min.X, topLeft.Y - box.Max.Y),
					Max = new(topLeft.X + box.Max.X, topLeft.Y - box.Min.Y),
				},
				Uv = uv,
				Tiles = tiles,
				GoesOn = goesOn,
			});
		}

		public void Tile(Rect box, Rect source, bool tileX, bool tileY, float stretch, SpriteFlags goesOn = default)
		{
			var tiles = box.Size / (source.Size * stretch);
			Add(box, source, new(tileX ? Countable(tiles.X) : 0, tileY ? Countable(tiles.Y) : 0), goesOn);
		}

		// 0 for what the shader cannot repeat by: then it stretches.
		private static float Countable(float tiles)
		{
			if (!(tiles > 0 && float.IsFinite(tiles)))
				return 0;
			// Rounding can put it a hair above a whole number: the last tile would be one that nobody sees, and the one before it no longer the end.
			var whole = MathF.Max(MathF.Round(tiles), 1);
			return MathF.Abs(tiles - whole) < 1e-4f + whole * 1e-6f ? whole : tiles;
		}

		public void Slice(Rect source, in TextureSlicer slicer)
		{
			// A negative one would draw outside of the size.
			var minInset = Vector2.Max(slicer.Border.MinInset, Vector2.Zero);
			var maxInset = Vector2.Max(slicer.Border.MaxInset, Vector2.Zero);
			if (!IsArea(source.Size - minInset - maxInset))
			{
				Add(new() { Max = size }, source);
				return;
			}

			var growth = size / source.Size;
			var cornerScale = MathF.Min(MathF.Min(growth.X, growth.Y), MathF.Max(slicer.MaxCornerScale, 0));
			ReadOnlySpan<Vector2> boxCuts = [Vector2.Zero, minInset * cornerScale, size - maxInset * cornerScale, size];
			ReadOnlySpan<Vector2> sourceCuts = [source.Min, source.Min + minInset, source.Max - maxInset, source.Max];
			// Only where a border is drawn: one without a size is not.
			var goesOn = (boxCuts[1].X > 0 ? SpriteFlags.GoesOnLeft : 0) | (boxCuts[1].Y > 0 ? SpriteFlags.GoesOnTop : 0)
				| (boxCuts[2].X < size.X ? SpriteFlags.GoesOnRight : 0) | (boxCuts[2].Y < size.Y ? SpriteFlags.GoesOnBottom : 0);
			for (var y = 0; y < 3; y++)
			for (var x = 0; x < 3; x++)
			{
				var box = Cell(boxCuts, x, y);
				var part = Cell(sourceCuts, x, y);
				var scaleMode = x == 1 && y == 1 ? slicer.CenterScaleMode : slicer.SidesScaleMode;
				if (scaleMode.TileStretch == 0)
					Add(box, part);
				else
					Tile(box, part, x == 1, y == 1, scaleMode.TileStretch, goesOn);
			}
		}

		private static Rect Cell(ReadOnlySpan<Vector2> cuts, int x, int y)
			=> new() { Min = new(cuts[x].X, cuts[y].Y), Max = new(cuts[x + 1].X, cuts[y + 1].Y) };

		public void Scale(Rect source, SpriteScalingMode mode)
		{
			var align = new Vector2(mode switch
			{
				SpriteScalingMode.FillStart or SpriteScalingMode.FitStart => 0,
				SpriteScalingMode.FillEnd or SpriteScalingMode.FitEnd => 1,
				_ => 0.5f,
			});
			var growth = size / source.Size;
			if (mode is SpriteScalingMode.FillCenter or SpriteScalingMode.FillStart or SpriteScalingMode.FillEnd)
			{
				var shown = size / MathF.Max(growth.X, growth.Y);
				var min = source.Min + (source.Size - shown) * align;
				Add(new() { Max = size }, new() { Min = min, Max = min + shown });
			}
			else
			{
				var drawn = source.Size * MathF.Min(growth.X, growth.Y);
				// Add mirrors the place too, but a flip only turns the picture over where it is.
				if (flipX)
					align.X = 1 - align.X;
				if (flipY)
					align.Y = 1 - align.Y;
				var min = (size - drawn) * align;
				Add(new() { Min = min, Max = min + drawn }, source);
			}
		}
	}
}
