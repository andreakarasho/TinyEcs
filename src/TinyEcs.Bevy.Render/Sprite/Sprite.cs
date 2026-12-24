using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: a picture, or a coloured rectangle when it has no <see cref="Image"/>. It gets a
/// <see cref="Transform"/>, a <see cref="Visibility"/>, an <see cref="Anchor"/> and <see cref="Bounds2d"/>
/// too. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c> is needed.
/// </summary>
public struct Sprite
{
	/// <summary>The picture. Nothing is drawn while it names an image that is not there.</summary>
	public Handle<Image> Image;
	/// <summary>Multiplies the picture's colours.</summary>
	public Color Color;
	/// <summary>Mirrors the picture left to right.</summary>
	public bool FlipX;
	/// <summary>Mirrors the picture top to bottom.</summary>
	public bool FlipY;
	/// <summary>The size in world units; null takes that of the part of the image shown. A negative side mirrors.</summary>
	public Vector2? CustomSize;
	/// <summary>The part of the image shown, in pixels from its top left, or from that of the <see cref="Atlas"/> tile.</summary>
	public Rect? Rect;
	/// <summary>The tile of the image shown. Nothing is drawn when it does not exist.</summary>
	public TextureAtlas? Atlas;
	/// <summary>How the picture fills the <see cref="CustomSize"/>; without one it has no effect.</summary>
	public SpriteImageMode ImageMode;
	/// <summary>What alpha does.</summary>
	public SpriteAlphaMode AlphaMode;

	/// <summary>White, so the picture as it is. <c>default(Sprite)</c> is transparent instead.</summary>
	public Sprite() => Color = Color.White;

	/// <summary>A rectangle of one colour.</summary>
	public static Sprite FromColor(Color color, Vector2 size) => new() { Color = color, CustomSize = size };
}

/// <summary>
/// Component: the point of a <see cref="Sprite"/> or <see cref="Text2d"/> that is at its <see cref="Transform"/>, in sizes of it from its
/// centre, Y up. The default is <see cref="Center"/>.
/// </summary>
public record struct Anchor
{
	/// <summary>The point; (-0.5, -0.5) is the bottom left and (0.5, 0.5) the top right.</summary>
	public Vector2 Value;

	/// <summary>The bottom left corner.</summary>
	public static Anchor BottomLeft => new() { Value = new(-0.5f, -0.5f) };
	/// <summary>The middle of the bottom edge.</summary>
	public static Anchor BottomCenter => new() { Value = new(0, -0.5f) };
	/// <summary>The bottom right corner.</summary>
	public static Anchor BottomRight => new() { Value = new(0.5f, -0.5f) };
	/// <summary>The middle of the left edge.</summary>
	public static Anchor CenterLeft => new() { Value = new(-0.5f, 0) };
	/// <summary>The centre.</summary>
	public static Anchor Center => default;
	/// <summary>The middle of the right edge.</summary>
	public static Anchor CenterRight => new() { Value = new(0.5f, 0) };
	/// <summary>The top left corner.</summary>
	public static Anchor TopLeft => new() { Value = new(-0.5f, 0.5f) };
	/// <summary>The middle of the top edge.</summary>
	public static Anchor TopCenter => new() { Value = new(0, 0.5f) };
	/// <summary>The top right corner.</summary>
	public static Anchor TopRight => new() { Value = new(0.5f, 0.5f) };
}

/// <summary>What the alpha of a <see cref="Sprite"/> does. The default is <see cref="Blend"/>.</summary>
public struct SpriteAlphaMode
{
	internal enum Kind : byte { Blend, Opaque, Mask }

	internal Kind Mode;
	internal float Threshold;

	/// <summary>Mixes with what is behind.</summary>
	public static SpriteAlphaMode Blend => default;

	/// <summary>Ignored: every pixel is opaque.</summary>
	public static SpriteAlphaMode Opaque => new() { Mode = Kind.Opaque };

	/// <summary>Pixels with an alpha of at least <paramref name="threshold"/> are opaque, the others are not drawn.</summary>
	public static SpriteAlphaMode Mask(float threshold) => new() { Mode = Kind.Mask, Threshold = threshold };
}

