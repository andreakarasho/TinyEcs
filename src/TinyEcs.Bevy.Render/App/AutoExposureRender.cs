using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Resource of the render app: counts, on the GPU, how bright the pixels of each camera with an <see cref="AutoExposure"/> are, and moves its exposure on by a frame. That stays on the GPU: the <see cref="FinalPass"/> reads it.
/// </summary>
internal sealed unsafe class AutoExposureRender : IDisposable
{
	/// <summary><c>tinyecs::auto_exposure</c>. The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string ShaderSource = """
		struct Settings {
			// As powers of 2.
			darkest: f32,
			brightest: f32,
			least_share: f32,
			most_share: f32,
			// Stops of this frame.
			step_brighten: f32,
			step_darken: f32,
			transition: f32,
			// Of the curve. The same twice without one.
			curve_begin: f32,
			curve_end: f32,
			curve: array<vec4f, 64>,
		}
		struct Meter {
			exposure: f32,
			// Pixels of the frame by their light, those too dark in the first.
			bins: array<atomic<u32>, 64>,
		}
		@group(0) @binding(0) var<uniform> settings: Settings;
		@group(0) @binding(1) var picture: texture_2d<f32>;
		@group(0) @binding(2) var mask: texture_2d<f32>;
		@group(0) @binding(3) var<storage, read_write> meter: Meter;
		@group(0) @binding(4) var exposure: texture_storage_2d<r32float, write>;

		#ifdef COUNT
		var<workgroup> local: array<atomic<u32>, 64>;

