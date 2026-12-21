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
}

/// <summary>Where a <see cref="Sprite"/> is in its own space, and what part of its image is where.</summary>
internal static class SpriteSlices
{
	// shortcut: a picture of more tiles is drawn as one stretched quad, repeat it in the shader when one needs more
	private const int MaxTiles = 1 << 18;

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
		if (size is not { X: > 0, Y: > 0 })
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
		return source.Size is { X: > 0, Y: > 0 };
	}

	// Works in boxes from the sprite's top left, Y down as in the image, before any flip.
	private readonly struct Builder(List<SpriteQuad> quads, Vector2 topLeft, Vector2 size, Vector2 pixels, bool flipX, bool flipY)
	{
		public void Add(Rect box, Rect source)
		{
			if (box.Size is not { X: > 0, Y: > 0 })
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
			});
		}

		public void Tile(Rect box, Rect source, bool tileX, bool tileY, float stretch)
		{
			var area = box.Size;
			var tile = source.Size * stretch;
			if (!tileX)
				tile.X = area.X;
			if (!tileY)
				tile.Y = area.Y;

			var columns = MathF.Ceiling(area.X / tile.X);
			var rows = MathF.Ceiling(area.Y / tile.Y);
			// Negated, so that a size that is not a number ends here too.
			if (!(columns * rows <= MaxTiles))
			{
				Add(box, source);
				return;
			}

			for (var row = 0; row < rows; row++)
			for (var column = 0; column < columns; column++)
			{
				var min = box.Min + tile * new Vector2(column, row);
				var shown = Vector2.Min(tile, box.Max - min);
				Add(new() { Min = min, Max = min + shown }, new() { Min = source.Min, Max = source.Min + source.Size * shown / tile });
			}
		}

		public void Slice(Rect source, in TextureSlicer slicer)
		{
			var border = slicer.Border;
			var centre = source.Size - border.MinInset - border.MaxInset;
			if (centre is not { X: > 0, Y: > 0 })
			{
				Add(new() { Max = size }, source);
				return;
			}

			var growth = size / source.Size;
			var cornerScale = MathF.Min(MathF.Min(growth.X, growth.Y), slicer.MaxCornerScale);
			ReadOnlySpan<Vector2> boxCuts = [Vector2.Zero, border.MinInset * cornerScale, size - border.MaxInset * cornerScale, size];
			ReadOnlySpan<Vector2> sourceCuts = [source.Min, source.Min + border.MinInset, source.Max - border.MaxInset, source.Max];
			for (var y = 0; y < 3; y++)
			for (var x = 0; x < 3; x++)
			{
				var box = Cell(boxCuts, x, y);
				var part = Cell(sourceCuts, x, y);
				var scaleMode = x == 1 && y == 1 ? slicer.CenterScaleMode : slicer.SidesScaleMode;
				if (scaleMode.TileStretch == 0)
					Add(box, part);
				else
					Tile(box, part, x == 1, y == 1, scaleMode.TileStretch);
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
