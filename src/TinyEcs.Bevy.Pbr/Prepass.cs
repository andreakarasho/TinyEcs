using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>The prepass of a view, and the effects that read it: only those that are on, and that its <see cref="Msaa"/> and the device allow.</summary>
internal struct PrepassView
{
	/// <summary>Whether there is one: false too when the GPU refused a texture of it.</summary>
	public bool Exists;
	/// <summary>What it draws, with <see cref="Samples"/>: the normals of the world, from 0 to 1 with an alpha of 1 where something is; the motion; and the depth of the camera's texture.</summary>
	public TextureViewId Normal, Motion, Depth;
	public int Samples;
	/// <summary>Of the camera's texture, which the main pass draws into.</summary>
	public TextureFormat Format;
	public ScreenSpaceAmbientOcclusion? Occlusion;
	/// <summary>Not when the GPU refused something for it: then nothing is moved in the frame either.</summary>
	public bool HasTaa;
	/// <summary>Whether <see cref="TemporalAntiAliasing.Reset"/> was set.</summary>
	public bool IsReset;
	public MotionBlur? MotionBlur;
	public DepthOfField? DepthOfField;
	/// <summary>Whether it has <see cref="OcclusionCulling"/>, and there is all that takes.</summary>
	public bool Hides;
	public VolumetricFog? Fog;
	public ScreenSpaceReflections? Reflections;
	/// <summary>Whether something in the world is a <see cref="ForwardDecal"/>.</summary>
	public bool HasDecals;
	/// <summary>What is kept of the camera from frame to frame.</summary>
	public CameraRecord Record;

	/// <summary>How many levels of its mipmaps sharper a texture is read.</summary>
	public readonly float MipBias => HasTaa ? -1 : 0;
}

/// <summary>Component of each <see cref="Mesh3d"/>: where it was when it was last extracted and not hidden, while a camera had an effect.</summary>
internal struct PreviousTransform
{
	public Matrix4x4 World;
	/// <summary>Of <see cref="Prepasses"/>: when it is not the last one, nothing is known. 0 for a new one, which no frame has as its last: the first is 2 or 3.</summary>
	public uint Frame;
}

/// <summary>What is kept of a camera with an effect from frame to frame. One that was not drawn in a frame, or whose frame was dropped, gets another.</summary>
internal sealed class CameraRecord
{
	/// <summary>From the world to clip space in the last frame, without jitter; that of this frame when it <see cref="IsNew"/>.</summary>
	public Matrix4x4 PreviousClipFromWorld;
	/// <summary>How many it was drawn in before this one, since it was new.</summary>
	public int Frame;
	/// <summary>Whether nothing of the last frame is of use: also when its size or <see cref="Hdr"/> changed, or at a <see cref="TemporalAntiAliasing.Reset"/>.</summary>
	public bool IsNew;
	/// <summary>For <see cref="TemporalAntiAliasing"/>: the light of the pictures before this one, and where it goes with that of this one. Null without the effect.</summary>
	public TextureViewId History, NextHistory;
	/// <summary>How many pictures without a break, before this one, <see cref="History"/> is of.</summary>
	public int Mixed;

	/// <summary>For <see cref="OcclusionCulling"/>; null without it.</summary>
	public DepthPyramid? Pyramid;

	private TextureId _history, _nextHistory;
	// Tried too: a refused one is not asked for again.
	private bool _isMade;

	/// <summary>For <see cref="Prepasses"/>.</summary>
	public ulong Camera;
	public Matrix4x4 ClipFromWorld;
	public (int Width, int Height) Size;
	public bool IsHdr, WasDrawn, WasMixed;

	/// <summary>False when the GPU refused the history, which was reported.</summary>
	public bool TryMakeHistory(RenderDevice device)
	{
		if (!_isMade)
		{
			_isMade = true;
			(_history, History) = Make(device);
			if (History.IsNotNull)
				(_nextHistory, NextHistory) = Make(device);
			if (NextHistory.IsNull)
				RefuseHistory(device);
		}
		return History.IsNotNull;
	}

