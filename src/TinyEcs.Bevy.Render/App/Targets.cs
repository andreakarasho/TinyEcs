using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>What cameras are composited into and the UI is painted over: the window's texture, or that of an image.</summary>
internal struct Output
{
	/// <summary>RGBA8, premultiplied alpha. It can be copied from and to, also in the middle of <see cref="FinishSets.Ui"/> between two passes.</summary>
	public TextureId Texture;
	/// <summary>To draw into, or sample: blending in linear and in sRGB space.</summary>
	public TextureViewId Srgb, Unorm;
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>As <see cref="GpuImage.IsUi"/>.</summary>
	public bool IsUi;
}

/// <summary>Resource of the render app: the outputs. The first use of one in a frame clears it to <see cref="ClearColor"/>.</summary>
internal sealed class Outputs(RenderDevice device, GpuImages images, ExtractedViews views) : IDisposable
{
	private readonly List<RenderTarget> _cleared = [];
	// Of the windows, by their entity. The first is that of the primary one, also when there is none.
	private readonly List<(ulong Entity, Output Output, bool IsShown)> _windows = [default];

	/// <summary>Starts a frame: the texture of each window follows its size, and a new image that no camera draws to has the clear colour.</summary>
	public void Begin(ExtractedWindows windows)
	{
		_cleared.Clear();
		for (var i = _windows.Count - 1; i > 0; i--)
		{
			if (windows.Has(_windows[i].Entity) && _windows[i].Entity != windows.List[0].Entity)
				continue;
			Release(_windows[i].Output);
			_windows.RemoveAt(i);
		}
		for (var i = 0; i < windows.List.Count; i++)
		{
			var window = windows.List[i];
			var place = i == 0 ? 0 : 1;
			while (i > 0 && place < _windows.Count && _windows[place].Entity != window.Entity)
				place++;
			if (place == _windows.Count)
				_windows.Add(default);
			_windows[place] = (window.Entity, Follow(_windows[place].Output, window), window.IsShown);
		}

		foreach (var image in images.NewTargets)
			TryGet(new() { Image = image }, out _);
	}

	private Output Follow(in Output output, in ExtractedWindow window)
	{
		if (!window.IsShown || (output.Width == window.Width && output.Height == window.Height))
			return output;
		Release(output);
		var texture = device.CreateTexture("window", new(window.Width, window.Height, TextureFormat.Rgba8UnormSrgb,
			TextureUsage.Target | TextureUsage.Sampled | TextureUsage.CopySource | TextureUsage.CopyTarget));
		Output made = new()
		{
			Texture = texture,
			Srgb = device.CreateView("window view", texture, new(TextureFormat.Rgba8UnormSrgb)),
			Unorm = device.CreateView("window view", texture, new(TextureFormat.Rgba8Unorm)),
			Width = window.Width,
			Height = window.Height,
		};
		if (made.Srgb.IsNotNull && made.Unorm.IsNotNull)
			return made;
		Release(made); // tried again in the next frame
		return default;
	}

	/// <summary>False when the output is not there: the window has no size or handle, or the image is missing.</summary>
	public bool TryGetSize(RenderTarget target, out int width, out int height)
	{
		var found = TryFind(target, out var output);
		(width, height) = (output.Width, output.Height);
		return found;
	}

	/// <summary>The output, cleared when this is the first use in the frame. False as for <see cref="TryGetSize"/>.</summary>
	public bool TryGet(RenderTarget target, out Output output)
	{
		if (!TryFind(target, out output))
			return false;
		// The primary window has two names, and an image goes before a window.
		if (target.Window == _windows[0].Entity || target.Image != default)
			target.Window = 0;
		foreach (var cleared in _cleared)
		{
			if (cleared.Image == target.Image && cleared.Window == target.Window)
				return true;
		}
		_cleared.Add(target);
		device.BeginPass("clear pass", new(output.IsUi ? output.Unorm : output.Srgb, LoadOp.Clear, output.IsUi ? views.ClearColorOfUi : views.ClearColor)).End();
		return true;
	}

	/// <summary>The output as it is, without a use of it. False as for <see cref="TryGetSize"/>.</summary>
	public bool TryFind(RenderTarget target, out Output output)
	{
		if (target.Image == default)
		{
			foreach (var (entity, ofWindow, isShown) in _windows)
			{
				if (target.Window != entity && target.Window != 0)
					continue;
				output = ofWindow;
				return isShown && ofWindow.Texture.IsNotNull;
			}
			output = default;
			return false;
		}

		output = default;
		if (!images.TryGet(target.Image, out var image))
			return false;
		if (image.Srgb.IsNull)
		{
			device.Errors.Add(GpuImages.NameOf(target.Image), "it cannot be drawn to: its IsRenderTarget is false");
			return false;
		}
		output = new() { Texture = image.Texture, Srgb = image.Srgb, Unorm = image.Unorm, Width = image.Width, Height = image.Height, IsUi = image.IsUi };
		return true;
	}

