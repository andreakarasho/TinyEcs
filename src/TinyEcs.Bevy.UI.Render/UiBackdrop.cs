using TinyEcs.Bevy.Render;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// Blurs a part of the output in place: copies it, blurs the copy along x into another texture, and that along y back
/// into the output. The two textures serve all blurs of a frame, one after the other, and grow to the largest.
/// </summary>
internal sealed unsafe class UiBackdrop : IDisposable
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
			let quad = quads[in.index];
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
				// Nothing from outside the region, which in the texture is an older blur.
				let at = clamp(p + f32(i) * along, vec2f(0.5), region.zw - 0.5);
				sum += weight * textureSampleLevel(source, bilinear, at / size, 0.0);
				total += weight;
			}
		#ifdef ALONG_Y
			let inside = coverage(in.position.xy, quad.box, quad.radii, quad.radii);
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
	private WGPUBindGroupLayout _layout;
	private WGPUSampler _sampler;
	private WGPUTexture _copy, _blurred;
	private WGPUTextureView _copyView, _blurredView;
	private WGPUBindGroup _fromCopy, _fromBlurred;
	private int _width, _height, _wait;

	/// <param name="quads">Layout of the group with the quads.</param>
	public UiBackdrop(RenderDevice device, PipelineCache pipelines, Assets<Shader> shaders, WGPUBindGroupLayout quads)
	{
		(_device, _pipelines) = (device, pipelines);
		WGPUTextureBindingLayout texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D };
		_layout = device.CreateLayout("ui backdrop",
		[
			new() { binding = 0, visibility = WGPUShaderStage.Fragment, texture = texture },
			new() { binding = 1, visibility = WGPUShaderStage.Fragment, texture = texture },
			new() { binding = 2, visibility = WGPUShaderStage.Fragment, sampler = new() { type = WGPUSamplerBindingType.Filtering } },
		]);
		WGPUSamplerDescriptor sampler = new()
		{
			addressModeU = WGPUAddressMode.ClampToEdge,
			addressModeV = WGPUAddressMode.ClampToEdge,
			addressModeW = WGPUAddressMode.ClampToEdge,
			magFilter = WGPUFilterMode.Linear,
			minFilter = WGPUFilterMode.Linear,
			mipmapFilter = WGPUMipmapFilterMode.Nearest,
			maxAnisotropy = 1,
		};
		_sampler = wgpuDeviceCreateSampler(device.Device, &sampler);

		var shader = shaders.Add(new() { ImportName = "tinyecs::ui_backdrop", Source = ShaderSource });
		// Replace: what is transparent has to stay so.
		_alongX = new(shader, shader, 0, pipelines.AddLayout([quads, _layout]), UiPainter.Format, 1, PipelineCache.Replace);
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
		_copy = _device.CreateTexture("ui backdrop", width, height, UiPainter.Format, WGPUTextureUsage.CopyDst | WGPUTextureUsage.TextureBinding);
		if (_copy.IsNull)
			return false;
		_blurred = _device.CreateTexture("ui backdrop blur", width, height, UiPainter.Format, WGPUTextureUsage.RenderAttachment | WGPUTextureUsage.TextureBinding);
		if (_blurred.IsNull)
			return false;
		_copyView = RenderDevice.CreateView(_copy, UiPainter.Format);
		_blurredView = RenderDevice.CreateView(_blurred, UiPainter.Format);
		_fromCopy = Group(_copyView);
		_fromBlurred = Group(_blurredView);
		return _fromCopy.IsNotNull && _fromBlurred.IsNotNull;
	}

	/// <summary>Copies the region and blurs it along x, between two passes. False when nothing is to be drawn.</summary>
	/// <param name="region">Not empty and inside the output; quad <paramref name="index"/> has it as its gradient.</param>
	public bool Begin(RenderFrame frame, in Output output, in UiScissor region, WGPUBindGroup quads, int index)
	{
		if (_width == 0 || !_pipelines.TryGet(_alongX, out var pipeline) || !_pipelines.TryGet(_alongY, out _))
			return false;

		WGPUTexelCopyTextureInfo from = new() { texture = output.Texture, origin = new((uint)region.X, (uint)region.Y, 0), aspect = WGPUTextureAspect.All };
		WGPUTexelCopyTextureInfo to = new() { texture = _copy, aspect = WGPUTextureAspect.All };
		WGPUExtent3D size = new((uint)region.Width, (uint)region.Height, 1);
		wgpuCommandEncoderCopyTextureToTexture(frame.Encoder, &from, &to, &size);

		var pass = frame.BeginPass(_blurredView, WGPULoadOp.Clear, default, label: "ui backdrop");
		wgpuRenderPassEncoderSetViewport(pass, 0, 0, region.Width, region.Height, 0, 1);
		Draw(pass, pipeline, _fromCopy, quads, index);
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
		return true;
	}

	/// <summary>Blurs what <see cref="Begin"/> made along y, into a pass over the output.</summary>
	public void End(WGPURenderPassEncoder pass, in UiScissor region, WGPUBindGroup quads, int index)
	{
		if (!_pipelines.TryGet(_alongY, out var pipeline))
			return;
		wgpuRenderPassEncoderSetViewport(pass, region.X, region.Y, region.Width, region.Height, 0, 1);
		Draw(pass, pipeline, _fromBlurred, quads, index);
	}

	private static void Draw(WGPURenderPassEncoder pass, WGPURenderPipeline pipeline, WGPUBindGroup textures, WGPUBindGroup quads, int index)
	{
		wgpuRenderPassEncoderSetPipeline(pass, pipeline);
		wgpuRenderPassEncoderSetBindGroup(pass, 0, quads, 0, null);
		wgpuRenderPassEncoderSetBindGroup(pass, 1, textures, 0, null);
		wgpuRenderPassEncoderDraw(pass, 3, 1, 0, (uint)index);
	}

	private WGPUBindGroup Group(WGPUTextureView source) => _device.CreateBindGroup("ui backdrop", _layout,
	[
		new() { binding = 0, textureView = source },
		new() { binding = 1, textureView = _copyView },
		new() { binding = 2, sampler = _sampler },
	]);

	private void Release()
	{
		// Any of them may have been refused.
		if (_fromCopy.IsNotNull)
			wgpuBindGroupRelease(_fromCopy);
		if (_fromBlurred.IsNotNull)
			wgpuBindGroupRelease(_fromBlurred);
		if (_copyView.IsNotNull)
			wgpuTextureViewRelease(_copyView);
		if (_blurredView.IsNotNull)
			wgpuTextureViewRelease(_blurredView);
		if (_copy.IsNotNull)
			wgpuTextureRelease(_copy);
		if (_blurred.IsNotNull)
			wgpuTextureRelease(_blurred);
		(_copy, _blurred, _copyView, _blurredView, _fromCopy, _fromBlurred) = (default, default, default, default, default, default);
		(_width, _height) = (0, 0);
	}

	public void Dispose()
	{
		Release();
		if (_sampler.IsNotNull)
			wgpuSamplerRelease(_sampler);
		if (_layout.IsNotNull)
			wgpuBindGroupLayoutRelease(_layout);
		(_sampler, _layout) = (default, default);
	}
}
