using System.Runtime.InteropServices;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Asks for a picture of a window or an image, as the first frame shows it in which it is there. The entity then gets a <see cref="ScreenshotCaptured"/>, in
/// <see cref="Stage.First"/> of a later frame, as nothing waits for the GPU, and is despawned.
/// </summary>
public struct Screenshot
{
	/// <summary>What to take: as the <see cref="Camera.Target"/> of a camera, the primary window by default.</summary>
	public RenderTarget Target;

	/// <summary>Of the primary window, with its UI.</summary>
	public static Screenshot PrimaryWindow() => default;

	/// <summary>Of a window, by its entity.</summary>
	public static Screenshot Window(ulong window) => new() { Target = new() { Window = window } };

	/// <summary>Of an image, also of one that a camera draws to.</summary>
	public static Screenshot Image(Handle<Image> image) => new() { Target = new() { Image = image } };

	/// <summary>An observer that writes the picture as a PNG file, without alpha. A file of that name is replaced. What fails then goes to the handler of <see cref="App.SetErrorHandler"/>.</summary>
	/// <exception cref="ArgumentException"><paramref name="path"/> does not end with .png.</exception>
	public static Action<On<ScreenshotCaptured>> SaveToDisk(string path)
	{
		if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
			throw new ArgumentException($"A screenshot is written as .png, not as '{Path.GetFileName(path)}'.", nameof(path));
		return trigger =>
		{
			var image = trigger.Event.Image;
			var pixels = image.Data!.AsSpan().ToArray(); // others get the same image
			for (var i = 3; i < pixels.Length; i += 4)
				pixels[i] = 255;
			Png.Write(path, pixels, image.Width);
		};
	}
}

/// <summary>Event on the entity of a <see cref="Screenshot"/>: here it is.</summary>
public struct ScreenshotCaptured
{
	/// <summary>The pixels are in its <see cref="Image.Data"/>. Add it to <see cref="Assets{T}"/> to show it.</summary>
	public Image Image;
}

/// <summary>Saves a picture of the primary window when a key is pressed, as <c>title-milliseconds.png</c> in the current directory.</summary>
public struct EasyScreenshotPlugin() : IPlugin
{
	/// <summary>The key.</summary>
	public KeyCode Trigger = KeyCode.PrintScreen;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		var trigger = Trigger;
		app.AddPlugin(new InputPlugin());
		app.AddSystem((Res<KeyboardInput> keyboard, Query<View<Window>, With<PrimaryWindow>> windows, Commands commands) =>
		{
			if (!keyboard.Value.IsPressedOnce(trigger))
				return;
			foreach (var (_, window) in windows)
				commands.Spawn().Insert(Screenshot.PrimaryWindow()).Observe(Screenshot.SaveToDisk(FileName(window.Ref.Title, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())));
		})
		.InStage(Stage.Update).Build();
	}

	/// <summary>A title may have what a file name may not.</summary>
	internal static string FileName(string? title, long time) => $"{string.Join('_', (title ?? "").Split(['/', '\\', .. Path.GetInvalidFileNameChars()]))}-{time}.png";
}

/// <summary>Resource of the render app: the screenshots that were asked for and not delivered yet.</summary>
internal sealed class Screenshots(RenderDevice device, Outputs outputs, GpuImages images) : IDisposable
{
	private struct Shot
	{
		public ulong Entity;
		public RenderTarget Target;
		public TextureRead? Read;
		public int Width, Height;
		public ImageFormat Format;
	}

	private readonly List<Shot> _shots = [];

	public static void Build(App app)
	{
		app.AddSystem((Query<View<Screenshot>> screenshots, RenderRes<Screenshots> shots) => shots.Value.Extract(screenshots)).InStage(RenderStages.Extract).Build();
		// On its own thread for the device, and not in Update, where it would stand between systems that run at once.
		app.AddSystem((Query<View<Screenshot>> screenshots, RenderRes<Screenshots> shots, Commands commands) => shots.Value.Deliver(screenshots, commands))
			.InStage(Stage.First).SingleThreaded().Build();
	}

	private void Extract(Query<View<Screenshot>> screenshots)
	{
		foreach (var (entity, screenshot) in screenshots)
		{
			var isKnown = false;
			foreach (ref readonly var shot in CollectionsMarshal.AsSpan(_shots))
				isKnown |= shot.Entity == entity.Ref;
			if (!isKnown)
				_shots.Add(new() { Entity = entity.Ref, Target = screenshot.Ref.Target });
		}
	}

	/// <summary>Begins to read what is there, after a frame was sent.</summary>
	public void Take()
	{
		foreach (ref var shot in CollectionsMarshal.AsSpan(_shots))
		{
			if (shot.Read is not null)
				continue;
			TextureId texture;
			if (shot.Target.Image == default)
			{
				if (!outputs.TryFind(shot.Target, out var output))
					continue;
				(texture, shot.Width, shot.Height, shot.Format) = (output.Texture, output.Width, output.Height, ImageFormat.Rgba8UnormSrgb);
			}
			else
			{
				if (!images.TryGetAny(shot.Target.Image, out var image))
					continue;
				(texture, shot.Width, shot.Height, shot.Format) = (image.Texture, image.Width, image.Height, image.Format == TextureFormat.Rgba8Unorm ? ImageFormat.Rgba8Unorm : ImageFormat.Rgba8UnormSrgb);
				if (!image.IsRgba8)
				{
					device.Errors.Add("screenshot", $"{GpuImages.NameOf(shot.Target.Image)} is no RGBA8 picture");
					texture = default;
				}
			}
			shot.Read = device.BeginReadTexture(texture, shot.Width, shot.Height);
		}
	}

	private void Deliver(Query<View<Screenshot>> screenshots, Commands commands)
	{
		for (var i = 0; i < _shots.Count; i++)
		{
			var shot = _shots[i];
			byte[]? pixels = null;
			var isWanted = screenshots.Contains(shot.Entity);
			if (isWanted && (shot.Read is null || !shot.Read.IsDone(out pixels)))
				continue;
			shot.Read?.Dispose();
			_shots.RemoveAt(i--);
			if (!isWanted)
				continue;
			var entity = commands.Entity(shot.Entity);
			if (pixels is not null)
				entity.EmitTrigger(new ScreenshotCaptured { Image = Image.FromPixels(shot.Width, shot.Height, pixels, shot.Format) });
			else
				device.Errors.Add("screenshot", "the GPU did not give the pixels");
			entity.Despawn();
		}
	}

	public void Dispose()
	{
		foreach (var shot in _shots)
			shot.Read?.Dispose();
		_shots.Clear();
	}
}