	public void Dispose()
	{
		foreach (var window in _windows)
			Release(window.Output);
		_windows.Clear();
	}

	private void Release(in Output output)
	{
		device.Release(output.Srgb);
		device.Release(output.Unorm);
		device.Release(output.Texture);
	}
}

/// <summary>What a camera draws into, before it goes to its output.</summary>
internal sealed class CameraTexture : IDisposable
{
	/// <summary>Format of the colours.</summary>
	public readonly TextureFormat Format;
	public readonly int Width, Height, Samples;
	public bool Used;
	/// <summary>One sample per pixel, premultiplied alpha: what the passes after the main one read and write. Another one after each <see cref="Swap"/>, so nobody keeps it across a pass.</summary>
	public TextureId Texture { get; private set; }
	/// <summary>Of <see cref="Texture"/>.</summary>
	public TextureViewId View { get; private set; }
	/// <summary>With <see cref="Samples"/>; the first is null when that is 1.</summary>
	public readonly TextureViewId Multisampled, Depth;
	/// <summary>Whether it is for views with <see cref="ExtractedView.HasPrepass"/>: only then shaders can read <see cref="Depth"/>.</summary>
	public readonly bool HasPrepass;
	/// <summary>Whether <see cref="Depth"/> is that of a prepass, with which the main pass goes on.</summary>
	public bool HasDepth;
	private readonly RenderDevice _device;
	private readonly TextureId _multisampled, _depth;

	/// <summary>Made when first asked for, and freed when no camera asked for it in a frame. A refused one is not asked for again until then.</summary>
	private struct Extra
	{
		public TextureId Texture;
		public TextureViewId View;
		public bool IsMade, Used;
	}

	private Extra _finished, _other, _third, _behind, _smoothed, _edges, _weights;

	/// <summary>Whether <see cref="Finished"/> was asked for, in the last frame or in this one.</summary>
	public bool HasFinished => _finished.IsMade;

	private const TextureUsage PictureUsage = TextureUsage.Target | TextureUsage.Sampled | TextureUsage.CopySource | TextureUsage.CopyTarget;

	/// <summary>Format of <see cref="Finished"/>.</summary>
	public const TextureFormat FinishedFormat = TextureFormat.Rgba8UnormSrgb;

	/// <summary>False when the GPU refused any of it, as when it is too large, which was reported.</summary>
	public bool IsUsable => View.IsNotNull && Depth.IsNotNull && (Samples == 1 || Multisampled.IsNotNull);

	public CameraTexture(RenderDevice device, int width, int height, int samples, TextureFormat format, bool hasPrepass)
	{
		(_device, Width, Height, Samples, Format, HasPrepass) = (device, width, height, samples, format, hasPrepass);
		Texture = device.CreateTexture("camera", new(width, height, Format, PictureUsage));
		View = device.CreateView("camera view", Texture, new(Format));
		if (samples > 1)
		{
			_multisampled = device.CreateTexture("camera samples", new(width, height, Format, TextureUsage.Target, Samples: samples));
			Multisampled = device.CreateView("camera samples view", _multisampled, new(Format));
		}
		_depth = device.CreateTexture("camera depth", new(width, height, PipelineCache.DepthFormat, hasPrepass ? TextureUsage.Target | TextureUsage.Sampled : TextureUsage.Target, Samples: samples));
		Depth = device.CreateView("camera depth view", _depth, new(PipelineCache.DepthFormat));
	}

	/// <summary>For the picture after the tone curve, which <see cref="Fxaa"/> reads. Made when first asked for. Null when the GPU refused it, which was reported.</summary>
	public TextureViewId Finished() => Get(ref _finished, "camera finished", FinishedFormat, TextureUsage.Target | TextureUsage.Sampled);

	/// <summary>As <see cref="Finished"/>, for what a <see cref="ContrastAdaptiveSharpening"/> reads.</summary>
	public TextureViewId Smoothed() => Get(ref _smoothed, "camera smoothed", FinishedFormat, TextureUsage.Target | TextureUsage.Sampled);

	/// <summary>Format of <see cref="Edges"/>.</summary>
	public const TextureFormat EdgesFormat = TextureFormat.Rgba8Unorm;

