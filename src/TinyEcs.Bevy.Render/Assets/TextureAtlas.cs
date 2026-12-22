using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>Rectangles of an image, in pixels from its top left.</summary>
public sealed class TextureAtlasLayout
{
	/// <summary>One rectangle per texture of the atlas.</summary>
	public List<Rect> Textures = [];

	/// <summary>A grid of equal tiles, row by row.</summary>
	public static TextureAtlasLayout FromGrid(Vector2 tile, int columns, int rows, Vector2 padding = default, Vector2 offset = default)
	{
		var layout = new TextureAtlasLayout();
		for (var y = 0; y < rows; y++)
		for (var x = 0; x < columns; x++)
		{
			var min = offset + (tile + padding) * new Vector2(x, y);
			layout.Textures.Add(new() { Min = min, Max = min + tile });
		}
		return layout;
	}
}

/// <summary>Picks one rectangle of a <see cref="TextureAtlasLayout"/>.</summary>
public struct TextureAtlas
{
	/// <summary>The layout.</summary>
	public Handle<TextureAtlasLayout> Layout;
	/// <summary>Index into <see cref="TextureAtlasLayout.Textures"/>.</summary>
	public int Index;
}