		fn bin_of(color: vec3f) -> u32 {
			let light = dot(color, vec3f(0.2125, 0.7154, 0.0721));
			// What is no number is dark too.
			if (!(light >= exp2(settings.darkest))) {
				return 0;
			}
			return u32(saturate((log2(light) - settings.darkest) / (settings.brightest - settings.darkest)) * 62 + 1);
		}

		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u, @builtin(local_invocation_index) index: u32) {
			// WGSL says that it begins as 0, but on Vulkan it did not always.
			atomicStore(&local[index], 0u);
			workgroupBarrier();
			let size = textureDimensions(picture);
			if (all(id.xy < size)) {
				let place = vec2u(vec2f(id.xy) / vec2f(size) * vec2f(textureDimensions(mask)));
				let weight = u32(textureLoad(mask, place, 0).r * 16);
				atomicAdd(&local[bin_of(textureLoad(picture, id.xy, 0).rgb)], weight);
			}
			workgroupBarrier();
			let count = atomicLoad(&local[index]);
			if (count > 0) {
				atomicAdd(&meter.bins[index], count);
			}
		}
		#else
		@compute @workgroup_size(1) fn compute() {
			var bins: array<u32, 64>;
			var all = 0u;
			for (var i = 0u; i < 64; i++) {
				bins[i] = atomicExchange(&meter.bins[i], 0u);
				all += bins[i];
			}
			let first = u32(f32(all) * settings.least_share);
			let last = u32(f32(all) * settings.most_share);
			var before = bins[0];
			var count = 0u;
			var sum = 0.0;
			for (var i = 1u; i < 64; i++) {
				let after = before + bins[i];
				let counted = clamp(after, first, last) - clamp(before, first, last);
				count += counted;
				sum += f32(counted) * f32(i);
				before = after;
			}
			var light = settings.darkest;
			if (count > 0) {
				light += sum / (f32(count) * 63) * (settings.brightest - settings.darkest);
			}

			var wanted = -light;
			if (settings.curve_begin < settings.curve_end) {
				let at = u32(saturate((light - settings.curve_begin) / (settings.curve_end - settings.curve_begin)) * 255);
				wanted += settings.curve[at / 4][at % 4];
			}
			let way = wanted - meter.exposure;
			let step = select(settings.step_brighten, settings.step_darken, way > 0);
			// Evenly, and slower and slower at the end. Never past it, however long the frame took.
			meter.exposure += clamp(way * min(step / settings.transition, 1), -step, step);
			textureStore(exposure, vec2u(0), vec4f(meter.exposure));
		}
		#endif
		""";

	// As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 1280)]
	private struct Settings
	{
		public Vector2 Range, Filter;
		public float StepBrighten, StepDarken, Transition, CurveBegin, CurveEnd;
		private readonly float _unused1, _unused2, _unused3;
		public fixed float Curve[AutoExposureCompensationCurve.Steps];
	}

	private const int SettingsSize = 48 + AutoExposureCompensationCurve.Steps * sizeof(float), MeterSize = 65 * sizeof(uint);
	private const string Label = "auto exposure";

	/// <summary>What stays from frame to frame, for each camera.</summary>
	private sealed class Meter : IDisposable
	{
		private readonly RenderDevice _device;
		private readonly TextureId _texture;
		public readonly BufferId Buffer;
		public readonly TextureViewId Exposure;
		public bool Used;

		public Meter(RenderDevice device)
		{
			_device = device;
			Buffer = device.CreateBuffer("auto exposure meter", BufferUsage.Storage, MeterSize);
			if (Buffer.IsNotNull)
				device.WriteBuffer(Buffer, 0, stackalloc byte[MeterSize]);
			_texture = device.CreateTexture("auto exposure result", new(1, 1, TextureFormat.R32Float, TextureUsage.Sampled | TextureUsage.Storage));
			Exposure = device.CreateView("auto exposure result view", _texture, new(TextureFormat.R32Float));
		}

		public bool IsUsable => Buffer.IsNotNull && Exposure.IsNotNull;

		public void Dispose()
		{
			_device.Release(Buffer);
			_device.Release(Exposure);
			_device.Release(_texture);
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly Handle<Shader> _shader;
	private readonly Dictionary<ulong, (AutoExposure Settings, AutoExposureCompensationCurve? Curve)> _extracted = [];
	private readonly Dictionary<ulong, Meter> _meters = [];
	// For each view: null without the effect, and its place in the settings.
	private readonly List<(Meter? Meter, int Place, TextureViewId Mask)> _views = [];
	private readonly GpuBuffer<Settings> _settings = new("auto exposure settings", BufferUsage.Uniform);
	private BindGroupLayoutId _layout;
	private ComputeKey _count, _mean;
	private TextureId _white;
	private TextureViewId _whiteView;
	private float _seconds;
	private int _drawn = -1;

	/// <param name="shader"><see cref="ShaderSource"/>.</param>
	public AutoExposureRender(RenderDevice device, PipelineCache pipelines, GpuImages images, Handle<Shader> shader) => (_device, _pipelines, _images, _shader) = (device, pipelines, images, shader);

	public static void Build(App app, App render)
	{
		if (!app.HasResource<Assets<AutoExposureCompensationCurve>>())
			app.AddResource(new Assets<AutoExposureCompensationCurve>());
		app.AddSystem((Query<View<AutoExposure>, With<Camera>> cameras, Res<Assets<AutoExposureCompensationCurve>> curves, RenderRes<AutoExposureRender> to)
				// An app without a clock is no mistake: then nothing goes on.
				=> to.Value.Extract(cameras, curves.Value, app.HasResource<Time>() ? app.GetResource<Time>().Frame : 0))
			.InStage(RenderStages.Extract).Build();
		render.AddSystem((Res<ExtractedViews> views, Res<AutoExposureRender> metering) => metering.Value.Prepare(views.Value.Views))
			.InStage(RenderSteps.Prepare).Build();
		// The bloom only reads the picture, and what changes it comes before the bloom.
		foreach (var (schedule, postProcess) in new[] { (RenderSteps.Core2d, Core2dSets.PostProcess), (RenderSteps.Core3d, Core3dSets.PostProcess) })
			render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<AutoExposureRender> metering)
					=> metering.Value.Draw(current.Value.Index, views.Value.Views, textures.Value))
				.InStage(schedule).InSet(postProcess).After(BloomSets.Bloom).Build();
	}

	/// <summary>The one pixel with the stops that a view is made brighter by. None when nothing was drawn for it.</summary>
	public TextureViewId ExposureOf(int view) => view == _drawn ? _views[view].Meter!.Exposure : default;

	private void Extract(Query<View<AutoExposure>, With<Camera>> cameras, Assets<AutoExposureCompensationCurve> curves, float seconds)
	{
		_seconds = float.IsFinite(seconds) ? Math.Max(seconds, 0) : 0;
		_extracted.Clear();
		foreach (var (entity, settings) in cameras)
			if (settings.Ref.IsOn)
				_extracted[entity.Ref] = (settings.Ref, curves.TryGet(settings.Ref.CompensationCurve, out var curve) ? curve : null);
	}

	private void Prepare(List<ExtractedView> views)
	{
		_drawn = -1;
		_views.Clear();
		_settings.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			_views.Add((view.Final.On & FinalParts.AutoExposure) != 0 && _extracted.TryGetValue(view.Camera, out var metering) ? Prepare(view.Camera, metering.Settings, metering.Curve) : default);
		_settings.Upload(_device);
		foreach (var (camera, meter) in _meters)
		{
			if (!meter.Used)
			{
				meter.Dispose();
				_meters.Remove(camera); // which a dictionary allows while it is walked through
				continue;
			}
			meter.Used = false;
		}
	}

	private (Meter?, int, TextureViewId) Prepare(ulong camera, in AutoExposure settings, AutoExposureCompensationCurve? curve)
	{
		if (!_device.DrawsIndirectly)
		{
			_device.Errors.Add("cameras", $"This GPU has no compute shaders that write buffers, which {nameof(AutoExposure)} needs: it is left out.");
			return default;
		}
		if (_layout.IsNull && !TryMake())
			return default;
		if (!_meters.TryGetValue(camera, out var meter))
			_meters.Add(camera, meter = new(_device));
		meter.Used = true;
		if (!meter.IsUsable)
			return default;

		Settings uniform = new()
		{
			Range = settings.Range,
			Filter = settings.Filter,
			StepBrighten = settings.SpeedBrighten * _seconds,
			StepDarken = settings.SpeedDarken * _seconds,
			Transition = settings.ExponentialTransitionDistance,
		};
		if (curve is not null)
		{
			(uniform.CurveBegin, uniform.CurveEnd) = (curve.Range.X, curve.Range.Y);
			curve.Stops.CopyTo(new Span<float>(uniform.Curve, AutoExposureCompensationCurve.Steps));
		}
		return (meter, _settings.Add(uniform), _images.TryGet(settings.MeteringMask, out var mask) ? mask.View : _whiteView);
	}

	private bool TryMake()
	{
		_layout = _device.CreateLayout(Label, [
			new(0, BindingKind.Uniform, ShaderStages.Compute, SettingsSize), new(1, BindingKind.Texture, ShaderStages.Compute), new(2, BindingKind.Texture, ShaderStages.Compute),
			new(3, BindingKind.StorageWrite, ShaderStages.Compute, MeterSize), new(4, BindingKind.StorageTexture, ShaderStages.Compute, Format: TextureFormat.R32Float)]);
		if (_layout.IsNull)
			return false;
		var layout = _pipelines.AddLayout([_layout]);
		(_count, _mean) = (new(_shader, _pipelines.AddDefines("COUNT"), layout), new(_shader, 0, layout));
		_white = _device.CreateTexture("auto exposure mask", new(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
		_whiteView = _device.CreateView("auto exposure mask view", _white, new(TextureFormat.Rgba8Unorm));
		if (_white.IsNotNull)
			_device.WriteTexture(_white, 0, 0, 1, 1, [255, 255, 255, 255], 4);
		return true;
	}

	private void Draw(int index, List<ExtractedView> views, CameraTextures textures)
	{
		if (_views[index] is not ({ } meter, var place, var mask) || _settings.Buffer.IsNull || mask.IsNull)
			return;
		var picture = textures.Get(views[index]);
		if (!picture.IsUsable || !_pipelines.TryGet(_count, out var count) || !_pipelines.TryGet(_mean, out var mean))
			return;
		// Made each time, as the picture is another one each time.
		var group = _device.CreateBindGroup(Label, _layout, [
			new(0, _settings.Buffer, (ulong)(place * sizeof(Settings)), SettingsSize), new(1, picture.View), new(2, mask), new(3, meter.Buffer, size: MeterSize), new(4, meter.Exposure)]);
		if (group.IsNull)
			return;
		var pass = _device.BeginComputePass(Label);
		pass.SetPipeline(count);
		pass.SetBindGroup(0, group);
		pass.Dispatch((picture.Width + 7) / 8, (picture.Height + 7) / 8);
		pass.SetPipeline(mean);
		pass.Dispatch(1, 1);
		pass.End();
		_device.Release(group);
		_drawn = index;
	}

	public void Dispose()
	{
		foreach (var meter in _meters.Values)
			meter.Dispose();
		_meters.Clear();
		_settings.Dispose();
		_device.Release(_whiteView);
		_device.Release(_white);
		_device.Release(_layout);
		(_whiteView, _white, _layout) = (default, default, default);
	}
}
