using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>The set of <see cref="Bloom"/>, within <see cref="Core2dSets.PostProcess"/> and <see cref="Core3dSets.PostProcess"/>.</summary>
internal static class BloomSets
{
	/// <summary>Blurs the picture of the camera. What changes the picture, and is to glow, comes before it.</summary>
	public static readonly SystemSet Bloom = new("post-process:bloom");
}

/// <summary>The formulas of Bevy's bloom.</summary>
internal static class BloomMath
{
	/// <summary>How much of a level goes over the one above it, and of level 0 over the picture. 0 when it is no number.</summary>
	/// <param name="bloom">The component.</param>
	/// <param name="level">From 0, the largest.</param>
	/// <param name="levels">At least 2.</param>
	public static float Share(in Bloom bloom, int level, int levels)
	{
		var isConserving = bloom.CompositeMode == BloomCompositeMode.EnergyConserving;
		var at = level / (levels - 1f);
		var boost = (1 - MathF.Pow(1 - at, 1 / (1 - bloom.LowFrequencyBoostCurvature))) * bloom.LowFrequencyBoost * (isConserving ? 1 - bloom.Intensity : 1);
		var highPass = 1 - Math.Clamp((at - bloom.HighPassFrequency) / bloom.HighPassFrequency, 0, 1);
		var share = (bloom.Intensity + boost) * highPass;
		return float.IsFinite(share) ? Math.Clamp(share, 0, isConserving ? 1 : float.MaxValue) : 0;
	}

	/// <summary>The size of level 0 and the number of levels, for a picture.</summary>
	/// <param name="bloom">The component.</param>
	/// <param name="width">Of the picture.</param>
	/// <param name="height">Of the picture.</param>
	/// <param name="most">What the GPU takes on a side.</param>
	public static (int Width, int Height, int Levels) SizeOf(in Bloom bloom, int width, int height, int most)
	{
		var dimension = Math.Clamp(bloom.MaxMipDimension, 8, most);
		var scale = Math.Min((double)dimension / height, (double)most / Math.Max(width, height));
		int Scaled(int side) => Math.Max((int)Math.Round(side * scale, MidpointRounding.AwayFromZero), 1);
		return (Scaled(width), Scaled(height), BitOperations.Log2((uint)dimension) - 1);
	}

	/// <summary>Whether it changes the picture, and only as it should.</summary>
	public static bool IsShown(in Bloom bloom)
		=> float.IsFinite(bloom.LowFrequencyBoost + bloom.LowFrequencyBoostCurvature + bloom.Prefilter.Threshold + bloom.Prefilter.ThresholdSoftness + bloom.Scale.X + bloom.Scale.Y)
			&& Share(bloom, 0, 2) > 0; // that of level 0 is the same for any number of levels
}

/// <summary>What the last pass of a camera mixes in: level 0 of its <see cref="Bloom"/>, and where its settings are in a buffer. None when <see cref="View"/> is.</summary>
internal readonly record struct Glow(TextureViewId View, BufferId Settings, ulong Offset);

/// <summary>
/// Resource of the render app: blurs the picture of a camera with <see cref="Bloom"/>, in ever smaller levels that are then laid over each other from the smallest up.
/// The last of that is part of <see cref="FinalPass"/>.
/// </summary>
internal sealed unsafe class BloomRender : IDisposable
{
	/// <summary><c>tinyecs::color_at</c>: for all that filters the picture of a camera, or keeps it.</summary>
	public const string ColorSource = """
		#import tinyecs::tonemapping
		// By their bits, as compilers take all to be numbers.
		fn is_finite(color: vec4f) -> bool {
			return all((bitcast<vec4u>(color) & vec4u(0x7fffffffu)) < vec4u(0x7f800000u));
		}

		// Infinity is the most that a picture holds, and what is no number is dark.
		fn finite(color: vec4f) -> vec4f {
			return select(clamp(color, vec4f(0), vec4f(tinyecs_most_light)), vec4f(0), (bitcast<vec4u>(color) & vec4u(0x7fffffffu)) > vec4u(0x7f800000u));
		}

		// A linear filter makes no number of infinity. There the nearest pixel counts.
		fn color_at(picture: texture_2d<f32>, bilinear: sampler, uv: vec2f) -> vec4f {
			let color = textureSampleLevel(picture, bilinear, uv, 0);
			if (is_finite(color)) {
				return max(color, vec4f(0));
			}
			let size = vec2f(textureDimensions(picture));
			return finite(textureLoad(picture, vec2i(clamp(uv * size, vec2f(0), size - 1)), 0));
		}
		""";

