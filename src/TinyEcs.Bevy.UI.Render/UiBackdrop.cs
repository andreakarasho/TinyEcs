using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// Blurs a part of the output in place: copies it, blurs the copy along x into another texture, and that along y back
/// into the output. The two textures serve all blurs of a frame, one after the other, and grow to the largest.
/// </summary>
internal sealed class UiBackdrop : IDisposable
{
	// Reads the region from the `gradient` of its quad: x, y, width, height.
	private const string ShaderSource = $$"""
		#import {{UiQuadShader.CommonName}}
		@group(1) @binding(0) var source: texture_2d<f32>;
		@group(1) @binding(1) var sharp: texture_2d<f32>;
		@group(1) @binding(2) var bilinear: sampler;

		struct Varyings { @builtin(position) position: vec4f, @location(0) @interpolate(flat) index: u32 }

		// One triangle, twice as wide and high as the viewport, which is the region.
		@vertex fn vertex(@builtin(vertex_index) i: u32, @builtin(instance_index) index: u32) -> Varyings {
			return Varyings(vec4f(f32(i & 1u) * 4.0 - 1.0, f32(i >> 1u) * 4.0 - 1.0, 0.0, 1.0), index);
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let quad = tinyecs_ui_quads[in.index];
			let region = quad.gradient;
			let sigma = max(quad.sigma, 0.01);
			let reach = 3.0 * sigma;
			// shortcut: past a deviation of 43 pixels it skips some, make the copy smaller first if that ever shows.
			let stride = max(reach / 64.0, 1.0);
			let count = clamp(i32(ceil(reach / stride)), 1, 64);
		#ifdef ALONG_Y
			let p = in.position.xy - region.xy;
			let along = vec2f(0, stride);
		#else
			let p = in.position.xy;
			let along = vec2f(stride, 0);
		#endif
			let size = vec2f(textureDimensions(source));
			var sum = vec4f(0);
			var total = 0.0;
			for (var i = -count; i <= count; i++) {
				let d = f32(i) * stride / sigma;
				let weight = exp(-0.5 * d * d);
				// Nothing from outside the region, which in the texture is an older blur. Mirrored at its edges, as browsers do: the
				// last pixel over and over would make a glow of a line there.
				let past = p + f32(i) * along;
				let turn = past - 2.0 * region.zw * floor(past / (2.0 * region.zw));
				let at = clamp(region.zw - abs(turn - region.zw), vec2f(0.5), region.zw - 0.5);
				sum += weight * textureSampleLevel(source, bilinear, at / size, 0.0);
				total += weight;
			}
		#ifdef ALONG_Y
			var at = in.position.xy;
			var shown = 1.0;
			let place = quad.kind >> 8u;
			if (place != 0u) {
				let back = tinyecs_ui_quads[place];
				pixels = back.right_color.zw;
				shown = tinyecs_ui_clip(at, place);
				at = tinyecs_ui_moved(at, back.color, back.right_color.xy);
			}
			let inside = coverage(at, quad.box, quad.radii, quad.radii) * shown;
			return mix(textureLoad(sharp, vec2i(p), 0), sum / total, inside);
		#else
			return sum / total;
		#endif
		}
		""";

	// Frames until what the GPU refused is asked for again.
	private const int Patience = 60;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly PipelineKey _alongX, _alongY;
	private readonly GpuImages _images;
	private BindGroupLayoutId _layout;
	private TextureId _copy, _blurred;
	private TextureViewId _copyView, _blurredView;
	private BindGroupId _fromCopy, _fromBlurred;
	private int _width, _height, _wait;

	/// <param name="quads">Layout of the group with the quads.</param>
	public UiBackdrop(RenderDevice device, PipelineCache pipelines, GpuImages images, Assets<Shader> shaders, BindGroupLayoutId quads)
	{
		(_device, _pipelines, _images) = (device, pipelines, images);
		_layout = device.CreateLayout("ui backdrop",
		[
			new(0, BindingKind.Texture, ShaderStages.Fragment),
			new(1, BindingKind.Texture, ShaderStages.Fragment),
			new(2, BindingKind.Sampler, ShaderStages.Fragment),
		]);

		var shader = shaders.Add(new() { ImportName = "tinyecs::ui_backdrop", Source = ShaderSource });
		// Replace: what is transparent has to stay so.
		_alongX = new(shader, shader, 0, pipelines.AddLayout([quads, _layout]), UiPainter.Format, 1, BlendMode.Replace);
		_alongY = _alongX with { Defines = pipelines.AddDefines("ALONG_Y") };
	}

