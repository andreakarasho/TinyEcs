namespace TinyEcs.Bevy.Render;

/// <summary>Component: the material a <see cref="Mesh2d"/> is drawn with. One that was removed draws nothing.</summary>
public struct MeshMaterial2d<T> where T : struct
{
	/// <summary>The material.</summary>
	public Handle<T> Material;
}

/// <summary>What a 2D material does with alpha. The default is <see cref="Opaque"/>.</summary>
public struct AlphaMode2d
{
	internal enum Mode : byte { Opaque, Mask, Blend }

	internal Mode Kind;
	internal float Threshold;

	/// <summary>Alpha is ignored: every pixel covers what is behind it.</summary>
	public static AlphaMode2d Opaque => default;

	/// <summary>A pixel is opaque when its alpha is at least the threshold, and not drawn otherwise.</summary>
	public static AlphaMode2d Mask(float threshold) => new() { Kind = Mode.Mask, Threshold = threshold };

	/// <summary>Mixed with what is behind it by its alpha.</summary>
	public static AlphaMode2d Blend => new() { Kind = Mode.Blend };
}
