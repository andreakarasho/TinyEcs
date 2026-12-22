using System.Numerics;
using StbImageSharp;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>An image and how it lies in its element, as the <see cref="UiImage.ImageData"/> of a <see cref="UiImage"/>. A
/// plain <see cref="Handle{T}"/> there is stretched over the element.
/// <para>As in Bevy, scaling also mixes in the colour of transparent pixels: black ones leave a darker edge.</para></summary>
public sealed class UiImageDraw
{
	/// <summary>The image.</summary>
	public Handle<Image> Image;
	/// <summary>Size, position, rotation and slices; stretched by default.</summary>
	public ImageFit Fit = ImageFit.Stretch;
	/// <summary>Tiles the element with the image instead of drawing it once.</summary>
	public bool Repeat;
	/// <summary>With <see cref="Repeat"/>: a single row or column of tiles.</summary>
	public bool OneRow, OneColumn;
	/// <summary>Multiplies the image's alpha.</summary>
	public float Opacity = 1;
}

/// <summary>What the quads of an image share, in physical pixels.</summary>
internal struct UiImageShape
{
	/// <summary>Radians, clockwise, the quads and the element's corners, which cut them, are turned by around
	/// <see cref="Pivot"/>.</summary>
	public float Rotate;
	public Vector2 Pivot;
	/// <summary>Texels go past the image, which starts again there.</summary>
	public bool Repeat;
}

/// <summary>Turns the UI's images into quads.</summary>
internal static class UiImages
{
	/// <summary>The image of a command's data; no asset for data that is another renderer's.</summary>
	public static Handle<Image> HandleOf(object? data)
		=> data is UiImageDraw draw ? draw.Image : data is Handle<Image> handle ? handle : default;

	/// <summary>Adds the quads of an image command, <paramref name="width"/> x <paramref name="height"/> being the size of its
	/// image. They touch but do not overlap: only the edge of them all may be smoothed.</summary>
	/// <param name="uiScale"><see cref="UiScale"/>: layout units per CSS pixel.</param>
	/// <param name="scratch">Reused between calls.</param>
	public static UiImageShape Add(in RenderCommand command, int width, int height, in UiSpace space, float uiScale, List<FitRects> scratch, List<UiPiece> to)
	{
		var box = command.BoundingBox;
		var origin = new Vector2(box.X, box.Y);
		var toPixels = space;
		var shape = new UiImageShape { Pivot = space.ToPixels(origin + new Vector2(box.Width, box.Height) / 2) };

		var draw = command.Image.ImageData as UiImageDraw;
		var tint = command.Image.BackgroundColor.IsVisible ? command.Image.BackgroundColor : UiColor.White;
		tint.A *= Math.Clamp(draw?.Opacity ?? 1, 0, 1);
		var fit = draw?.Fit ?? ImageFit.Stretch;
		if (!tint.IsVisible || fit.Placed(box.Width, box.Height, width, height, uiScale) is not { } placed)
			return shape;
		shape.Rotate = fit.Rotate;

		scratch.Clear();
		fit.Nine(box.Width, box.Height, width, height, uiScale, scratch);
		if (scratch.Count == 0 && draw is { Repeat: true })
		{
			shape.Repeat = true;
			Vector2 at = new(placed.X, placed.Y), size = new(placed.Z, placed.W);
			var min = new Vector2(draw.OneColumn ? MathF.Max(at.X, 0) : 0, draw.OneRow ? MathF.Max(at.Y, 0) : 0);
			var max = new Vector2(draw.OneColumn ? MathF.Min(at.X + size.X, box.Width) : box.Width, draw.OneRow ? MathF.Min(at.Y + size.Y, box.Height) : box.Height);
			if (max.X > min.X && max.Y > min.Y)
			{
				var texels = new Vector2(width, height) / size;
				Quad(min, max, (min - at) * texels, (max - at) * texels);
			}
			return shape;
		}
		if (scratch.Count == 0)
		{
			shape.Pivot = space.ToPixels(origin + new Vector2(placed.X + placed.Z / 2, placed.Y + placed.W / 2));
			if (fit.Rects(box.Width, box.Height, width, height, uiScale) is { } whole)
				scratch.Add(whole);
		}
		foreach (var (dest, source) in scratch)
			Quad(new Vector2(dest.X, dest.Y), new Vector2(dest.X + dest.Z, dest.Y + dest.W),
				new Vector2(source.X, source.Y), new Vector2(source.X + source.Width, source.Y + source.Height));
		return shape;

		void Quad(Vector2 min, Vector2 max, Vector2 texelMin, Vector2 texelMax)
			=> to.Add(new UiPiece
			{
				Rect = new Rect { Min = toPixels.ToPixels(origin + min), Max = toPixels.ToPixels(origin + max) },
				Texels = new Rect { Min = texelMin, Max = texelMax },
				Color = tint,
			});
	}
}

/// <summary>Draws the images of markup pages from their files, each read once.</summary>
/// <param name="largest">The width and height the GPU takes: a file that claims more is not decoded.</param>
/// <param name="report">Gets what failed and why, once for each file.</param>
internal sealed class MarkupImages(MarkupDocuments pages, Assets<Image> images, int largest, Action<string, Exception> report)
{
	// Null: it could not be read.
	private readonly Dictionary<string, (Handle<Image> Handle, Vector2 Size)?> _files = new();

	/// <summary>Sets the image hooks of the pages that the application left unset.</summary>
	public void SetHooks()
	{
		pages.Hooks.Image ??= Draw;
		pages.Hooks.ClearImage ??= Clear;
	}

	private Vector2? Draw(Commands commands, ulong entity, ImageRequest request)
	{
		if (Load(pages.ImageFile(request)) is not var (handle, size))
		{
			Clear(commands, entity);
			return null;
		}
		commands.Entity(entity).Insert(new UiImage
		{
			ImageData = new UiImageDraw
			{
				Image = handle, Fit = request.Fit, Opacity = request.Opacity,
				Repeat = request.Repeat, OneRow = request.OneRow, OneColumn = request.OneColumn,
			},
			SourceSize = size,
			// Without one, the element's background colour would tint the image.
			Tint = UiColor.White,
		});
		return size;
	}

	private static void Clear(Commands commands, ulong entity) => commands.Entity(entity).Remove<UiImage>();

	private (Handle<Image> Handle, Vector2 Size)? Load(string path)
	{
		if (_files.TryGetValue(path, out var loaded))
			return loaded;
		try
		{
			// False for a device name too, which would block when read.
			if (!File.Exists(path))
				throw new FileNotFoundException("no such image file.");
			var bytes = File.ReadAllBytes(path);
			if (ImageInfo.FromStream(new MemoryStream(bytes)) is { } info && Math.Max(info.Width, info.Height) > largest)
				throw new InvalidDataException($"it is {info.Width}x{info.Height}, and this GPU takes up to {largest} pixels on a side.");
			var image = Image.FromEncoded(bytes);
			loaded = (images.Add(image), new Vector2(image.Width, image.Height));
		}
		// All, OutOfMemoryException too: what leaves this hook costs the whole page.
		catch (Exception e)
		{
			report("markup image", new InvalidDataException($"{path}: {e.Message}", e));
		}
		_files.Add(path, loaded);
		return loaded;
	}
}