	/// <summary><c>tinyecs::bloom_light</c>: what the passes here and the last pass have in common.</summary>
	public const string LightSource = """
		#import tinyecs::color_at
		struct Bloom {
			// The limit, where its soft part begins, how wide that is, and a factor.
			threshold: vec4f,
			scale: vec2f,
			// How much of the level is added, and how much of what is there makes room for it.
			share: f32,
			cover: f32,
		}


		fn light_at(picture: texture_2d<f32>, bilinear: sampler, uv: vec2f) -> vec3f {
			return color_at(picture, bilinear, uv).rgb;
		}

		// Nine samples, a pixel of the picture apart.
		fn enlarged(picture: texture_2d<f32>, bilinear: sampler, uv: vec2f, scale: vec2f) -> vec3f {
			let x = vec2f(scale.x / f32(textureDimensions(picture).x), 0);
			let y = vec2f(0, scale.y / f32(textureDimensions(picture).y));
			let sides = light_at(picture, bilinear, uv - x) + light_at(picture, bilinear, uv + x) + light_at(picture, bilinear, uv - y) + light_at(picture, bilinear, uv + y);
			let corners = light_at(picture, bilinear, uv - x - y) + light_at(picture, bilinear, uv + x - y) + light_at(picture, bilinear, uv - x + y) + light_at(picture, bilinear, uv + x + y);
			return light_at(picture, bilinear, uv) * 0.25 + sides * 0.125 + corners * 0.0625;
		}
		""";

	/// <summary>Its vertex shader is that of <see cref="Blitter"/>. The filters are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string ShaderSource = """
		#import tinyecs::bloom_light
		@group(0) @binding(0) var source: texture_2d<f32>;
		@group(0) @binding(1) var bilinear: sampler;
		@group(1) @binding(0) var<uniform> bloom: Bloom;

