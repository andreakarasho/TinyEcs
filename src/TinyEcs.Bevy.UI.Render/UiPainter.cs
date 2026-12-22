using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Paint;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>Paints an element with wgpu, as the <see cref="UiCustom.Data"/> of the element: over its background,
/// under its children.</summary>
public interface IUiPainter
{
	/// <summary>
	/// Called each frame in which some of the box shows, on the thread that updates the app. An exception is
	/// reported to the handler of <see cref="App.SetErrorHandler"/>, and the UI goes on; a mistake that wgpu finds
	/// is reported as one of <c>ui painter</c> and costs the whole frame.
	/// </summary>
	void Paint(ref UiPaintContext context);
}

/// <summary>What an <see cref="IUiPainter"/> paints with.</summary>
public ref struct UiPaintContext
{
	/// <summary>The GPU, to make buffers and pipelines with. They are the painter's to keep and release.</summary>
	public RenderDevice Device;
	/// <summary>
	/// The pass over the output, with a viewport on <see cref="Box"/>, so that clip space -1..1 is the box, and a
	/// scissor on what the element's containers leave of it. Its pipelines have an RGBA8Unorm target, one sample and
	/// no depth; colours are sRGB, premultiplied. Any state may be changed, but the pass must not be ended.
	/// </summary>
	public WGPURenderPassEncoder Pass;
	/// <summary>The element, in pixels of the output from its top left. It may stick out of it.</summary>
	public BoundingBox Box;
	/// <summary>Pixels in a unit of the layout, for what is to be as large as the rest of the UI.</summary>
	public Vector2 PixelsPerUnit;
}

/// <summary>Paints an <see cref="ExtractedUi"/> over what the cameras drew.</summary>
internal sealed unsafe class UiPainter : IDisposable
{
	/// <summary>Of the view it paints through: the bytes as they are, so that blending is in sRGB space.</summary>
	public const WGPUTextureFormat Format = WGPUTextureFormat.RGBA8Unorm;

	// The sources of what wgpu finds wrong in the passes.
	private const string UiLabel = "ui", PainterLabel = "ui painter";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly RenderTarget _target;
	private readonly PipelineKey _key;
	private readonly UiBackdrop _backdrop;
	private readonly GlyphAtlas _atlas;
	private readonly UiTextures _textures;
	private readonly UiPaintList _list;
	private readonly GpuBuffer<Vector4> _size = new("ui size", WGPUBufferUsage.Uniform);
	private readonly GpuBuffer<UiQuad> _quads = new("ui quads", WGPUBufferUsage.Storage);
	private readonly GpuBuffer<UiStop> _stops = new("ui gradient stops", WGPUBufferUsage.Storage);
	private WGPUBindGroupLayout _layout;

	/// <param name="largestPage">What a page of the glyph atlas grows up to, in texels.</param>
	public UiPainter(RenderDevice device, PipelineCache pipelines, GpuImages images, Assets<Shader> shaders, FontTextMeasurer measurer, RenderTarget target, int largestPage)
	{
		(_device, _pipelines, _target) = (device, pipelines, target);
		_atlas = new(Math.Min(largestPage, device.MaxTextureSize));
		_textures = new(device, images);
		_list = new(new(measurer, _atlas), images, target.Image);
		// With the sizes, a struct that is another one in WGSL fails when the pipeline is made.
		_layout = device.CreateLayout("ui",
		[
			new() { binding = 0, visibility = WGPUShaderStage.Vertex, buffer = new() { type = WGPUBufferBindingType.Uniform, minBindingSize = (ulong)sizeof(Vector4) } },
			new() { binding = 1, visibility = WGPUShaderStage.Vertex | WGPUShaderStage.Fragment, buffer = new() { type = WGPUBufferBindingType.ReadOnlyStorage, minBindingSize = (ulong)sizeof(UiQuad) } },
			new() { binding = 2, visibility = WGPUShaderStage.Fragment, buffer = new() { type = WGPUBufferBindingType.ReadOnlyStorage, minBindingSize = (ulong)sizeof(UiStop) } },
		]);
		shaders.Add(new() { ImportName = UiQuadShader.CommonName, Source = UiQuadShader.Common });
		var shader = shaders.Add(new() { ImportName = "tinyecs::ui_quad", Source = UiQuadShader.Source });
		_key = new(shader, shader, 0, pipelines.AddLayout([_layout, _textures.Layout]), Format, 1, PipelineCache.Blend);
		_backdrop = new(device, pipelines, images, shaders, _layout);
	}