	private (TextureId, TextureViewId) Make(RenderDevice device)
	{
		var texture = device.CreateTexture("taa history", new(Size.Width, Size.Height, TemporalRender.HistoryFormat, TextureUsage.Target | TextureUsage.Sampled));
		return (texture, device.CreateView("taa history view", texture, new(TemporalRender.HistoryFormat)));
	}

	/// <summary>The picture is in <see cref="NextHistory"/> now.</summary>
	public void SwapHistory()
	{
		(History, NextHistory, _history, _nextHistory) = (NextHistory, History, _nextHistory, _history);
		WasMixed = true;
	}

	/// <summary>Frees the history. It is not made again before <see cref="ReleaseHistory"/>.</summary>
	public void RefuseHistory(RenderDevice device)
	{
		ReleaseHistory(device);
		_isMade = true;
	}

	/// <summary>Frees all of it.</summary>
	public void Release(RenderDevice device)
	{
		ReleaseHistory(device);
		ReleasePyramid();
	}

	public void ReleasePyramid()
	{
		Pyramid?.Dispose();
		Pyramid = null;
	}

	public void ReleaseHistory(RenderDevice device)
	{
		device.Release(History);
		device.Release(_history);
		device.Release(NextHistory);
		device.Release(_nextHistory);
		(History, NextHistory, _history, _nextHistory, _isMade) = (default, default, default, default, false);
	}
}

/// <summary>In <see cref="RenderStages.Extract"/>: what extracts meshes runs between the two.</summary>
internal static class PrepassSets
{
	/// <summary>Settles <see cref="Prepasses.IsWanted"/>.</summary>
	public static readonly SystemSet Wanted = new("extract:prepass");
	/// <summary>Writes each <see cref="PreviousTransform"/>, for the next frame.</summary>
	public static readonly SystemSet Remembered = new("extract:previous transforms");
	/// <summary>Within <see cref="ViewSets.Cameras"/>: settles <see cref="ExtractedView.HasPrepass"/>.</summary>
	public static readonly SystemSet Prepared = new("views:prepass");
	/// <summary>Not there, but within <see cref="Core3dSets.Prepass"/>: draws the prepass. What is made from it comes after.</summary>
	public static readonly SystemSet Drawn = new("prepass:drawn");
}

/// <summary>The effects that read the prepass and change the picture of a camera, within <see cref="Core3dSets.PostProcess"/> and in this order, before the bloom.</summary>
internal static class EffectSets
{
	/// <summary>What was drawn last into the picture itself.</summary>
	public static readonly SystemSet Transparency = new("core3d:transparency");
	public static readonly SystemSet Fog = new("effects:fog"), Temporal = new("effects:temporal"), MotionBlur = new("effects:motion blur"), DepthOfField = new("effects:depth of field");
}

/// <summary>
/// Resource of the render app: draws what is opaque a first time for the cameras with an effect. The main pass goes on with the depth of that, so what is hidden is not lit.
/// </summary>
internal sealed unsafe class Prepasses : IDisposable
{
	/// <summary>What the pipelines of the pass draw into.</summary>
	public const TextureFormat NormalFormat = TextureFormat.Rgb10a2Unorm, MotionFormat = TextureFormat.Rg16Float;

	/// <summary><c>tinyecs::motion</c>: what the shaders of meshes and of the sky share.</summary>
	public const string MotionShader = """
		struct tinyecs_Prepass {
			// Both without jitter.
			clip_from_world: mat4x4f,
			previous_clip_from_world: mat4x4f,
			mip_bias: f32,
		}

		// In widths and heights of the picture, to the right and down.
		fn tinyecs_motion(now: vec4f, before: vec4f) -> vec2f {
			// What was behind the camera came from far beyond the edge it was nearest to. The texture holds no more than 65504.
			let way = now.xy / max(now.w, 1e-6) - before.xy / max(before.w, 1e-6);
			return clamp(way * vec2f(0.5, -0.5), vec2f(-65504), vec2f(65504));
		}
		""";

