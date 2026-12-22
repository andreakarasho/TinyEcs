using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>Resource of the render app: draws the smaller levels of an image.</summary>
internal sealed unsafe class Mipmaps : IDisposable
{
	public const string ShaderSource = """
		// One triangle, twice as wide and high as the level.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
			return vec4f(f32(i & 1u) * 4.0 - 1.0, f32(i >> 1u) * 4.0 - 1.0, 0.0, 1.0);
		}
		@group(0) @binding(0) var above: texture_2d<f32>;
		@group(0) @binding(1) var bilinear: sampler;
		@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
			// shortcut: an odd size loses pixels (of 3 only the middle one counts), weigh three on that axis if it shows.
			let size = max(textureDimensions(above) / 2u, vec2u(1));
			return textureSampleLevel(above, bilinear, position.xy / vec2f(size), 0.0);
		}
		""";

	private const string Label = "mipmap";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Handle<Shader> _shader;
	private readonly int _layout;
	private WGPUBindGroupLayout _group;
	private WGPUSampler _sampler;

	public Mipmaps(RenderDevice device, PipelineCache pipelines, Handle<Shader> shader)
	{
		(_device, _pipelines, _shader) = (device, pipelines, shader);
		_sampler = GpuImages.CreateSampler(device, ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, mipmaps: false);
		_group = device.CreateLayout(Label,
		[
			new() { binding = 0, visibility = WGPUShaderStage.Fragment, texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D } },
			new() { binding = 1, visibility = WGPUShaderStage.Fragment, sampler = new() { type = WGPUSamplerBindingType.Filtering } },
		]);
		_layout = pipelines.AddLayout([_group]);
	}

	/// <summary>Records a pass for each level below the first, which has the pixels. False when the GPU refused any of it: the rest is empty then.</summary>
	public bool Make(RenderFrame frame, in GpuImage image)
	{
		if (!_pipelines.TryGet(new(_shader, _shader, 0, _layout, image.Format, 1, PipelineCache.Replace), out var pipeline))
			return false;
		for (var level = 1; level < image.MipLevels; level++)
		{
			// Views of an sRGB image decode and encode, so that light is averaged.
			var above = RenderDevice.CreateView(image.Texture, image.Format, level - 1);
			var group = _device.CreateBindGroup(Label, _group, [new() { binding = 0, textureView = above }, new() { binding = 1, sampler = _sampler }]);
			wgpuTextureViewRelease(above);
			if (group.IsNull)
				return false;

			var target = RenderDevice.CreateView(image.Texture, image.Format, level);
			var pass = frame.BeginPass(target, WGPULoadOp.Clear, default, label: Label);
			wgpuRenderPassEncoderSetPipeline(pass, pipeline);
			wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 0, null);
			wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
			wgpuRenderPassEncoderEnd(pass);
			wgpuRenderPassEncoderRelease(pass);
			wgpuTextureViewRelease(target);
			wgpuBindGroupRelease(group);
		}
		return true;
	}

	public void Dispose()
	{
		if (_group.IsNotNull)
			wgpuBindGroupLayoutRelease(_group);
		if (_sampler.IsNotNull)
			wgpuSamplerRelease(_sampler);
		(_group, _sampler) = (default, default);
	}
}