	/// <summary>Makes room for the largest region of the frame.</summary>
	public void Fit(int width, int height)
	{
		if (_layout.IsNull || (width <= _width && height <= _height) || --_wait > 0)
			return;
		(width, height) = (Math.Max(width, _width), Math.Max(height, _height));
		Release();
		if (Make(width, height))
			(_width, _height) = (width, height);
		else
		{
			Release();
			_wait = Patience;
		}
	}

	// False when the GPU refused any of it, which was reported.
	private bool Make(int width, int height)
	{
		_copy = _device.CreateTexture("ui backdrop", new(width, height, UiPainter.Format, TextureUsage.CopyTarget | TextureUsage.Sampled));
		if (_copy.IsNull)
			return false;
		_blurred = _device.CreateTexture("ui backdrop blur", new(width, height, UiPainter.Format, TextureUsage.Target | TextureUsage.Sampled));
		if (_blurred.IsNull)
			return false;
		_copyView = _device.CreateView("ui backdrop view", _copy, new(UiPainter.Format));
		_blurredView = _device.CreateView("ui backdrop blur view", _blurred, new(UiPainter.Format));
		var sampler = _images.Sampler(ImageFilter.Linear, ImageAddressMode.ClampToEdge);
		if (_copyView.IsNull || _blurredView.IsNull || sampler.IsNull)
			return false;
		_fromCopy = Group(_copyView, sampler);
		_fromBlurred = Group(_blurredView, sampler);
		return _fromCopy.IsNotNull && _fromBlurred.IsNotNull;
	}

	/// <summary>Copies the region and blurs it along x, between two passes. False when nothing is to be drawn.</summary>
	/// <param name="region">Not empty and inside the output; quad <paramref name="index"/> has it as its gradient.</param>
	public bool Begin(in Output output, in UiScissor region, BindGroupId quads, int index)
	{
		if (_width == 0 || !_pipelines.TryGet(_alongX, out var pipeline) || !_pipelines.TryGet(_alongY, out _))
			return false;

		_device.CopyTexture(output.Texture, region.X, region.Y, _copy, region.Width, region.Height);

		var pass = _device.BeginPass("ui backdrop", new(_blurredView, LoadOp.Clear));
		pass.SetViewport(0, 0, region.Width, region.Height);
		Draw(pass, pipeline, _fromCopy, quads, index);
		pass.End();
		return true;
	}

	/// <summary>Blurs what <see cref="Begin"/> made along y, into a pass over the output.</summary>
	public void End(PassEncoder pass, in UiScissor region, BindGroupId quads, int index)
	{
		if (!_pipelines.TryGet(_alongY, out var pipeline))
			return;
		pass.SetViewport(region.X, region.Y, region.Width, region.Height);
		Draw(pass, pipeline, _fromBlurred, quads, index);
	}

	private static void Draw(PassEncoder pass, PipelineId pipeline, BindGroupId textures, BindGroupId quads, int index)
	{
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, quads);
		pass.SetBindGroup(1, textures);
		pass.Draw(3, 1, index);
	}

	private BindGroupId Group(TextureViewId source, SamplerId sampler)
		=> _device.CreateBindGroup("ui backdrop", _layout, [new(0, source), new(1, _copyView), new(2, sampler)]);

	private void Release()
	{
		_device.Release(_fromCopy);
		_device.Release(_fromBlurred);
		_device.Release(_copyView);
		_device.Release(_blurredView);
		_device.Release(_copy);
		_device.Release(_blurred);
		(_copy, _blurred, _copyView, _blurredView, _fromCopy, _fromBlurred) = (default, default, default, default, default, default);
		(_width, _height) = (0, 0);
	}

	public void Dispose()
	{
		Release();
		_device.Release(_layout);
		_layout = default;
	}
}
