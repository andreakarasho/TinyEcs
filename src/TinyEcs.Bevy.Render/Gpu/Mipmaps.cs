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

	private const string Label = "mipmap", ViewLabel = "mipmap view";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Handle<Shader> _shader;
	private readonly int _layout;
	private BindGroupLayoutId _group;

	public Mipmaps(RenderDevice device, PipelineCache pipelines, Handle<Shader> shader)
	{
		(_device, _pipelines, _shader) = (device, pipelines, shader);
		_group = device.CreateLayout(Label, [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		_layout = pipelines.AddLayout([_group]);
	}

	/// <summary>Records a pass for each level below the first, which has the pixels. False when the GPU refused any of it: the rest is empty then.</summary>
	/// <param name="frame">Gets the passes.</param>
	/// <param name="image">The image.</param>
	/// <param name="bilinear">Clamps to the edge.</param>
	public bool Make(RenderFrame frame, in GpuImage image, SamplerId bilinear)
	{
		if (bilinear.IsNull || !_pipelines.TryGet(new(_shader, _shader, 0, _layout, image.Format, 1, BlendMode.Replace), out var pipeline))
			return false;
		for (var level = 1; level < image.MipLevels; level++)
		{
			// Views of an sRGB image decode and encode, so that light is averaged.
			var above = _device.CreateView(ViewLabel, image.Texture, new(image.Format, level - 1));
			var target = _device.CreateView(ViewLabel, image.Texture, new(image.Format, level));
			var group = above.IsNull || target.IsNull ? default : _device.CreateBindGroup(Label, _group, [new(0, above), new(1, bilinear)]);
			_device.Release(above);
			if (group.IsNull)
			{
				_device.Release(target);
				return false;
			}

			var pass = frame.BeginPass(target, WGPULoadOp.Clear, default, label: Label);
			wgpuRenderPassEncoderSetPipeline(pass, WgpuDevice.Native(pipeline));
			wgpuRenderPassEncoderSetBindGroup(pass, 0, WgpuDevice.Native(group), 0, null);
			wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
			wgpuRenderPassEncoderEnd(pass);
			wgpuRenderPassEncoderRelease(pass);
			_device.Release(target);
			_device.Release(group);
		}
		return true;
	}

	public void Dispose()
	{
		_device.Release(_group);
		_group = default;
	}
}