	public void Paint(ExtractedUi ui, Outputs outputs, RenderFrame frame)
	{
		_textures.BeginFrame();
		// Also when there is nothing to paint: without a camera, this is what clears it.
		if (!outputs.TryGet(_target, out var output))
			return;
		_atlas.BeginFrame();
		_list.Build(ui, output.Width, output.Height);
		if (_list.ShowsTarget)
			_device.Errors.Add(UiLabel, "an element shows the image that the UI is painted to: it is left out, as an image cannot be read while it is drawn to");
		if (_list.Steps.Count == 0 || !_pipelines.TryGet(_key, out var pipeline))
			return;

		if (!Upload(output))
			return;
		var group = _device.CreateBindGroup("ui", _layout,
		[
			new() { binding = 0, buffer = _size.Buffer, size = WGPU_WHOLE_SIZE },
			new() { binding = 1, buffer = _quads.Buffer, size = WGPU_WHOLE_SIZE },
			new() { binding = 2, buffer = _stops.Buffer, size = WGPU_WHOLE_SIZE },
		]);
		if (group.IsNull)
			return;

		var label = UiLabel;
		var pass = frame.BeginPass(output.Unorm, WGPULoadOp.Load, default, label: label);
		var isSet = false; // the pipeline, its groups and the viewport
		WGPUBindGroup shown = default;
		var backdrop = _list.Quads.Count;
		foreach (ref readonly var step in CollectionsMarshal.AsSpan(_list.Steps))
		{
			switch (step.Kind)
			{
				case UiStepKind.Quads:
					Switch(UiLabel);
					if (!isSet)
					{
						isSet = true;
						shown = default;
						wgpuRenderPassEncoderSetViewport(pass, 0, 0, output.Width, output.Height, 0, 1);
						wgpuRenderPassEncoderSetPipeline(pass, pipeline);
						wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 0, null);
					}
					var texture = _textures.Get(step.Texture);
					if (texture.IsNull)
						break;
					if (texture != shown)
						wgpuRenderPassEncoderSetBindGroup(pass, 1, shown = texture, 0, null);
					Clip(pass, step.Scissor);
					wgpuRenderPassEncoderDraw(pass, 6, (uint)step.Count, 0, (uint)step.First);
					break;

				case UiStepKind.Backdrop:
					var index = backdrop++;
					if (!Shows(step))
						break;
					var region = Region(step, output);
					End(pass);
					var blurs = _backdrop.Begin(frame, output, region, group, index);
					label = UiLabel;
					pass = frame.BeginPass(output.Unorm, WGPULoadOp.Load, default, label: label);
					isSet = false;
					Clip(pass, step.Scissor);
					if (blurs)
						_backdrop.End(pass, region, group, index);
					break;

				case UiStepKind.Custom:
					if (!Shows(step))
						break;
					// A pass of its own: what a user does wrong is not to be taken for the UI's.
					Switch(PainterLabel);
					Clip(pass, step.Scissor);
					Call(step.Custom!, pass, step.Box);
					break;
			}
		}
		End(pass);
		wgpuBindGroupRelease(group);

		void Switch(string to)
		{
			if (label == to)
				return;
			label = to;
			End(pass);
			pass = frame.BeginPass(output.Unorm, WGPULoadOp.Load, default, label: to);
			isSet = false;
		}
	}

	// False when the GPU refused the room for it.
	private bool Upload(in Output output)
	{
		_size.Clear();
		_size.Add(new(output.Width, output.Height, 0, 0));
		_size.Upload(_device);

		_quads.Clear();
		foreach (ref readonly var quad in CollectionsMarshal.AsSpan(_list.Quads))
			_quads.Add(quad);
		// After them one for each backdrop, in their order.
		var (width, height) = (0, 0);
		foreach (ref readonly var step in CollectionsMarshal.AsSpan(_list.Steps))
		{
			if (step.Kind != UiStepKind.Backdrop)
				continue;
			var region = Region(step, output);
			_quads.Add(new() { Box = step.Box, Radii = step.Radii, Sigma = step.Sigma, Gradient = new(region.X, region.Y, region.Width, region.Height) });
			(width, height) = (Math.Max(width, region.Width), Math.Max(height, region.Height));
		}
		if (_quads.Count == 0)
			_quads.Add(default); // only custom steps, but the group needs a buffer
		_quads.Upload(_device);
		if (width > 0 && height > 0)
			_backdrop.Fit(width, height);

		_stops.Clear();
		foreach (ref readonly var stop in CollectionsMarshal.AsSpan(_list.Stops))
			_stops.Add(stop);
		if (_stops.Count == 0)
			_stops.Add(default);
		_stops.Upload(_device);
		_textures.Upload(_atlas);
		return _size.Buffer.IsNotNull && _quads.Buffer.IsNotNull && _stops.Buffer.IsNotNull;
	}

	// Without what sticks out of the output, but with what the clip hides: that is blurred into the rest.
	private static UiScissor Region(in UiStep step, in Output output) => UiPaintList.Intersect(new(0, 0, output.Width, output.Height), step.Box);

	private static bool Shows(in UiStep step) => UiPaintList.Intersect(step.Scissor, step.Box) is { Width: > 0, Height: > 0 };

	private void Call(IUiPainter painter, WGPURenderPassEncoder pass, Vector4 edges)
	{
		var box = new BoundingBox(edges.X, edges.Y, edges.Z - edges.X, edges.W - edges.Y);
		try
		{
			// wgpu takes no larger viewport. Without the size, as a message is reported once.
			if (MathF.Max(box.Width, box.Height) > _device.MaxTextureSize)
				throw new InvalidOperationException($"Its element is too large: this GPU paints up to {_device.MaxTextureSize} pixels on a side.");
			wgpuRenderPassEncoderSetViewport(pass, box.X, box.Y, box.Width, box.Height, 0, 1);
			var context = new UiPaintContext { Device = _device, Pass = pass, Box = box, PixelsPerUnit = _list.PixelsPerUnit };
			painter.Paint(ref context);
		}
		catch (Exception e)
		{
			_device.Errors.Add(painter.GetType().Name, e);
		}
	}

	private static void Clip(WGPURenderPassEncoder pass, in UiScissor scissor)
		=> wgpuRenderPassEncoderSetScissorRect(pass, (uint)scissor.X, (uint)scissor.Y, (uint)scissor.Width, (uint)scissor.Height);

	private static void End(WGPURenderPassEncoder pass)
	{
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
	}

	public void Dispose()
	{
		_backdrop.Dispose();
		_textures.Dispose();
		_size.Dispose();
		_quads.Dispose();
		_stops.Dispose();
		if (_layout.IsNotNull)
			wgpuBindGroupLayoutRelease(_layout);
		_layout = default;
	}
}