	/// <summary>Where nothing is, all is infinitely far away: only the turn of the camera moves it.</summary>
	public const string SkyShader = """
		#import tinyecs::motion
		@group(0) @binding(0) var<uniform> prepass: tinyecs_Prepass;

		struct Varyings { @builtin(position) position: vec4f, @location(0) at: vec2f }

		// One triangle, twice as wide and high as the picture, as far away as anything can be.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> Varyings {
			let corner = vec2f(f32((i << 1u) & 2u), f32(i & 2u)) * 2 - 1;
			return Varyings(vec4f(corner, 0, 1), corner);
		}

		struct Output { @location(0) normal: vec4f, @location(1) motion: vec2f }

		@fragment fn fragment(in: Varyings) -> Output {
			// The direction that is seen here: x is that part of w, and y is.
			let rows = transpose(prepass.clip_from_world);
			let direction = vec4f(normalize(cross(rows[0].xyz - rows[3].xyz * in.at.x, rows[1].xyz - rows[3].xyz * in.at.y)), 0);
			let now = prepass.clip_from_world * direction;
			let before = prepass.previous_clip_from_world * direction;
			// An orthographic view looks the same way everywhere: there is no telling where this was.
			if (now.w == 0 || before.w == 0) {
				return Output(vec4f(0), vec2f(0));
			}
			// Or the opposite of the direction.
			let side = sign(now.w);
			return Output(vec4f(0), tinyecs_motion(now * side, before * side));
		}
		""";

