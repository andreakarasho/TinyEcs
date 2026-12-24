using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

public sealed partial class Image
{
	/// <summary>The largest value of <see cref="ImageFormat.Rgba16Float"/>.</summary>
	private const float MostLight = 65504;

	/// <summary>Six faces with longer sides do not fit into one array.</summary>
	private const int LargestCube = 6688;

	/// <summary>
	/// A cube of <see cref="ImageFormat.Rgba16Float"/> from a picture of all directions: twice as wide as high, with -Z of the world in its middle,
	/// +X to the right of it and +Y at the top. It runs on the CPU, on all its cores: make it while loading.
	/// </summary>
	/// <param name="size">Pixels along a side of a face; null for a quarter of the width, rounded down to a power of two, and at most 1024.</param>
	/// <exception cref="InvalidOperationException">It is not twice as wide as high, has no pixels or too few, is <see cref="ImageFormat.R8Unorm"/>, a cube, or a render target.</exception>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is below 1, or above 6688: six larger faces do not fit into one array.</exception>
	public Image PanoramaToCube(int? size = null)
	{
		if (IsCube || IsRenderTarget || ArrayLayers is not null || Data is null || Format == ImageFormat.R8Unorm || Width <= 0 || Width != Height * 2L)
			throw new InvalidOperationException($"A panorama is a picture with colours, twice as wide as high: not {Width}x{Height} {Format}{(IsCube ? ", a cube" : ArrayLayers is not null ? ", an array" : Data is null ? " without pixels" : "")}.");
		if (Data.Length != (long)Width * Height * BytesPerPixel(Format))
			throw new InvalidOperationException($"The panorama has {Data.Length} bytes, which do not fit {Width}x{Height} {Format}.");
		var side = size ?? CubeSizeFor(Width);
		ArgumentOutOfRangeException.ThrowIfLessThan(side, 1, nameof(size));
		if (side > LargestCube)
			throw new ArgumentOutOfRangeException(nameof(size), side, $"A cube has at most {LargestCube} pixels along a side: six larger faces do not fit into one array.");

		var light = new float[256];
		for (var i = 0; i < 256; i++)
			light[i] = Format == ImageFormat.Rgba8UnormSrgb ? Color.Srgb(i / 255f, 0, 0).ToLinear().X : i / 255f;
		return MakeCube(side, (int)Math.Ceiling(Width / (4.0 * side)), Sample);

		// Between four pixels, going on from the right edge at the left one.
		Vector4 Sample(Vector3 direction)
		{
			var x = (0.5f + MathF.Atan2(direction.X, -direction.Z) / MathF.Tau) * Width - 0.5f;
			var y = Math.Clamp(MathF.Acos(Math.Clamp(direction.Y, -1, 1)) / MathF.PI * Height - 0.5f, 0, Height - 1);
			var (left, top) = ((int)MathF.Floor(x), (int)y);
			var (right, bottom) = ((left + 1) % Width, Math.Min(top + 1, Height - 1));
			var across = x - left;
			left = (left + Width) % Width;
			return Vector4.Lerp(Vector4.Lerp(Pixel(left, top), Pixel(right, top), across), Vector4.Lerp(Pixel(left, bottom), Pixel(right, bottom), across), y - top);
		}

		Vector4 Pixel(int x, int y)
		{
			var at = y * Width + x;
			if (Format == ImageFormat.Rgba16Float)
			{
				var half = MemoryMarshal.Cast<byte, Half>(Data).Slice(at * 4, 4);
				return Light(new((float)half[0], (float)half[1], (float)half[2], (float)half[3])); // before it is mixed: infinity times 0 is no number
			}
			var bytes = Data.AsSpan(at * 4, 4);
			return new(light[bytes[0]], light[bytes[1]], light[bytes[2]], bytes[3] / 255f);
		}
	}

