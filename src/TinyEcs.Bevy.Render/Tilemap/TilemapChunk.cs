using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: a grid of tiles that is drawn as one thing, a part of a map or all of a small one. Its <see cref="TilemapChunkTileData"/> says which tile is where. It gets a <see cref="Transform"/>,
/// whose place is the middle of the grid, a <see cref="Visibility"/> and <see cref="Bounds2d"/> too: a chunk out of view is not drawn. Write it in place through a query's
/// <c>.Ref</c>: no <c>SetChanged</c> is needed. Not for an entity with a <see cref="Sprite"/>, a <see cref="Mesh2d"/> or a <see cref="Text2d"/>: those have bounds of their own.
/// </summary>
public struct TilemapChunk
{
	/// <summary>Columns and rows of tiles.</summary>
	public Vector2Int ChunkSize;
	/// <summary>The size of a tile in world units, whatever that of its picture is.</summary>
	public Vector2 TileDisplaySize;
	/// <summary>The pictures of the tiles: an image with <see cref="Image.ArrayLayers"/>, as <see cref="Image.GridToArray"/> makes it. Nothing is drawn while it is not there.</summary>
	public Handle<Image> Tileset;
	/// <summary>What alpha does. The default is <see cref="AlphaMode2d.Opaque"/>, where a pixel without any alpha still shows what is behind the chunk.</summary>
	public AlphaMode2d AlphaMode;

	/// <summary>Where a tile is, seen from the chunk: a transform for a child of it that is to lie on the tile.</summary>
	/// <param name="position">Column and row, from the bottom left.</param>
	public readonly Transform CalculateTileTransform(Vector2Int position)
		=> Transform.FromXY((position.X + 0.5f - ChunkSize.X / 2f) * TileDisplaySize.X, (position.Y + 0.5f - ChunkSize.Y / 2f) * TileDisplaySize.Y);

	/// <summary>The other way round: which tile is at a point. False outside of the chunk.</summary>
	/// <param name="point">In the space of the chunk.</param>
	/// <param name="position">Column and row, from the bottom left.</param>
	public readonly bool TryGetTilePos(Vector2 point, out Vector2Int position)
	{
		var at = Place(point);
		var isIn = at.X >= 0 && at.Y >= 0 && at.X < ChunkSize.X && at.Y < ChunkSize.Y;
		position = isIn ? new((int)at.X, (int)at.Y) : default;
		return isIn;
	}

	/// <summary>In tiles from the bottom left.</summary>
	internal readonly Vector2 Place(Vector2 point) => point / TileDisplaySize + Size / 2;

	internal readonly Vector2 Size => new(ChunkSize.X, ChunkSize.Y);
}

/// <summary>
/// Component: the tiles of a <see cref="TilemapChunk"/>, row by row from the bottom, each from the left: that of a column and a row is at <c>row * ChunkSize.X + column</c>. Write them in place, without
/// <c>SetChanged</c>: only those that changed are sent to the GPU. Another number of tiles than the chunk has is reported, and nothing is drawn.
/// </summary>
public struct TilemapChunkTileData
{
	/// <summary>The tiles; <c>default</c> is an empty place. Null draws nothing.</summary>
	public TileData[] Tiles;

	/// <summary>Copies tiles whose rows go from the top, as they are written in code and in the files of most editors.</summary>
	/// <exception cref="ArgumentException">There are not as many as the chunk has.</exception>
	public static TilemapChunkTileData FromYDownTiles(Vector2Int chunkSize, ReadOnlySpan<TileData> tiles)
	{
		if (chunkSize.X < 0 || chunkSize.Y < 0 || tiles.Length != (long)chunkSize.X * chunkSize.Y)
			throw new ArgumentException($"A chunk of {chunkSize.X}x{chunkSize.Y} tiles cannot have {tiles.Length}.", nameof(tiles));
		var turned = new TileData[tiles.Length];
		for (var y = 0; y < chunkSize.Y; y++)
			tiles.Slice(y * chunkSize.X, chunkSize.X).CopyTo(turned.AsSpan((chunkSize.Y - 1 - y) * chunkSize.X));
		return new() { Tiles = turned };
	}

	/// <summary>The tile of a column and a row, from the bottom left; <c>default</c> outside of the map.</summary>
	/// <param name="tilemapSize">The <see cref="TilemapChunk.ChunkSize"/>.</param>
	/// <param name="position">Column and row.</param>
	public readonly TileData TileDataFromTilePos(Vector2Int tilemapSize, Vector2Int position)
		=> RectInt.FromSize(default, tilemapSize).Contains(position) && position.Y * tilemapSize.X + position.X is var i && i < Tiles?.Length ? Tiles[i] : default;
}

/// <summary>One tile of a <see cref="TilemapChunkTileData"/>. <c>default</c> is none, the same as one that is not <see cref="Visible"/>.</summary>
// As the shader reads it: 8 bytes, compared and sent as they are.
[StructLayout(LayoutKind.Sequential)]
public record struct TileData
{
	/// <summary>Its layer in the <see cref="TilemapChunk.Tileset"/>. One that is not there is not drawn.</summary>
	public ushort TilesetIndex;
	private byte _r, _g, _b, _a;
	/// <summary>How its picture is turned.</summary>
	public TileOrientation Orientation;
	/// <summary>Whether it is drawn.</summary>
	public bool Visible;

	/// <summary>Multiplies the picture. Kept in 8 bits for each channel, so nothing is above 1.</summary>
	public Color Color
	{
		readonly get => Color.Srgb(_r / 255f, _g / 255f, _b / 255f, _a / 255f);
		set => (_r, _g, _b, _a) = (Byte(value.R), Byte(value.G), Byte(value.B), Byte(value.A));
	}

	/// <summary>The first tile of the set, as it is.</summary>
	public TileData() : this(0) { }

	/// <summary>A tile of the set, as it is: white and visible.</summary>
	public TileData(ushort tilesetIndex)
	{
		TilesetIndex = tilesetIndex;
		_r = _g = _b = _a = 255;
		Visible = true;
	}

	private static byte Byte(float channel) => (byte)MathF.Round(Math.Clamp(channel, 0, 1) * 255);
}

/// <summary>How the picture of a tile is turned: first mirrored from left to right, if at all, then turned counter-clockwise by so many degrees.</summary>
// Bits: 4 mirrors along x, 2 along y, 1 changes the two.
public enum TileOrientation : byte
{
	/// <summary>As it is.</summary>
	Default = 0,
	/// <summary>Mirrored, and turned by 90.</summary>
	MirrorHRotate90 = 1,
	/// <summary>Mirrored, and turned by 180: upside down.</summary>
	MirrorHRotate180 = 2,
	/// <summary>Turned by 90.</summary>
	Rotate90 = 3,
	/// <summary>Mirrored from left to right.</summary>
	MirrorH = 4,
	/// <summary>Turned by 270.</summary>
	Rotate270 = 5,
	/// <summary>Turned by 180.</summary>
	Rotate180 = 6,
	/// <summary>Mirrored, and turned by 270.</summary>
	MirrorHRotate270 = 7,
}

internal static class TileOrientationExtensions
{
	/// <summary>The place of the picture that is seen at a place of the tile, both from the middle, Y down. As <c>turned</c> in <see cref="TilemapShader"/>.</summary>
	public static Vector2 Turned(this TileOrientation orientation, Vector2 at)
	{
		if (((int)orientation & 4) != 0)
			at.X = -at.X;
		if (((int)orientation & 2) != 0)
			at.Y = -at.Y;
		return ((int)orientation & 1) != 0 ? new(at.Y, at.X) : at;
	}
}
