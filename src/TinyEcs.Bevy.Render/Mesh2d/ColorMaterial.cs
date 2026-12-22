namespace TinyEcs.Bevy.Render;

/// <summary>The built-in 2D material: a colour times an image times the colours of the mesh.</summary>
public struct ColorMaterial : IMaterial2d<ColorMaterial>
{
	/// <summary>Multiplies the image.</summary>
	public Color Color;
	/// <summary>Laid over the mesh by its UVs; null for the colour alone. While it is missing, nothing is drawn.</summary>
	public Handle<Image>? Texture;

	/// <summary>What stands in for no <see cref="Texture"/>. Only set in the render app.</summary>
	internal Handle<Image> White;

	/// <summary>Opaque white.</summary>
	public ColorMaterial() => Color = Color.White;

	/// <inheritdoc/>
	public AlphaMode2d AlphaMode { readonly get; set; }

	/// <inheritdoc/>
	public readonly void Bind(ref BindGroupBuilder builder)
	{
		var texture = Texture ?? White;
		builder.Uniform(0, Color.ToLinear());
		builder.Texture(1, texture);
		builder.Sampler(2, texture);
	}
}