	/// <summary>
	/// A cube of 64 pixels with a sky of three colours, as light and background without a file. From the middle one, all around, it goes to the top or
	/// bottom one with the height of the direction, mixed as light.
	/// </summary>
	/// <param name="top">Straight up.</param>
	/// <param name="middle">All around, on a level.</param>
	/// <param name="bottom">Straight down.</param>
	public static Image HemisphericalGradient(Color top, Color middle, Color bottom)
	{
		var (up, level, down) = (top.ToLinear(), middle.ToLinear(), bottom.ToLinear());
		return MakeCube(64, 1, direction => Vector4.Lerp(level, direction.Y > 0 ? up : down, MathF.Abs(direction.Y)));
	}

	/// <summary>The size of a cube from a panorama of that width, when none is given.</summary>
	internal static int CubeSizeFor(int width) => 1 << BitOperations.Log2((uint)Math.Clamp(width / 4, 1, 1024));

	/// <summary>Where a place on a face of a cube is seen from its middle. In the space of the cube, whose z is that of the world negated; its length is not 1.</summary>
	/// <param name="face">0 to 5: +X, -X, +Y, -Y, +Z, -Z.</param>
	/// <param name="u">From -1 at the left edge to 1 at the right one.</param>
	/// <param name="v">From -1 at the upper edge to 1 at the lower one.</param>
	internal static Vector3 CubeDirection(int face, float u, float v) => face switch
	{
		0 => new(1, -v, -u),
		1 => new(-1, -v, u),
		2 => new(u, 1, v),
		3 => new(u, -1, -v),
		4 => new(u, -v, 1),
		_ => new(-u, -v, -1),
	};

	/// <param name="size">Pixels along a side of a face.</param>
	/// <param name="samples">Each pixel is the mean of so many across and as many down.</param>
	/// <param name="color">By the direction in the world, of length 1.</param>
	private static Image MakeCube(int size, int samples, Func<Vector3, Vector4> color)
	{
		var data = new byte[6 * size * size * BytesPerPixel(ImageFormat.Rgba16Float)];
		Parallel.For(0, 6 * size, row =>
		{
			var pixels = MemoryMarshal.Cast<byte, Half>(data.AsSpan()).Slice(row * size * 4, size * 4);
			var (face, y) = (row / size, row % size);
			var step = 2f / (size * samples);
			for (var x = 0; x < size; x++)
			{
				var sum = Vector4.Zero;
				for (var i = 0; i < samples * samples; i++)
				{
					var direction = CubeDirection(face, (x * samples + i % samples + 0.5f) * step - 1, (y * samples + i / samples + 0.5f) * step - 1);
					sum += color(Vector3.Normalize(direction with { Z = -direction.Z }));
				}
				Write(pixels[(x * 4)..], sum / (samples * samples));
			}
		});
		return new() { Width = size, Height = size, Data = data, Format = ImageFormat.Rgba16Float, IsCube = true };
	}

	/// <summary>
	/// The half floats of a cube as they go to the GPU: what is infinite is <see cref="MostLight"/>, and what is below that or no number 0, as in <see cref="PanoramaToCube"/>. Mipmaps, and
	/// the light that is made from them, would spread it over all directions.
	/// </summary>
	/// <returns><paramref name="data"/> itself when there is none, else a copy.</returns>
	internal static byte[] WithoutInfinity(byte[] data)
	{
		// By their bits, as many of them are searched at once.
		var bits = MemoryMarshal.Cast<byte, char>(data);
		if (!bits.ContainsAnyInRange('\u7C00', '\u7FFF') && !bits.ContainsAnyInRange('\uFC00', '\uFFFF'))
			return data;
		var finite = (byte[])data.Clone();
		foreach (ref var value in MemoryMarshal.Cast<byte, Half>(finite.AsSpan()))
		{
			if (!Half.IsFinite(value))
				value = Half.IsPositiveInfinity(value) ? (Half)MostLight : Half.Zero;
		}
		return finite;
	}

	/// <summary>What the format holds of it: 0 for what is below that or no number.</summary>
	private static Vector4 Light(Vector4 color) => Vector4.MinNumber(Vector4.MaxNumber(color, Vector4.Zero), new(MostLight));

	private static void Write(Span<Half> pixel, Vector4 color)
	{
		color = Light(color);
		(pixel[0], pixel[1], pixel[2], pixel[3]) = ((Half)color.X, (Half)color.Y, (Half)color.Z, (Half)color.W);
	}
}