/// <summary>How the image of a <see cref="Sprite"/> fills its <see cref="Sprite.CustomSize"/>. The default is <see cref="Auto"/>.</summary>
public struct SpriteImageMode
{
	internal enum Kind : byte { Auto, Scale, Sliced, Tiled }

	internal Kind Mode;
	internal SpriteScalingMode Scaling;
	internal TextureSlicer Slicer;
	internal bool TileX, TileY;
	internal float StretchValue;

	/// <summary>Stretched to it.</summary>
	public static SpriteImageMode Auto => default;

	/// <summary>Scaled by the same amount on both axes.</summary>
	public static SpriteImageMode Scale(SpriteScalingMode mode) => new() { Mode = Kind.Scale, Scaling = mode };

	/// <summary>Cut in nine, so that the corners keep their proportions.</summary>
	public static SpriteImageMode Sliced(TextureSlicer slicer) => new() { Mode = Kind.Sliced, Slicer = slicer };

	/// <summary>Repeated from the top left, the last tile cut; stretched along an axis that does not tile.</summary>
	/// <param name="tileX">Whether it repeats from left to right.</param>
	/// <param name="tileY">Whether it repeats from top to bottom.</param>
	/// <param name="stretchValue">The size of a tile, in sizes of the image; at least 0.001.</param>
	public static SpriteImageMode Tiled(bool tileX, bool tileY, float stretchValue)
		=> new() { Mode = Kind.Tiled, TileX = tileX, TileY = tileY, StretchValue = MathF.Max(stretchValue, 0.001f) };
}

/// <summary>How <see cref="SpriteImageMode.Scale"/> fills a size of other proportions than the image.</summary>
public enum SpriteScalingMode
{
	/// <summary>Covers the size and shows the middle of the image.</summary>
	FillCenter,
	/// <summary>Covers the size and shows the left or top of the image.</summary>
	FillStart,
	/// <summary>Covers the size and shows the right or bottom of the image.</summary>
	FillEnd,
	/// <summary>Shows the whole image, in the middle.</summary>
	FitCenter,
	/// <summary>Shows the whole image, at the left or top.</summary>
	FitStart,
	/// <summary>Shows the whole image, at the right or bottom.</summary>
	FitEnd,
}

/// <summary>Cuts an image in nine: corners, sides and centre.</summary>
public struct TextureSlicer
{
	/// <summary>Where the cuts are. When they leave no centre, the image is not cut.</summary>
	public BorderRect Border;
	/// <summary>How the centre fills its area.</summary>
	public SliceScaleMode CenterScaleMode;
	/// <summary>How the sides fill their length.</summary>
	public SliceScaleMode SidesScaleMode;
	/// <summary>How many times their size in the image the corners may grow; 1 by default.</summary>
	public float MaxCornerScale;

	/// <summary>No border, all stretched, and corners that do not grow.</summary>
	public TextureSlicer() => MaxCornerScale = 1;
}

/// <summary>Distances from the edges of an image, in pixels.</summary>
public struct BorderRect
{
	/// <summary>From the left and from the top.</summary>
	public Vector2 MinInset;
	/// <summary>From the right and from the bottom.</summary>
	public Vector2 MaxInset;

	/// <summary>The same from every edge.</summary>
	public static BorderRect All(float inset) => Axes(inset, inset);

	/// <summary>One from the left and right, one from the top and bottom.</summary>
	public static BorderRect Axes(float horizontal, float vertical)
		=> new() { MinInset = new(horizontal, vertical), MaxInset = new(horizontal, vertical) };
}

/// <summary>How a slice fills its area. The default is <see cref="Stretch"/>.</summary>
public struct SliceScaleMode
{
	/// <summary>0 when it stretches.</summary>
	internal float TileStretch;

	/// <summary>Stretched to it.</summary>
	public static SliceScaleMode Stretch => default;

	/// <summary>Repeated, each tile <paramref name="stretchValue"/> times its size in the image; at least 0.001.</summary>
	public static SliceScaleMode Tile(float stretchValue) => new() { TileStretch = MathF.Max(stretchValue, 0.001f) };
}
