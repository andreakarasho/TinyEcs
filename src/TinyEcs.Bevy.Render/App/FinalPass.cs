namespace TinyEcs.Bevy.Render;

/// <summary>Resource of the render app: the last pass of a camera, which draws its texture over its output. With <see cref="Hdr"/> it applies the tone curve.</summary>
internal sealed class FinalPass : IDisposable
{
	/// <summary><c>tinyecs::tonemapping</c>. The curves are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string TonemappingSource = """
		// The most that Rgba16Float holds. More would be infinity, which ends as black.
		const tinyecs_most_light = 65504.0;

		// The numbers are those of view.tonemapping.
		fn tinyecs_tone_curve(curve: u32, color: vec3f) -> vec3f {
			let light = max(color, vec3f(0));
			switch (curve) {
				case 1u: {
					return light / (1 + light);
				}
				case 2u: {
					return light / (1 + dot(light, vec3f(0.2126, 0.7152, 0.0722)));
				}
				case 3u: {
					let rgb_to_rrt = mat3x3f(0.59719, 0.35458, 0.04823, 0.07600, 0.90834, 0.01566, 0.02840, 0.13383, 0.83777);
					let odt_to_rgb = mat3x3f(1.60475, -0.53108, -0.07367, -0.10208, 1.10813, -0.00605, -0.00327, -0.07276, 1.07602);
					let rrt = light * rgb_to_rrt;
					let fitted = (rrt * (rrt + 0.0245786) - 0.000090537) / (rrt * (0.983729 * rrt + 0.4329510) + 0.238081);
					return saturate(fitted * odt_to_rgb);
				}
				default: {
					return light;
				}
			}
		}
		""";

	/// <summary>Its vertex shader is that of <see cref="Blitter"/>.</summary>
	public const string ShaderSource = """
		#import tinyecs::tonemapping
		#ifdef NONE
		const curve = 0u;
		#endif
		#ifdef REINHARD
		const curve = 1u;
		#endif
		#ifdef REINHARD_LUMINANCE
		const curve = 2u;
		#endif
		#ifdef ACES_FITTED
		const curve = 3u;
		#endif
		@group(0) @binding(0) var picture: texture_2d<f32>;
		// The alpha stays as it was, and the colour is not divided by it, as in Bevy.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let color = textureLoad(picture, vec2i(uv * vec2f(textureDimensions(picture))), 0);
			return vec4f(tinyecs_tone_curve(curve, min(color.rgb, vec3f(tinyecs_most_light))), color.a);
		}
		""";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Blitter _blitter;
	private readonly Handle<Shader> _vertex, _fragment;
	// By the number of the Tonemapping.
	private readonly int[] _curves;
	private readonly int _layout;
	private BindGroupLayoutId _group;

	/// <param name="vertex">The shader of the <paramref name="blitter"/>.</param>
	/// <param name="fragment"><see cref="ShaderSource"/>.</param>
	public FinalPass(RenderDevice device, PipelineCache pipelines, Blitter blitter, Handle<Shader> vertex, Handle<Shader> fragment)
	{
		(_device, _pipelines, _blitter, _vertex, _fragment) = (device, pipelines, blitter, vertex, fragment);
		_curves = [pipelines.AddDefines("NONE"), pipelines.AddDefines("REINHARD"), pipelines.AddDefines("REINHARD_LUMINANCE"), pipelines.AddDefines("ACES_FITTED")];
		_group = device.CreateLayout("final pass", [new(0, BindingKind.Texture, ShaderStages.Fragment)]);
		_layout = pipelines.AddLayout([_group]);
	}

	/// <summary>Records the pass: all of <paramref name="from"/> into the viewport, which has its size.</summary>
	/// <param name="format">Of the <paramref name="target"/>.</param>
	/// <param name="blend">One for a pass without depth.</param>
	public void Draw(in ExtractedView view, CameraTexture from, TextureViewId target, TextureFormat format, BlendMode blend, in Viewport viewport)
	{
		if (!view.IsHdr)
		{
			_blitter.Draw(from.View, target, format, blend, LoadOp.Load, viewport);
			return;
		}

		// A number that is no curve is none, as in the shader of a material.
		var curve = _curves[(int)view.Tonemapping < _curves.Length ? (int)view.Tonemapping : 0];
		if (!_pipelines.TryGet(new(_vertex, _fragment, curve, _layout, format, 1, blend), out var pipeline))
			return;
		var group = _device.CreateBindGroup("final pass", _group, [new(0, from.View)]);
		if (group.IsNull)
			return;
		_blitter.Draw(pipeline, group, target, LoadOp.Load, viewport);
		_device.Release(group);
	}

	public void Dispose()
	{
		_device.Release(_group);
		_group = default;
	}
}