	/// <summary>The two that <see cref="Smaa"/> keeps its edges and its weights in.</summary>
	public (TextureViewId Edges, TextureViewId Weights) Edges()
		=> (Get(ref _edges, "smaa edges", EdgesFormat, TextureUsage.Target | TextureUsage.Sampled), Get(ref _weights, "smaa weights", EdgesFormat, TextureUsage.Target | TextureUsage.Sampled));

	/// <summary>
	/// What an effect draws into, as it cannot read what it writes; then it calls <see cref="Swap"/>, or draws back. As <see cref="Texture"/>, with what an earlier pass left in it.
	/// Asked for before the first pass of the frame too, so that it is made there. False when the GPU refused it, which was reported.
	/// </summary>
	public bool TryGetOther(out TextureViewId other)
	{
		other = Get(ref _other, "camera other", Format, PictureUsage);
		return other.IsNotNull;
	}

	/// <summary>Makes what <see cref="TryGetOther"/> gave the picture that all that follows reads.</summary>
	public void Swap() => (Texture, View, _other.Texture, _other.View) = (_other.Texture, _other.View, Texture, View);

	/// <summary>As <see cref="TryGetOther"/>, for an effect that draws into two at once. It never becomes the picture.</summary>
	public bool TryGetThird(out TextureViewId third)
	{
		third = Get(ref _third, "camera third", Format, TextureUsage.Target | TextureUsage.Sampled);
		return third.IsNotNull;
	}

	/// <summary>For a copy of the picture so far, which what is drawn next reads. Asked for before the first pass of the frame too. False when the GPU refused it, which was reported.</summary>
	public bool TryGetBehind(out TextureId behind, out TextureViewId view)
	{
		view = Get(ref _behind, "camera behind", Format, TextureUsage.Sampled | TextureUsage.CopyTarget);
		behind = _behind.Texture;
		return view.IsNotNull;
	}

	private TextureViewId Get(ref Extra extra, string label, TextureFormat format, TextureUsage usage)
	{
		extra.Used = true;
		if (!extra.IsMade)
		{
			extra.IsMade = true;
			extra.Texture = _device.CreateTexture(label, new(Width, Height, format, usage));
			extra.View = _device.CreateView($"{label} view", extra.Texture, new(format));
		}
		return extra.View;
	}

	/// <summary>Ends a frame: frees each of the textures above that no camera asked for.</summary>
	public void EndFrame()
	{
		Used = false;
		EndFrame(ref _finished);
		EndFrame(ref _other);
		EndFrame(ref _third);
		EndFrame(ref _behind);
		EndFrame(ref _smoothed);
		EndFrame(ref _edges);
		EndFrame(ref _weights);
	}

	private void EndFrame(ref Extra extra)
	{
		if (!extra.Used)
			Release(ref extra);
		extra.Used = false;
	}

	private void Release(ref Extra extra)
	{
		_device.Release(extra.View);
		_device.Release(extra.Texture);
		extra = default;
	}

	public void Dispose()
	{
		Release(ref _finished);
		Release(ref _other);
		Release(ref _third);
		Release(ref _behind);
		Release(ref _smoothed);
		Release(ref _edges);
		Release(ref _weights);
		_device.Release(View);
		_device.Release(Texture);
		_device.Release(Multisampled);
		_device.Release(_multisampled);
		_device.Release(Depth);
		_device.Release(_depth);
	}
}

/// <summary>
/// Resource of the render app: the textures cameras draw into. Cameras of one size and format share one, as each is
/// composited before the next draws. One that no camera used in a frame is freed.
/// </summary>
internal sealed class CameraTextures(RenderDevice device) : IDisposable
{
	private readonly List<CameraTexture> _textures = [];

	/// <summary>The texture for a view.</summary>
	public CameraTexture Get(in ExtractedView view)
	{
		var format = view.IsHdr ? TextureFormat.Rgba16Float : TextureFormat.Rgba8UnormSrgb;
		foreach (var texture in _textures)
		{
			if (texture.Width == view.Viewport.Width && texture.Height == view.Viewport.Height && texture.Samples == view.Samples && texture.Format == format
				&& texture.HasPrepass == view.HasPrepass)
			{
				texture.Used = true;
				return texture;
			}
		}
		var added = new CameraTexture(device, view.Viewport.Width, view.Viewport.Height, view.Samples, format, view.HasPrepass) { Used = true };
		_textures.Add(added);
		return added;
	}

	public void FreeUnused()
	{
		for (var i = _textures.Count - 1; i >= 0; i--)
		{
			if (!_textures[i].Used)
			{
				_textures[i].Dispose();
				_textures.RemoveAt(i);
				continue;
			}
			_textures[i].EndFrame();
		}
	}

	public void Dispose()
	{
		foreach (var texture in _textures)
			texture.Dispose();
		_textures.Clear();
	}
}