	// tinyecs_Prepass in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Matrix4x4 ClipFromWorld, PreviousClipFromWorld;
		public float MipBias;
	}

	// Of tinyecs_Prepass in the shader: a struct there ends at a multiple of 16.
	private const int UniformSize = 144;

	/// <summary>What the pass draws into beside the depth. Cameras of one size share it, as each is done before the next begins.</summary>
	private sealed class Targets : IDisposable
	{
		public readonly (int Width, int Height, int Samples) Size;
		public readonly TextureViewId Normal, Motion;
		public bool Used;
		private readonly RenderDevice _device;
		private readonly TextureId _normal, _motion;

		/// <summary>False when the GPU refused any of it, which was reported.</summary>
		public bool IsUsable => Normal.IsNotNull && Motion.IsNotNull;

		public Targets(RenderDevice device, (int Width, int Height, int Samples) size)
		{
			(_device, Size) = (device, size);
			(_normal, Normal) = Make("prepass normal", NormalFormat);
			if (Normal.IsNotNull)
				(_motion, Motion) = Make("prepass motion", MotionFormat);
		}

		private (TextureId, TextureViewId) Make(string label, TextureFormat format)
		{
			var texture = _device.CreateTexture(label, new(Size.Width, Size.Height, format, TextureUsage.Target | TextureUsage.Sampled, Samples: Size.Samples));
			return (texture, _device.CreateView($"{label} view", texture, new(format)));
		}

		public void Dispose()
		{
			_device.Release(Normal);
			_device.Release(_normal);
			_device.Release(Motion);
			_device.Release(_motion);
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly Handle<Shader> _skyShader;
	private readonly int _skyLayout;
	private readonly GpuBuffer<Uniform> _uniforms = new("prepass uniforms", BufferUsage.Uniform);
	private BufferId _bound;
	private BindGroupId _group;
	private readonly List<CameraRecord> _records = [];
	// Goes on by one for each frame, and by two after one that did not reach the GPU. From 1 on, so that no frame has 0 as its last, also when others were drawn before this was there.
	private uint _frame = 1, _sent;
	private bool _isLost;
	private readonly List<(ulong Camera, PrepassView Effects)> _wanted = [];
	private readonly List<PrepassView> _views = [];
	private readonly List<Targets> _targets = [];
	private bool _reportedDevice, _reportedOcclusion, _reportedTaa, _reportedReflections, _reportedCompute, _reportedHiding;
	private readonly GpuCulling _culling;

	private Prepasses(RenderApp render, Handle<Shader> skyShader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_culling = render.App.GetResource<GpuCulling>();
		_skyShader = skyShader;
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		Layout = _device.CreateLayout("prepass", [new(0, BindingKind.Uniform, ShaderStages.Fragment, UniformSize, HasOffset: true)]);
		_skyLayout = _pipelines.AddLayout([Layout]);
	}

	/// <summary>Of <c>@group(3)</c> in the prepass.</summary>
	public BindGroupLayoutId Layout { get; private set; }

	/// <summary>The number of the frame: one more than that of the last, or two when that did not reach the GPU. Good after <see cref="PrepassSets.Wanted"/>.</summary>
	public uint Frame => _frame;

	/// <summary>Whether some camera of the frame has an effect that is on.</summary>
	public bool IsWanted => _wanted.Count > 0;

	/// <summary>Whether a camera with <see cref="OcclusionCulling"/> draws the prepass a second time: what the first did not have though it is not hidden.</summary>
	public bool IsLate { get; private set; }

	/// <summary>Of a camera, by its index in <see cref="ExtractedViews"/>.</summary>
	public ref readonly PrepassView this[int view] => ref CollectionsMarshal.AsSpan(_views)[view];

	/// <summary>Brings the effects of the game's cameras to the renderer, and draws the prepass.</summary>
	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::motion", Source = MotionShader });
		render.Own(new Prepasses(render, shaders.Add(new() { ImportName = "tinyecs::prepass_sky", Source = SkyShader })));
		app.ConfigureSets(PrepassSets.Wanted, PrepassSets.Remembered).Chain();
		app.AddSystem((
				Query<View<Camera, Msaa, ScreenSpaceAmbientOcclusion, TemporalAntiAliasing, MotionBlur, DepthOfField, VolumetricFog, ScreenSpaceReflections>,
					Filter<Optional<Msaa>, Optional<ScreenSpaceAmbientOcclusion>, Optional<TemporalAntiAliasing>, Optional<MotionBlur>, Optional<DepthOfField>, Optional<VolumetricFog>, Optional<ScreenSpaceReflections>>> cameras,
				Query<View<InheritedVisibility>, With<ForwardDecal>> decals, Query<Empty, With<OcclusionCulling>> hiding, Commands commands, RenderRes<Prepasses> prepasses) => prepasses.Value.Extract(cameras, decals, hiding, commands))
			.InStage(RenderStages.Extract).InSet(PrepassSets.Wanted).Build();
		app.AddSystem((
				Query<Data<Read<GlobalTransform>, Read<InheritedVisibility>, PreviousTransform>, With<Mesh3d>> meshes,
				RenderRes<Prepasses> prepasses) => prepasses.Value.Remember(meshes))
			.InStage(RenderStages.Extract).InSet(PrepassSets.Remembered).Build();
		render.App.AddSystem((Res<Prepasses> prepasses, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<TemporalRender> temporal)
				=> prepasses.Value.Prepare(views.Value.Views, textures.Value, temporal.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Cameras).After(ViewSets.Kept).InSet(PrepassSets.Prepared).Build();
		render.App.AddSystem((Res<Prepasses> prepasses, Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<ViewUniforms> uniforms,
				Res<RenderPhases> phases, Res<PassState> state)
				=> prepasses.Value.Draw(current.Value.Index, views.Value.Views, textures.Value, uniforms.Value, phases.Value, state.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Prepass).InSet(PrepassSets.Drawn).Build();
		render.App.ConfigureSets(EffectSets.Transparency, EffectSets.Fog, EffectSets.Temporal, EffectSets.MotionBlur, EffectSets.DepthOfField).Chain().InSet(Core3dSets.PostProcess).Before(BloomSets.Bloom);
	}

	private void Extract(
		Query<View<Camera, Msaa, ScreenSpaceAmbientOcclusion, TemporalAntiAliasing, MotionBlur, DepthOfField, VolumetricFog, ScreenSpaceReflections>,
			Filter<Optional<Msaa>, Optional<ScreenSpaceAmbientOcclusion>, Optional<TemporalAntiAliasing>, Optional<MotionBlur>, Optional<DepthOfField>, Optional<VolumetricFog>, Optional<ScreenSpaceReflections>>> cameras,
		Query<View<InheritedVisibility>, With<ForwardDecal>> decals, Query<Empty, With<OcclusionCulling>> hiding, Commands commands)
	{
		var hasDecals = false;
		foreach (var (_, shown) in decals)
			hasDecals |= shown.Ref.Value;
		_isLost = _images.FramesSent == _sent;
		_sent = _images.FramesSent;
		_frame += _isLost ? 2u : 1;
		_wanted.Clear();
		_culling.ForgetRefused(hiding);
		foreach (var (entity, camera, msaa, occlusion, taa, motionBlur, depthOfField, fog, reflections) in cameras)
		{
			if (!camera.Ref.Is3d || !camera.Ref.Draws)
				continue;
			PrepassView effects = new()
			{
				Occlusion = occlusion.IsValid() && occlusion.Ref.IsOn ? occlusion.Ref : null,
				HasTaa = taa.IsValid(),
				MotionBlur = motionBlur.IsValid() && motionBlur.Ref.IsOn ? motionBlur.Ref : null,
				// An orthographic view has no lens.
				DepthOfField = depthOfField.IsValid() && depthOfField.Ref.IsOn && camera.Ref.ClipFromView.M34 != 0 ? depthOfField.Ref : null,
				Hides = hiding.Contains(entity.Ref),
				Fog = fog.IsValid() && fog.Ref.IsOn ? fog.Ref : null,
				Reflections = reflections.IsValid() && reflections.Ref.IsOn ? reflections.Ref : null,
				HasDecals = hasDecals,
			};
			if (effects.Hides && !(_device.CanPrepass && _device.DrawsIndirectly))
			{
				if (!_reportedHiding)
					_device.Errors.Add("cameras", $"This GPU cannot find in compute shaders what is drawn, which {nameof(OcclusionCulling)} needs: it is left out, and what is hidden is drawn too.");
				_reportedHiding = true;
			}
			effects.Hides &= _culling.CanHide && !_culling.IsHidingRefused(entity.Ref);
			if (_device.CanPrepass && (!msaa.IsValid() || msaa.Ref != Msaa.Off))
			{
				if (effects.Occlusion is not null)
					ReportSamples(nameof(ScreenSpaceAmbientOcclusion), ref _reportedOcclusion);
				if (effects.HasTaa)
					ReportSamples(nameof(TemporalAntiAliasing), ref _reportedTaa);
				if (effects.Reflections is not null)
					ReportSamples(nameof(ScreenSpaceReflections), ref _reportedReflections);
				(effects.Occlusion, effects.HasTaa, effects.Reflections) = (null, false, null);
			}
			if (_device.CanPrepass && !_device.CanCompute && effects.Occlusion is not null)
			{
				if (!_reportedCompute)
					_device.Errors.Add("cameras", $"This GPU has no compute shaders, which {nameof(ScreenSpaceAmbientOcclusion)} needs: it is left out.");
				(_reportedCompute, effects.Occlusion) = (true, null);
			}
			if (effects.Occlusion is null && !effects.HasTaa && effects.MotionBlur is null && effects.DepthOfField is null && effects.Fog is null && effects.Reflections is null && !effects.HasDecals && !effects.Hides)
				continue;
			if (_device.CanPrepass)
			{
				if (effects.HasTaa && taa.Ref.Reset)
				{
					effects.IsReset = true;
					commands.Entity(entity.Ref).Insert(taa.Ref with { Reset = false });
				}
				_wanted.Add((entity.Ref, effects));
				continue;
			}
			if (!_reportedDevice)
				_device.Errors.Add("cameras", $"This GPU cannot draw the prepass that {nameof(ScreenSpaceAmbientOcclusion)}, {nameof(TemporalAntiAliasing)}, {nameof(MotionBlur)}, {nameof(DepthOfField)}, {nameof(VolumetricFog)}, {nameof(ScreenSpaceReflections)} and {nameof(ForwardDecal)} need: they are left out.");
			_reportedDevice = true;
		}
	}

	private void ReportSamples(string effect, ref bool reported)
	{
		if (!reported)
			_device.Errors.Add("cameras", $"{effect} needs a camera with {nameof(Msaa)}.{nameof(Msaa.Off)}: insert that beside it. It is left out until then.");
		reported = true;
	}

	/// <summary>Where a mesh was in the last frame; where it is when that is not known, or is nowhere.</summary>
	public Matrix4x4 Before(in PreviousTransform previous, in Matrix4x4 world)
		=> previous.Frame == _frame - 1 && previous.World * 0 == default(Matrix4x4) ? previous.World : world;

	private void Remember(Query<Data<Read<GlobalTransform>, Read<InheritedVisibility>, PreviousTransform>, With<Mesh3d>> meshes)
	{
		if (!IsWanted)
			return;
		foreach (var (_, world, shown, previous) in meshes)
		{
			// Not of a hidden one: it may be shown again elsewhere.
			if (shown.Ref.Value.Value)
				previous.Ref = new() { World = world.Ref.Value.Value, Frame = _frame };
		}
	}

	private void Prepare(List<ExtractedView> views, CameraTextures cameras, TemporalRender temporal)
	{
		_culling.BeginFrame();
		for (var i = _records.Count - 1; i >= 0; i--)
		{
			var record = _records[i];
			if (_isLost || !record.WasDrawn)
			{
				record.Release(_device);
				_records.RemoveAt(i);
			}
			record.WasDrawn = false;
		}
		_views.Clear();
		_uniforms.Clear();
		var all = CollectionsMarshal.AsSpan(views);
		foreach (ref var view in all)
		{
			var effects = EffectsOf(view);
			if (effects.Record is not null)
				effects = Of(ref view, effects, cameras, temporal);
			_views.Add(effects);
			if (IsWanted)
				_uniforms.Add(new() { ClipFromWorld = view.ClipFromWorld, PreviousClipFromWorld = effects.Record?.PreviousClipFromWorld ?? default, MipBias = effects.MipBias });
		}
		_uniforms.Upload(_device);
		if (_bound != _uniforms.Buffer)
		{
			_device.Release(_group);
			_bound = _uniforms.Buffer;
			_group = _bound.IsNull ? default : _device.CreateBindGroup("prepass", Layout, [new(0, _bound, size: UniformSize)]);
		}
		for (var i = 0; _group.IsNull && i < all.Length; i++)
			(_views[i], all[i].HasPrepass, all[i].Jitter) = (default, false, default);
		FreeUnused();
	}

	private PrepassView EffectsOf(in ExtractedView view)
	{
		foreach (ref readonly var wanted in CollectionsMarshal.AsSpan(_wanted))
		{
			if (wanted.Camera == view.Camera)
				return wanted.Effects with { Record = RecordOf(view, wanted.Effects.IsReset) };
		}
		return default;
	}

	private CameraRecord RecordOf(in ExtractedView view, bool isReset)
	{
		CameraRecord? record = null;
		foreach (var there in _records)
		{
			if (there.Camera == view.Camera)
				record = there;
		}
		if (record is null)
			_records.Add(record = new() { Camera = view.Camera });
		var size = (view.Viewport.Width, view.Viewport.Height);
		// No picture has a size of 0, so this is so for one just made.
		record.IsNew = record.Size != size || record.IsHdr != view.IsHdr || isReset;
		record.Frame = record.IsNew ? 0 : record.Frame + 1;
		record.Mixed = record.IsNew || !record.WasMixed ? 0 : record.Mixed + 1;
		record.PreviousClipFromWorld = record.IsNew ? view.ClipFromWorld : record.ClipFromWorld;
		if (record.Size != size)
			record.ReleaseHistory(_device);
		(record.ClipFromWorld, record.Size, record.IsHdr, record.WasMixed) = (view.ClipFromWorld, size, view.IsHdr, false);
		return record;
	}

	private PrepassView Of(ref ExtractedView view, in PrepassView effects, CameraTextures cameras, TemporalRender temporal)
	{
		var targets = Get((view.Viewport.Width, view.Viewport.Height, view.Samples));
		if (!targets.IsUsable)
			return default;
		// Before its texture is asked for: only one with it has a depth that can be read.
		view.HasPrepass = true;
		var picture = cameras.Get(view);
		if (!picture.IsUsable)
		{
			// Perhaps one without is to be had.
			view.HasPrepass = false;
			return default;
		}
		if (!effects.HasTaa)
			effects.Record.ReleaseHistory(_device);
		var hasTaa = effects.HasTaa && temporal.CanDraw(picture, effects.Record);
		if (hasTaa)
			view.Jitter = TemporalRender.JitterOf(effects.Record);
		if (!effects.Hides)
			effects.Record.ReleasePyramid();
		var pyramid = effects.Record.Pyramid = effects.Hides ? _culling.PyramidOf(view.Camera, effects.Record.Pyramid, targets.Size is var (width, height, _) ? (width, height) : default, picture.Depth, view.Samples) : null;
		if (pyramid is not null)
			(pyramid.Before, pyramid.Now) = (pyramid.Now, view.Jittered(view.ClipFromWorld));
		return effects with
		{
			Exists = true,
			Normal = targets.Normal,
			Motion = targets.Motion,
			Depth = picture.Depth,
			Samples = view.Samples,
			Format = picture.Format,
			HasTaa = hasTaa,
			Hides = pyramid is not null,
		};
	}

	private Targets Get((int, int, int) size)
	{
		foreach (var targets in _targets)
		{
			if (targets.Size == size)
			{
				targets.Used = true;
				return targets;
			}
		}
		var added = new Targets(_device, size) { Used = true };
		_targets.Add(added);
		return added;
	}

	private void FreeUnused()
	{
		for (var i = _targets.Count - 1; i >= 0; i--)
		{
			if (!_targets[i].Used)
			{
				_targets[i].Dispose();
				_targets.RemoveAt(i);
				continue;
			}
			_targets[i].Used = false;
		}
	}

	/// <summary>Sets what the shaders of the prepass read of a view.</summary>
	public void Bind(PassState pass, int group, int view) => pass.SetBindGroup(group, _group, (uint)(view * sizeof(Uniform)));

	private void Draw(int index, List<ExtractedView> views, CameraTextures textures, ViewUniforms uniforms, RenderPhases phases, PassState state)
	{
		ref readonly var view = ref this[index];
		if (!view.Exists)
			return;
		var pass = Begin(index, uniforms, phases, state);
		if (view.Hides && _culling.Hides(index))
		{
			pass.End();
			_culling.HideLate(index, view);
			IsLate = true;
			pass = Begin(index, uniforms, phases, state);
			IsLate = false;
		}
		// It blends nothing over the normals, and passes only where the depth is still 0.
		if (_pipelines.TryGet(new(_skyShader, _skyShader, 0, _skyLayout, NormalFormat, view.Samples, BlendMode.BlendWithDepth, Second: MotionFormat), out var sky))
		{
			state.SetPipeline(sky);
			Bind(state, 0, index);
			state.Draw(3, 1, 0);
		}
		pass.End();
		view.Record.WasDrawn = true;
		textures.Get(views[index]).HasDepth = true;
	}

	private PassEncoder Begin(int index, ViewUniforms uniforms, RenderPhases phases, PassState state)
	{
		ref readonly var view = ref this[index];
		var pass = _device.BeginPass("prepass", new(view.Normal, IsLate ? LoadOp.Load : LoadOp.Clear, Depth: view.Depth, KeepDepth: true, LoadDepth: IsLate, Second: view.Motion));
		state.Begin(pass);
		uniforms.Bind(state, index);
		var renderPass = new RenderPass(state, NormalFormat, view.Samples, isPrepass: true);
		phases.DrawPrepass(ref renderPass, index, _device.Errors);
		return pass;
	}

	public void Dispose()
	{
		foreach (var targets in _targets)
			targets.Dispose();
		_targets.Clear();
		foreach (var record in _records)
			record.Release(_device);
		_records.Clear();
		_device.Release(_group);
		_group = default;
		_uniforms.Dispose();
		_device.Release(Layout);
		Layout = default;
	}
}