		#ifdef UP
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			return vec4f(enlarged(source, bilinear, uv, bloom.scale) * bloom.share, bloom.cover);
		}
		#else
		fn at(uv: vec2f, x: f32, y: f32) -> vec3f {
			return light_at(source, bilinear, uv + vec2f(x, y) * bloom.scale / vec2f(textureDimensions(source)));
		}

		// Of a group of samples: one very bright pixel does not count for all, or it would flicker as it moves.
		fn calmed(light: vec3f) -> vec3f {
			return light / (1 + dot(light, vec3f(0.2126, 0.7152, 0.0722)) / 4);
		}

		fn above_threshold(light: vec3f) -> vec3f {
			let brightness = max(light.r, max(light.g, light.b));
			let soft = clamp(brightness - bloom.threshold.y, 0, bloom.threshold.z);
			return light * max(brightness - bloom.threshold.x, soft * soft * bloom.threshold.w) / max(brightness, 0.00001);
		}

		// Thirteen samples: a to i in rows two pixels apart, and j to m between them.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let a = at(uv, -2, -2);
			let b = at(uv, 0, -2);
			let c = at(uv, 2, -2);
			let d = at(uv, -2, 0);
			let e = at(uv, 0, 0);
			let f = at(uv, 2, 0);
			let g = at(uv, -2, 2);
			let h = at(uv, 0, 2);
			let i = at(uv, 2, 2);
			let jklm = at(uv, -1, -1) + at(uv, 1, -1) + at(uv, -1, 1) + at(uv, 1, 1);
		#ifdef FIRST
			let light = calmed((a + b + d + e) * 0.03125) + calmed((b + c + e + f) * 0.03125) + calmed((d + e + g + h) * 0.03125) + calmed((e + f + h + i) * 0.03125)
				+ calmed(jklm * 0.125);
			if (bloom.threshold.x > 0) {
				return vec4f(above_threshold(light), 1);
			}
			return vec4f(light, 1);
		#else
			return vec4f((a + c + g + i) * 0.03125 + (b + d + f + h) * 0.0625 + (e + jklm) * 0.125, 1);
		#endif
		}
		#endif
		""";

	/// <summary>Of <c>Bloom</c> in the shader.</summary>
	public const int SettingsSize = 32;

	private const TextureFormat Format = TextureFormat.Rgba16Float;
	private const string SourceLabel = "bloom source", SettingsLabel = "bloom settings";

	// One for each level of each camera, as far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Settings
	{
		public Vector4 Threshold;
		public Vector2 Scale;
		public float Share, Cover;
	}

	/// <summary>The blurred pictures. Cameras that want the same size share them, as each is done before the next begins.</summary>
	private sealed class Levels : IDisposable
	{
		public readonly (int Width, int Height, int Count) Size;
		/// <summary>Of each level: to draw into it, and to read it.</summary>
		public readonly TextureViewId[] Views;
		public readonly BindGroupId[] Sources;
		public bool Used;
		private readonly RenderDevice _device;
		private readonly TextureId _texture;

		/// <summary>False when the GPU refused any of it, which was reported.</summary>
		public bool IsUsable => Sources[^1].IsNotNull;

		public Levels(BloomRender owner, (int Width, int Height, int Count) size)
		{
			(_device, Size, Views, Sources) = (owner._device, size, new TextureViewId[size.Count], new BindGroupId[size.Count]);
			_texture = _device.CreateTexture("bloom", new(size.Width, size.Height, Format, TextureUsage.Target | TextureUsage.Sampled, size.Count));
			for (var level = 0; level < size.Count; level++)
			{
				Views[level] = _device.CreateView("bloom view", _texture, new(Format, level));
				if (Views[level].IsNull)
					return;
				Sources[level] = owner.Bind(Views[level]);
				if (Sources[level].IsNull)
					return;
			}
		}

		public void Dispose()
		{
			foreach (var group in Sources)
				_device.Release(group);
			foreach (var view in Views)
				_device.Release(view);
			_device.Release(_texture);
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly SamplerId _bilinear;
	private readonly PipelineKey _first, _down, _up;
	private readonly List<Levels> _levels = [];
	// For each view: null without bloom, and the place of its level 0 in the settings.
	private readonly List<(Levels? Levels, int First)> _views = [];
	private readonly GpuBuffer<Settings> _settings = new(SettingsLabel, BufferUsage.Uniform);
	private BindGroupLayoutId _sourceLayout, _settingsLayout;
	private BufferId _bound;
	private BindGroupId _group;
	private int _drawn = -1;

	/// <param name="bilinear">Clamps to the edge. It stays the caller's.</param>
	/// <param name="vertex">The shader of the <see cref="Blitter"/>.</param>
	/// <param name="fragment"><see cref="ShaderSource"/>.</param>
	public BloomRender(RenderDevice device, PipelineCache pipelines, SamplerId bilinear, Handle<Shader> vertex, Handle<Shader> fragment)
	{
		(_device, _pipelines, _bilinear) = (device, pipelines, bilinear);
		_sourceLayout = device.CreateLayout(SourceLabel, [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		_settingsLayout = device.CreateLayout(SettingsLabel, [new(0, BindingKind.Uniform, ShaderStages.Fragment, SettingsSize, HasOffset: true)]);
		_down = new(vertex, fragment, 0, pipelines.AddLayout([_sourceLayout, _settingsLayout]), Format, 1, BlendMode.Replace);
		_first = _down with { Defines = pipelines.AddDefines("FIRST") };
		_up = _down with { Defines = pipelines.AddDefines("UP"), Blend = BlendMode.Blend };
	}

	public static void Build(App render)
	{
		render.AddSystem((Res<ExtractedViews> views, Res<BloomRender> bloom) => bloom.Value.Prepare(views.Value.Views))
			.InStage(RenderSteps.Prepare).Build();
		foreach (var (schedule, postProcess) in new[] { (RenderSteps.Core2d, Core2dSets.PostProcess), (RenderSteps.Core3d, Core3dSets.PostProcess) })
			render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<BloomRender> bloom)
					=> bloom.Value.Draw(current.Value.Index, views.Value.Views, textures.Value))
				.InStage(schedule).InSet(postProcess).InSet(BloomSets.Bloom).Build();
	}

	/// <summary>What the last pass of a view mixes in. None when nothing was drawn for it.</summary>
	public Glow GlowOf(int view)
		=> view == _drawn && _views[view] is ({ } levels, var first) ? new(levels.Views[0], _settings.Buffer, (ulong)(first * sizeof(Settings))) : default;

	private void Prepare(List<ExtractedView> views)
	{
		_drawn = -1;
		_views.Clear();
		_settings.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			var levels = BloomMath.IsShown(view.Bloom) ? Get(BloomMath.SizeOf(view.Bloom, view.Viewport.Width, view.Viewport.Height, _device.MaxTextureSize)) : null;
			_views.Add((levels, _settings.Count));
			if (levels is not null)
				AddSettings(view.Bloom, levels.Size.Count);
		}
		FreeUnused();
		_settings.Upload(_device);

		if (_settings.Buffer == _bound)
			return;
		ReleaseGroup();
		if (_settings.Buffer.IsNull)
			return;
		_bound = _settings.Buffer;
		_group = _device.CreateBindGroup(SettingsLabel, _settingsLayout, [new(0, _bound, size: SettingsSize)]);
	}

	private void AddSettings(in Bloom bloom, int levels)
	{
		var threshold = bloom.Prefilter.Threshold;
		var knee = threshold * Math.Clamp(bloom.Prefilter.ThresholdSoftness, 0, 1);
		for (var level = 0; level < levels; level++)
		{
			var share = BloomMath.Share(bloom, level, levels);
			_settings.Add(new()
			{
				Threshold = new(threshold, threshold - knee, 2 * knee, 0.25f / (knee + 0.00001f)),
				Scale = bloom.Scale,
				Share = share,
				Cover = bloom.CompositeMode == BloomCompositeMode.EnergyConserving ? share : 0,
			});
		}
	}

	private Levels Get((int, int, int) size)
	{
		foreach (var levels in _levels)
		{
			if (levels.Size == size)
			{
				levels.Used = true;
				return levels;
			}
		}
		var added = new Levels(this, size) { Used = true };
		_levels.Add(added);
		return added;
	}

	private void FreeUnused()
	{
		for (var i = _levels.Count - 1; i >= 0; i--)
		{
			if (!_levels[i].Used)
			{
				_levels[i].Dispose();
				_levels.RemoveAt(i);
				continue;
			}
			_levels[i].Used = false;
		}
	}

	private BindGroupId Bind(TextureViewId view) => _device.CreateBindGroup(SourceLabel, _sourceLayout, [new(0, view), new(1, _bilinear)]);

	private void Draw(int index, List<ExtractedView> views, CameraTextures textures)
	{
		if (_views[index] is not ({ IsUsable: true } levels, var settings) || _group.IsNull)
			return;
		var picture = textures.Get(views[index]);
		if (!picture.IsUsable || !_pipelines.TryGet(_first, out var first) || !_pipelines.TryGet(_down, out var down) || !_pipelines.TryGet(_up, out var up))
			return;
		var source = Bind(picture.View);
		if (source.IsNull)
			return;

		Pass(levels.Views[0], LoadOp.Clear, first, source, settings);
		_device.Release(source);
		var count = levels.Size.Count;
		for (var level = 1; level < count; level++)
			Pass(levels.Views[level], LoadOp.Clear, down, levels.Sources[level - 1], settings + level);
		for (var level = count - 1; level > 0; level--)
			Pass(levels.Views[level - 1], LoadOp.Load, up, levels.Sources[level], settings + level);
		_drawn = index;
	}

	private void Pass(TextureViewId target, LoadOp load, PipelineId pipeline, BindGroupId source, int settings)
	{
		var pass = _device.BeginPass("bloom pass", new(target, load));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, source);
		pass.SetBindGroup(1, _group, (uint)(settings * sizeof(Settings)));
		pass.Draw(3);
		pass.End();
	}

	public void Dispose()
	{
		foreach (var levels in _levels)
			levels.Dispose();
		_levels.Clear();
		ReleaseGroup();
		_settings.Dispose();
		_device.Release(_sourceLayout);
		_device.Release(_settingsLayout);
		(_sourceLayout, _settingsLayout) = (default, default);
	}

	private void ReleaseGroup()
	{
		_device.Release(_group);
		(_group, _bound) = (default, default);
	}
}
