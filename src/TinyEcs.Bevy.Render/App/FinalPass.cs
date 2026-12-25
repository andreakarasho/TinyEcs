using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Resource of the render app: the last pass of a camera, which draws its texture over its output. With <see cref="Hdr"/> it mixes in the <see cref="Bloom"/> and applies the tone curve.
/// With <see cref="Fxaa"/>, <see cref="Smaa"/> or <see cref="ContrastAdaptiveSharpening"/> that goes into a texture of 8 bits first, and more passes work on it on its way to the output.
/// </summary>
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
		#ifdef EFFECTS
		#import tinyecs::final_effects
		#endif
		#ifdef BLOOM
		#import tinyecs::bloom_light
		@group(0) @binding(3) var glow: texture_2d<f32>;
		@group(0) @binding(4) var<uniform> bloom: Bloom;
		#endif
		// The colour is not divided by the alpha, as in Bevy.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			var color = textureLoad(picture, vec2i(uv * vec2f(textureDimensions(picture))), 0);
			color = vec4f(min(color.rgb, vec3f(tinyecs_most_light)), color.a);
		#ifdef CHROMATIC_ABERRATION
			color = vec4f(pulled_apart(uv), color.a);
		#else
		#ifdef BLOOM
			// The alpha stays: the glow is light, and covers nothing of what is below the camera.
			let light = enlarged(glow, tone_sampler, uv, bloom.scale) * bloom.share + color.rgb * (1 - bloom.cover);
			color = vec4f(min(light, vec3f(tinyecs_most_light)), color.a);
		#endif
		#endif
			// Where nothing was drawn, and nothing glows: the table has a little light for black too, which would be added to what is below.
			if (all(color == vec4f(0))) {
				return color;
			}
		#ifdef VIGNETTE
			color = vignetted(color, uv);
		#endif
		#ifdef GRADED
			color = vec4f(graded(color.rgb, exposure_of()), color.a);
		#endif
		#ifdef EFFECTS
		#ifdef LATER_CURVE
			color = vec4f(later_curve(max(color.rgb, vec3f(0))), color.a);
		#else
			color = tinyecs_tone_mapping(curve, color, tone_table, tone_sampler);
		#endif
			return vec4f(after_curve(color.rgb, uv), color.a);
		#else
			return tinyecs_tone_mapping(curve, color, tone_table, tone_sampler);
		#endif
		}
		""";

	/// <summary>
	/// <c>tinyecs::fxaa</c>. Its vertex shader is that of <see cref="Blitter"/>. It is NVIDIA's FXAA 3.11 by Timothy Lottes, by way of kosua20/Rendu (fxaa.frag),
	/// Fyrox (fxaa_fs.glsl) and Bevy 0.20 (MIT or Apache-2.0, bevy.org).
	/// </summary>
	public const string FxaaSource = """
		// How much brighter one side of an edge is, as a share of the brighter side.
		#ifdef EDGE_THRESH_LOW
		const edge_threshold = 0.250;
		#endif
		#ifdef EDGE_THRESH_MEDIUM
		const edge_threshold = 0.166;
		#endif
		#ifdef EDGE_THRESH_HIGH
		const edge_threshold = 0.125;
		#endif
		#ifdef EDGE_THRESH_ULTRA
		const edge_threshold = 0.063;
		#endif
		#ifdef EDGE_THRESH_EXTREME
		const edge_threshold = 0.031;
		#endif
		// The same as a number, for what is dark.
		#ifdef EDGE_THRESH_MIN_LOW
		const edge_threshold_min = 0.0833;
		#endif
		#ifdef EDGE_THRESH_MIN_MEDIUM
		const edge_threshold_min = 0.0625;
		#endif
		#ifdef EDGE_THRESH_MIN_HIGH
		const edge_threshold_min = 0.0312;
		#endif
		#ifdef EDGE_THRESH_MIN_ULTRA
		const edge_threshold_min = 0.0156;
		#endif
		#ifdef EDGE_THRESH_MIN_EXTREME
		const edge_threshold_min = 0.0078;
		#endif
		const steps = 12;
		const subpixel_quality = 0.75;

		@group(0) @binding(0) var picture: texture_2d<f32>;
		// Clamps to the edge, so nothing is read from beyond the picture.
		@group(0) @binding(1) var bilinear: sampler;

		// Places are in pixels; the middle of the first is (0.5, 0.5).
		fn color_at(place: vec2f) -> vec4f {
			return textureSampleLevel(picture, bilinear, place / vec2f(textureDimensions(picture)), 0);
		}

		// What edges are looked for in: brightness about as the eye sees it, and the alpha.
		fn look_of(color: vec4f) -> vec2f {
			return vec2f(sqrt(dot(color.rgb, vec3f(0.299, 0.587, 0.114))), color.a);
		}

		fn look_at(place: vec2f) -> vec2f {
			return look_of(color_at(place));
		}

		// How many pixels a step of the search goes.
		fn step_size(step: i32) -> f32 {
			switch (step) {
				case 5: { return 1.5; }
				case 6, 7, 8, 9: { return 2.0; }
				case 10: { return 4.0; }
				case 11: { return 8.0; }
				default: { return 1.0; }
			}
		}

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let pixel = floor(uv * vec2f(textureDimensions(picture)));
			let center = pixel + 0.5;
			let color = textureLoad(picture, vec2i(pixel), 0);
			let looks = look_of(color);
			let looks_up = look_at(center + vec2f(0, -1));
			let looks_down = look_at(center + vec2f(0, 1));
			let looks_left = look_at(center + vec2f(-1, 0));
			let looks_right = look_at(center + vec2f(1, 0));
			let most = max(looks, max(max(looks_up, looks_down), max(looks_left, looks_right)));
			let ranges = most - min(looks, min(min(looks_up, looks_down), min(looks_left, looks_right)));

			// From here on the one that is further above its limit. Black in front of nothing is as dark as that, but not over what is below the camera.
			let limits = max(vec2f(edge_threshold_min), most * edge_threshold);
			let by = select(0u, 1u, ranges.y * limits.x > ranges.x * limits.y);
			let range = ranges[by];
			if (range < limits[by]) {
				return color;
			}

			let luma = looks[by];
			let up = looks_up[by];
			let down = looks_down[by];
			let left = looks_left[by];
			let right = looks_right[by];
			let up_left = look_at(center + vec2f(-1, -1))[by];
			let up_right = look_at(center + vec2f(1, -1))[by];
			let down_left = look_at(center + vec2f(-1, 1))[by];
			let down_right = look_at(center + vec2f(1, 1))[by];
			let horizontal = abs(up_left + down_left - 2 * left) + abs(up + down - 2 * luma) * 2 + abs(up_right + down_right - 2 * right);
			let vertical = abs(up_left + up_right - 2 * up) + abs(left + right - 2 * luma) * 2 + abs(down_left + down_right - 2 * down);
			let is_horizontal = horizontal >= vertical;

			// The edge is on the side that differs most.
			let before = select(left, up, is_horizontal);
			let after = select(right, down, is_horizontal);
			let is_before = abs(before - luma) >= abs(after - luma);
			let across = select(vec2f(1, 0), vec2f(0, 1), is_horizontal) * select(1.0, -1.0, is_before);
			let along = select(vec2f(0, 1), vec2f(1, 0), is_horizontal);
			let average = (luma + select(after, before, is_before)) * 0.5;
			let gradient = max(abs(before - luma), abs(after - luma)) * 0.25;

			// Both ways along the border of the two pixels, until its brightness is another.
			let border = center + across * 0.5;
			var distances = vec2f(1);
			var differences = vec2f(0);
			var reached = vec2<bool>(false);
			for (var step = 1; step < steps; step++) {
				if (!reached.x) {
					differences.x = look_at(border - along * distances.x)[by] - average;
				}
				if (!reached.y) {
					differences.y = look_at(border + along * distances.y)[by] - average;
				}
				reached = abs(differences) >= vec2f(gradient);
				if (all(reached)) {
					break;
				}
				distances += select(vec2f(step_size(step)), vec2f(0), reached);
			}

			// The nearer the end of the edge, the more of the other side; nothing where that end bends away from this pixel.
			let is_first_nearer = distances.x < distances.y;
			let difference = select(differences.y, differences.x, is_first_nearer);
			let of_edge = select(0.0, 0.5 - min(distances.x, distances.y) / (distances.x + distances.y), (difference < 0) != (luma < average));

			// What is thinner than a pixel stands out from all that is around it.
			let around = (2 * (up + down + left + right) + up_left + up_right + down_left + down_right) / 12;
			let contrast = smoothstep(0, 1, abs(around - luma) / range);
			let of_pixel = contrast * contrast * subpixel_quality;

			// The alpha from the same place, or the edge of a transparent picture would get a fringe.
			return color_at(center + across * max(of_edge, of_pixel));
		}
		""";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Blitter _blitter;
	private readonly ToneTable _table;
	private readonly GpuImages _images;
	private readonly Handle<Shader> _vertex, _fragment, _fxaa, _smaa, _sharpening;
	// By the number of the Tonemapping.
	private readonly int[] _curves, _curvesWithBloom;
	// By FinalParts and the number of the Tonemapping. Few are ever asked for.
	private readonly Dictionary<(FinalParts Parts, uint Curve), int> _defines = [];
	private readonly GpuBuffer<FinalUniform> _uniforms = new("final effects", BufferUsage.Uniform);
	// By the numbers of EdgeThreshold and EdgeThresholdMin.
	private readonly int[][] _sensitivities;
	private readonly int _layout, _layoutWithBloom, _layoutOfFxaa;
	private int _layoutWithEffects, _layoutWithExposure, _layoutOfSmaa, _layoutOfSharpening, _denoise;
	private BindGroupLayoutId _group, _groupWithBloom, _groupOfFxaa, _groupWithEffects, _groupWithExposure, _groupOfSmaa, _groupOfSharpening;
	// The strength for each view, by its index.
	private readonly GpuBuffer<SharpeningUniform> _strengths = new("sharpening", BufferUsage.Uniform);
	private readonly int[] _presets = new int[3 * 4];

	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct SharpeningUniform
	{
		public float Strength;
	}

	/// <param name="vertex">The shader of the <paramref name="blitter"/>.</param>
	/// <param name="fragment"><see cref="ShaderSource"/>.</param>
	/// <param name="fxaa"><see cref="FxaaSource"/>.</param>
	/// <param name="smaa">That of <see cref="SmaaShader"/>.</param>
	/// <param name="sharpening">That of <see cref="SharpeningShader"/>.</param>
	public FinalPass(RenderDevice device, PipelineCache pipelines, Blitter blitter, ToneTable table, GpuImages images, Handle<Shader> vertex, Handle<Shader> fragment, Handle<Shader> fxaa, Handle<Shader> smaa,
		Handle<Shader> sharpening)
	{
		(_device, _pipelines, _blitter, _table, _images, _vertex, _fragment, _fxaa, _smaa, _sharpening) = (device, pipelines, blitter, table, images, vertex, fragment, fxaa, smaa, sharpening);
		string[] curves = ["NONE", "REINHARD", "REINHARD_LUMINANCE", "ACES_FITTED", "TONY_MC_MAPFACE"];
		_curves = Array.ConvertAll(curves, curve => pipelines.AddDefines(curve));
		_curvesWithBloom = Array.ConvertAll(curves, curve => pipelines.AddDefines(curve, "BLOOM"));
		string[] sensitivities = ["LOW", "MEDIUM", "HIGH", "ULTRA", "EXTREME"];
		_sensitivities = Array.ConvertAll(sensitivities, edge => Array.ConvertAll(sensitivities, least => pipelines.AddDefines("EDGE_THRESH_" + edge, "EDGE_THRESH_MIN_" + least)));
		BindingLayout[] bindings = [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Texture, ShaderStages.Fragment), new(2, BindingKind.Sampler, ShaderStages.Fragment)];
		_group = device.CreateLayout("final pass", bindings);
		_groupWithBloom = device.CreateLayout("final pass with bloom",
			[.. bindings, new(3, BindingKind.Texture, ShaderStages.Fragment), new(4, BindingKind.Uniform, ShaderStages.Fragment, BloomRender.SettingsSize)]);
		_groupOfFxaa = device.CreateLayout("fxaa", [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		(_layout, _layoutWithBloom, _layoutOfFxaa) = (pipelines.AddLayout([_group]), pipelines.AddLayout([_groupWithBloom]), pipelines.AddLayout([_groupOfFxaa]));
	}

	/// <summary>Sends what the effects of the views are to be like. The place of each is that of its view.</summary>
	public void Prepare(List<ExtractedView> views)
	{
		_uniforms.Clear();
		var last = views.FindLastIndex(static view => PartsOf(view) != 0);
		for (var i = 0; i <= last; i++)
			_uniforms.Add(PartsOf(views[i]) != 0 ? FinalUniform.Of(views[i]) : default);
		_uniforms.Upload(_device);

		_strengths.Clear();
		last = views.FindLastIndex(static view => view.Sharpening.Strength > 0);
		for (var i = 0; i <= last; i++)
			_strengths.Add(new() { Strength = views[i].Sharpening.Strength });
		_strengths.Upload(_device);
		if (last >= 0 && _groupOfSharpening.IsNull)
		{
			_groupOfSharpening = _device.CreateLayout("sharpening", [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Uniform, ShaderStages.Fragment, 16)]);
			_layoutOfSharpening = _pipelines.AddLayout([_groupOfSharpening]);
			_denoise = _pipelines.AddDefines("DENOISE");
		}
		if (_groupOfSmaa.IsNull && views.Exists(static view => view.Smaa is not null))
		{
			_groupOfSmaa = _device.CreateLayout("smaa", [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment), new(2, BindingKind.Texture, ShaderStages.Fragment)]);
			_layoutOfSmaa = _pipelines.AddLayout([_groupOfSmaa]);
			string[] presets = ["LOW", "MEDIUM", "HIGH", "ULTRA"];
			for (var i = 0; i < presets.Length; i++)
			{
				string[] defines = i < 2 ? [presets[i]] : [presets[i], "HIGH_OR_MORE"];
				(_presets[i], _presets[4 + i], _presets[8 + i]) = (_pipelines.AddDefines(["EDGES", .. defines]), _pipelines.AddDefines(["WEIGHTS", .. defines]), _pipelines.AddDefines(defines));
			}
		}
	}

	private static FinalParts PartsOf(in ExtractedView view)
		=> view.Final.On | (view.Tonemapping > Tonemapping.Linear && Enum.IsDefined(view.Tonemapping) ? FinalParts.LaterCurve : 0);

	/// <summary>Records the pass, or two: all of <paramref name="from"/> over the viewport, which has its size.</summary>
	/// <param name="glow">What it mixes in, if anything. When the GPU refuses that, the picture is drawn without it.</param>
	/// <param name="exposure">That of an <see cref="AutoExposure"/>, if there is one.</param>
	/// <param name="format">Of the <paramref name="target"/>.</param>
	public void Draw(int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, in Viewport viewport)
	{
		if (view.Sharpening.Strength > 0 && TrySharpen(index, view, from, glow, exposure, target, format, viewport))
			return;
		if (TrySmooth(index, view, from, glow, exposure, target, format, BlendMode.Blend, LoadOp.Load, viewport))
			return;
		if (view.IsHdr)
			TryFinish(index, view, from, glow, exposure, target, format, BlendMode.Blend, LoadOp.Load, viewport);
		else
			_blitter.Draw(from.View, target, format, BlendMode.Blend, LoadOp.Load, viewport);
	}

	// As TrySmooth.
	private unsafe bool TrySharpen(int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, in Viewport viewport)
	{
		if (!_pipelines.TryGet(new(_vertex, _sharpening, view.Sharpening.Denoise ? _denoise : 0, _layoutOfSharpening, format, 1, BlendMode.Blend), out var pipeline) || _strengths.Buffer.IsNull)
			return false;
		Viewport all = new() { Width = from.Width, Height = from.Height };
		TextureViewId picture = default;
		if (view.Smaa is not null || view.Fxaa.Enabled)
		{
			picture = from.Smoothed();
			if (picture.IsNotNull && !TrySmooth(index, view, from, glow, exposure, picture, CameraTexture.FinishedFormat, BlendMode.Replace, LoadOp.Clear, all))
				picture = default;
		}
		if (picture.IsNull)
		{
			picture = view.IsHdr ? from.Finished() : from.View;
			if (picture.IsNull || (view.IsHdr && !TryFinish(index, view, from, glow, exposure, picture, CameraTexture.FinishedFormat, BlendMode.Replace, LoadOp.Clear, all)))
				return false;
		}
		var group = _device.CreateBindGroup("sharpening", _groupOfSharpening, [new(0, picture), new(1, _strengths.Buffer, (ulong)(index * sizeof(SharpeningUniform)), 16)]);
		if (group.IsNull)
			return false;
		_blitter.Draw(pipeline, group, target, LoadOp.Load, viewport);
		_device.Release(group);
		return true;
	}

	// False without anything that smooths, and when the GPU refuses any of it, which was reported: nothing was drawn over the target then.
	private bool TrySmooth(int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
		=> (view.Smaa is { } preset && TrySmaa(preset, index, view, from, glow, exposure, target, format, blend, load, viewport))
			|| (view.Fxaa.Enabled && TryFxaa(index, view, from, glow, exposure, target, format, blend, load, viewport));

	private bool TrySmaa(SmaaPreset preset, int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
	{
		// A number that is no preset is the highest.
		var number = Math.Min((int)preset, 3);
		if (!_pipelines.TryGet(new(_vertex, _smaa, _presets[number], _layoutOfFxaa, CameraTexture.EdgesFormat, 1, BlendMode.Replace), out var finding)
			|| !_pipelines.TryGet(new(_vertex, _smaa, _presets[4 + number], _layoutOfFxaa, CameraTexture.EdgesFormat, 1, BlendMode.Replace), out var weighing)
			|| !_pipelines.TryGet(new(_vertex, _smaa, _presets[8 + number], _layoutOfSmaa, format, 1, blend), out var blending))
			return false;
		var picture = view.IsHdr ? from.Finished() : from.View;
		var (edges, weights) = from.Edges();
		if (picture.IsNull || edges.IsNull || weights.IsNull)
			return false;
		var ofPicture = _device.CreateBindGroup("smaa", _groupOfFxaa, [new(0, picture), new(1, _table.Sampler)]);
		var ofEdges = _device.CreateBindGroup("smaa", _groupOfFxaa, [new(0, edges), new(1, _table.Sampler)]);
		var ofBoth = _device.CreateBindGroup("smaa", _groupOfSmaa, [new(0, picture), new(1, _table.Sampler), new(2, weights)]);
		Viewport all = new() { Width = from.Width, Height = from.Height };
		var isThere = ofPicture.IsNotNull && ofEdges.IsNotNull && ofBoth.IsNotNull
			&& (!view.IsHdr || TryFinish(index, view, from, glow, exposure, picture, CameraTexture.FinishedFormat, BlendMode.Replace, LoadOp.Clear, all));
		if (isThere)
		{
			_blitter.Draw(finding, ofPicture, edges, LoadOp.Clear, all);
			_blitter.Draw(weighing, ofEdges, weights, LoadOp.Clear, all);
			_blitter.Draw(blending, ofBoth, target, load, viewport);
		}
		_device.Release(ofPicture);
		_device.Release(ofEdges);
		_device.Release(ofBoth);
		return isThere;
	}

	private bool TryFxaa(int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
	{
		// A number that is no sensitivity is the highest.
		var defines = _sensitivities[Math.Min((int)view.Fxaa.EdgeThreshold, _sensitivities.Length - 1)][Math.Min((int)view.Fxaa.EdgeThresholdMin, _sensitivities.Length - 1)];
		if (!_pipelines.TryGet(new(_vertex, _fxaa, defines, _layoutOfFxaa, format, 1, blend), out var pipeline))
			return false;
		var picture = view.IsHdr ? from.Finished() : from.View;
		if (picture.IsNull)
			return false;
		var group = _device.CreateBindGroup("fxaa", _groupOfFxaa, [new(0, picture), new(1, _table.Sampler)]);
		if (group.IsNull)
			return false;
		var isThere = !view.IsHdr || TryFinish(index, view, from, glow, exposure, picture, CameraTexture.FinishedFormat, BlendMode.Replace, LoadOp.Clear, new() { Width = from.Width, Height = from.Height });
		if (isThere)
			_blitter.Draw(pipeline, group, target, load, viewport);
		_device.Release(group);
		return isThere;
	}

	// With Hdr: the bloom and the tone curve. False when the GPU refuses it, which was reported.
	private bool TryFinish(int index, in ExtractedView view, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
	{
		// A number that is no curve is none, as in the shader of a material.
		var curve = _table.CurveOf(view.Tonemapping);
		if (PartsOf(view) is not 0 and var parts && _uniforms.Buffer.IsNotNull && TryFinishWithEffects(index, view, parts, curve, from, glow, exposure, target, format, blend, load, viewport))
			return true;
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
			return false;
		_blitter.Draw(pipeline, group, target, load, viewport);
		_device.Release(group);
		return true;
	}

	private unsafe bool TryFinishWithEffects(int index, in ExtractedView view, FinalParts parts, uint curve, CameraTexture from, in Glow glow, TextureViewId exposure, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
	{
		if (glow.View.IsNotNull)
			parts |= FinalParts.Bloom;
		// Only a GPU with compute shaders has the binding for it.
		var isMetered = exposure.IsNotNull;
		if (!isMetered)
			parts &= ~FinalParts.AutoExposure;
		var lut = _table.View;
		if ((parts & FinalParts.Aberration) != 0 && _images.TryGet(view.Final.Aberration.ColorLut, out var image))
			(parts, lut) = (parts | FinalParts.ColorLut, image.View);
		ref var layout = ref isMetered ? ref _groupWithExposure : ref _groupWithEffects;
		if (layout.IsNull)
		{
			ReadOnlySpan<BindingLayout> bindings = [
				new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Texture, ShaderStages.Fragment), new(2, BindingKind.Sampler, ShaderStages.Fragment),
				new(3, BindingKind.Texture, ShaderStages.Fragment), new(4, BindingKind.Uniform, ShaderStages.Fragment, BloomRender.SettingsSize), new(5, BindingKind.Uniform, ShaderStages.Fragment, FinalUniform.Size),
				new(7, BindingKind.Texture, ShaderStages.Fragment), new(6, BindingKind.UnfilteredTexture, ShaderStages.Fragment)];
			layout = _device.CreateLayout("final pass with effects", isMetered ? bindings : bindings[..^1]);
			if (layout.IsNull)
				return false;
			(isMetered ? ref _layoutWithExposure : ref _layoutWithEffects) = _pipelines.AddLayout([layout]);
		}
		if (!_defines.TryGetValue((parts, curve), out var defines))
			_defines.Add((parts, curve), defines = _pipelines.AddDefines(FinalEffectsShader.DefinesOf(parts, curve)));
		if (!_pipelines.TryGet(new(_vertex, _fragment, defines, isMetered ? _layoutWithExposure : _layoutWithEffects, format, 1, blend), out var pipeline))
			return false;
		var offset = (ulong)(index * sizeof(FinalUniform));
		// Something has to be there for the glow too.
		ReadOnlySpan<Binding> all = [new(0, from.View), new(1, _table.View), new(2, _table.Sampler),
			new(3, glow.View.IsNotNull ? glow.View : _table.View), glow.View.IsNotNull ? new(4, glow.Settings, glow.Offset, BloomRender.SettingsSize) : new(4, _uniforms.Buffer, offset, BloomRender.SettingsSize),
			new(5, _uniforms.Buffer, offset, FinalUniform.Size), new(7, lut), new(6, exposure)];
		var group = _device.CreateBindGroup("final pass with effects", layout, isMetered ? all : all[..^1]);
		if (group.IsNull)
			return false;
		_blitter.Draw(pipeline, group, target, load, viewport);
		_device.Release(group);
		return true;
	}

	public void Dispose()
	{
		_uniforms.Dispose();
		_strengths.Dispose();
		_device.Release(_groupOfSmaa);
		_device.Release(_groupOfSharpening);
		(_groupOfSmaa, _groupOfSharpening) = (default, default);
		_device.Release(_groupWithEffects);
		_device.Release(_groupWithExposure);
		(_groupWithEffects, _groupWithExposure) = (default, default);
		_device.Release(_group);
		_device.Release(_groupWithBloom);
		_device.Release(_groupOfFxaa);
		(_group, _groupWithBloom, _groupOfFxaa) = (default, default, default);
	}
}
