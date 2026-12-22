namespace TinyEcs.Bevy.Render;

/// <summary>Resource of the render app: the last pass of a camera, which draws its texture over its output. With <see cref="Hdr"/> it mixes in the <see cref="Bloom"/> and applies the tone curve.</summary>
internal sealed class FinalPass : IDisposable
{
	/// <summary><c>tinyecs::tonemapping</c>. The curves are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string TonemappingSource = """
		// The most that Rgba16Float holds. More would be infinity, which ends as black.
		const tinyecs_most_light = 65504.0;

		// Light that a curve is to get: without one what a camera with Hdr can keep. Before a curve only infinity is too much: less would change the hue.
		fn tinyecs_limited(light: vec3f, curve: u32) -> vec3f {
			return min(light, vec3f(select(1e15, tinyecs_most_light, curve == 0)));
		}

		// The number of the curve is that of view.tonemapping. The table has a width of 48 * 48, one slice for each step of blue. The alpha stays as it was.
		fn tinyecs_tone_mapping(curve: u32, color: vec4f, table: texture_2d<f32>, table_sampler: sampler) -> vec4f {
			let light = max(color.rgb, vec3f(0));
			switch (curve) {
				case 1u: {
					return vec4f(light / (1 + light), color.a);
				}
				case 2u: {
					return vec4f(light / (1 + dot(light, vec3f(0.2126, 0.7152, 0.0722))), color.a);
				}
				case 3u: {
					let rgb_to_rrt = mat3x3f(0.59719, 0.35458, 0.04823, 0.07600, 0.90834, 0.01566, 0.02840, 0.13383, 0.83777);
					let odt_to_rgb = mat3x3f(1.60475, -0.53108, -0.07367, -0.10208, 1.10813, -0.00605, -0.00327, -0.07276, 1.07602);
					let rrt = light * rgb_to_rrt;
					let fitted = (rrt * (rrt + 0.0245786) - 0.000090537) / (rrt * (0.983729 * rrt + 0.4329510) + 0.238081);
					return vec4f(saturate(fitted * odt_to_rgb), color.a);
				}
				case 4u: {
					// From the middle of the first pixel to that of the last. A texture of two dimensions mixes red and green by itself, but not blue.
					let at = light / (1 + light) * 47;
					let slice = floor(at.b);
					let uv = vec2f(slice * 48 + at.r + 0.5, at.g + 0.5) / vec2f(48 * 48, 48);
					let low = textureSampleLevel(table, table_sampler, uv, 0).rgb;
					let high = textureSampleLevel(table, table_sampler, uv + vec2f(1.0 / 48, 0), 0).rgb;
					return vec4f(mix(low, high, at.b - slice), color.a);
				}
				default: {
					return vec4f(light, color.a);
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
		#ifdef TONY_MC_MAPFACE
		const curve = 4u;
		#endif
		@group(0) @binding(0) var picture: texture_2d<f32>;
		@group(0) @binding(1) var tone_table: texture_2d<f32>;
		@group(0) @binding(2) var tone_sampler: sampler;
		#ifdef BLOOM
		#import tinyecs::bloom_light
		@group(0) @binding(3) var glow: texture_2d<f32>;
		@group(0) @binding(4) var<uniform> bloom: Bloom;
		#endif
		// The colour is not divided by the alpha, as in Bevy.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			var color = textureLoad(picture, vec2i(uv * vec2f(textureDimensions(picture))), 0);
			color = vec4f(min(color.rgb, vec3f(tinyecs_most_light)), color.a);
		#ifdef BLOOM
			// The alpha stays: the glow is light, and covers nothing of what is below the camera.
			let light = enlarged(glow, tone_sampler, uv, bloom.scale) * bloom.share + color.rgb * (1 - bloom.cover);
			color = vec4f(min(light, vec3f(tinyecs_most_light)), color.a);
		#endif
			// Where nothing was drawn, and nothing glows: the table has a little light for black too, which would be added to what is below.
			if (all(color == vec4f(0))) {
				return color;
			}
			return tinyecs_tone_mapping(curve, color, tone_table, tone_sampler);
		}
		""";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Blitter _blitter;
	private readonly ToneTable _table;
	private readonly Handle<Shader> _vertex, _fragment;
	// By the number of the Tonemapping.
	private readonly int[] _curves, _curvesWithBloom;
	private readonly int _layout, _layoutWithBloom;
	private BindGroupLayoutId _group, _groupWithBloom;

	/// <param name="vertex">The shader of the <paramref name="blitter"/>.</param>
	/// <param name="fragment"><see cref="ShaderSource"/>.</param>
	public FinalPass(RenderDevice device, PipelineCache pipelines, Blitter blitter, ToneTable table, Handle<Shader> vertex, Handle<Shader> fragment)
	{
		(_device, _pipelines, _blitter, _table, _vertex, _fragment) = (device, pipelines, blitter, table, vertex, fragment);
		string[] curves = ["NONE", "REINHARD", "REINHARD_LUMINANCE", "ACES_FITTED", "TONY_MC_MAPFACE"];
		_curves = Array.ConvertAll(curves, curve => pipelines.AddDefines(curve));
		_curvesWithBloom = Array.ConvertAll(curves, curve => pipelines.AddDefines(curve, "BLOOM"));
		BindingLayout[] bindings = [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Texture, ShaderStages.Fragment), new(2, BindingKind.Sampler, ShaderStages.Fragment)];
		_group = device.CreateLayout("final pass", bindings);
		_groupWithBloom = device.CreateLayout("final pass with bloom",
			[.. bindings, new(3, BindingKind.Texture, ShaderStages.Fragment), new(4, BindingKind.Uniform, ShaderStages.Fragment, BloomRender.SettingsSize)]);
		(_layout, _layoutWithBloom) = (pipelines.AddLayout([_group]), pipelines.AddLayout([_groupWithBloom]));
	}

	/// <summary>Records the pass: all of <paramref name="from"/> into the viewport, which has its size.</summary>
	/// <param name="glow">What it mixes in, if anything. When the GPU refuses that, the picture is drawn without it.</param>
	/// <param name="format">Of the <paramref name="target"/>.</param>
	/// <param name="blend">One for a pass without depth.</param>
	public void Draw(in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId target, TextureFormat format, BlendMode blend, in Viewport viewport)
	{
		if (!view.IsHdr)
		{
			_blitter.Draw(from.View, target, format, blend, LoadOp.Load, viewport);
			return;
		}

		// A number that is no curve is none, as in the shader of a material.
		var curve = _table.CurveOf(view.Tonemapping);
		if (curve >= _curves.Length)
			curve = 0;
		PipelineId pipeline = default;
		BindGroupId group = default;
		if (glow.View.IsNotNull && _pipelines.TryGet(new(_vertex, _fragment, _curvesWithBloom[curve], _layoutWithBloom, format, 1, blend), out pipeline))
			group = _device.CreateBindGroup("final pass with bloom", _groupWithBloom, [new(0, from.View), new(1, _table.View), new(2, _table.Sampler),
				new(3, glow.View), new(4, glow.Settings, glow.Offset, BloomRender.SettingsSize)]);
		if (group.IsNull && _pipelines.TryGet(new(_vertex, _fragment, _curves[curve], _layout, format, 1, blend), out pipeline))
			group = _device.CreateBindGroup("final pass", _group, [new(0, from.View), new(1, _table.View), new(2, _table.Sampler)]);
		if (group.IsNull)
			return;
		_blitter.Draw(pipeline, group, target, LoadOp.Load, viewport);
		_device.Release(group);
	}

	public void Dispose()
	{
		_device.Release(_group);
		_device.Release(_groupWithBloom);
		(_group, _groupWithBloom) = (default, default);
	}
}
