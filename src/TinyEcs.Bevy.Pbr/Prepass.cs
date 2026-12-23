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
	public bool HasTaa;
	public MotionBlur? MotionBlur;
	public DepthOfField? DepthOfField;
}

/// <summary>
/// Resource of the render app: draws what is opaque a first time for the cameras with an effect. The main pass goes on with the depth of that, so what is hidden is not lit.
/// </summary>
internal sealed class Prepasses(RenderDevice device) : IDisposable
{
	/// <summary>What the pipelines of the pass draw into.</summary>
	public const TextureFormat NormalFormat = TextureFormat.Rgb10a2Unorm, MotionFormat = TextureFormat.Rg16Float;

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

	private readonly List<(ulong Camera, PrepassView Effects)> _wanted = [];
	private readonly List<PrepassView> _views = [];
	private readonly List<Targets> _targets = [];
	private bool _reportedDevice, _reportedOcclusion, _reportedTaa;

	/// <summary>Whether some camera of the frame has an effect that is on.</summary>
	public bool IsWanted => _wanted.Count > 0;

	/// <summary>Of a camera, by its index in <see cref="ExtractedViews"/>.</summary>
	public ref readonly PrepassView this[int view] => ref CollectionsMarshal.AsSpan(_views)[view];

	/// <summary>Brings the effects of the game's cameras to the renderer, and draws the prepass.</summary>
	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.Own(new Prepasses(render.Device));
		app.AddSystem((
				Query<View<Camera, Msaa, ScreenSpaceAmbientOcclusion, TemporalAntiAliasing, MotionBlur, DepthOfField>,
					Filter<Optional<Msaa>, Optional<ScreenSpaceAmbientOcclusion>, Optional<TemporalAntiAliasing>, Optional<MotionBlur>, Optional<DepthOfField>>> cameras,
				RenderRes<Prepasses> prepasses) => prepasses.Value.Extract(cameras))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<Prepasses> prepasses, Res<ExtractedViews> views, Res<CameraTextures> textures) => prepasses.Value.Prepare(views.Value.Views, textures.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Cameras).After(ViewSets.Kept).Build();
		render.App.AddSystem((Res<Prepasses> prepasses, Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<ViewUniforms> uniforms,
				Res<RenderPhases> phases, Res<PassState> state)
				=> prepasses.Value.Draw(current.Value.Index, views.Value.Views, textures.Value, uniforms.Value, phases.Value, state.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Prepass).Build();
	}

	private void Extract(
		Query<View<Camera, Msaa, ScreenSpaceAmbientOcclusion, TemporalAntiAliasing, MotionBlur, DepthOfField>,
			Filter<Optional<Msaa>, Optional<ScreenSpaceAmbientOcclusion>, Optional<TemporalAntiAliasing>, Optional<MotionBlur>, Optional<DepthOfField>>> cameras)
	{
		_wanted.Clear();
		foreach (var (entity, camera, msaa, occlusion, taa, motionBlur, depthOfField) in cameras)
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
			};
			if (device.CanPrepass && (!msaa.IsValid() || msaa.Ref != Msaa.Off))
			{
				if (effects.Occlusion is not null)
					ReportSamples(nameof(ScreenSpaceAmbientOcclusion), ref _reportedOcclusion);
				if (effects.HasTaa)
					ReportSamples(nameof(TemporalAntiAliasing), ref _reportedTaa);
				(effects.Occlusion, effects.HasTaa) = (null, false);
			}
			if (effects.Occlusion is null && !effects.HasTaa && effects.MotionBlur is null && effects.DepthOfField is null)
				continue;
			if (device.CanPrepass)
			{
				_wanted.Add((entity.Ref, effects));
				continue;
			}
			if (!_reportedDevice)
				device.Errors.Add("cameras", $"This GPU cannot draw the prepass that {nameof(ScreenSpaceAmbientOcclusion)}, {nameof(TemporalAntiAliasing)}, {nameof(MotionBlur)} and {nameof(DepthOfField)} need: they are left out.");
			_reportedDevice = true;
		}
	}

	private void ReportSamples(string effect, ref bool reported)
	{
		if (!reported)
			device.Errors.Add("cameras", $"{effect} needs a camera with {nameof(Msaa)}.{nameof(Msaa.Off)}: insert that beside it. It is left out until then.");
		reported = true;
	}

	private void Prepare(List<ExtractedView> views, CameraTextures cameras)
	{
		_views.Clear();
		foreach (ref var view in CollectionsMarshal.AsSpan(views))
			_views.Add(Of(ref view, cameras));
		FreeUnused();
	}

	private PrepassView Of(ref ExtractedView view, CameraTextures cameras)
	{
		foreach (ref readonly var wanted in CollectionsMarshal.AsSpan(_wanted))
		{
			if (wanted.Camera != view.Camera)
				continue;
			var targets = Get((view.Viewport.Width, view.Viewport.Height, view.Samples));
			if (!targets.IsUsable)
				break;
			// Before its texture is asked for: only one with it has a depth that can be read.
			view.HasPrepass = true;
			var picture = cameras.Get(view);
			if (!picture.IsUsable)
			{
				// Perhaps one without is to be had.
				view.HasPrepass = false;
				break;
			}
			return wanted.Effects with { Exists = true, Normal = targets.Normal, Motion = targets.Motion, Depth = picture.Depth, Samples = view.Samples, Format = picture.Format };
		}
		return default;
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
		var added = new Targets(device, size) { Used = true };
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

	private void Draw(int index, List<ExtractedView> views, CameraTextures textures, ViewUniforms uniforms, RenderPhases phases, PassState state)
	{
		ref readonly var view = ref this[index];
		if (!view.Exists)
			return;
		var pass = device.BeginPass("prepass", new(view.Normal, LoadOp.Clear, Depth: view.Depth, KeepDepth: true, Second: view.Motion));
		state.Begin(pass);
		uniforms.Bind(state, index);
		var renderPass = new RenderPass(state, NormalFormat, view.Samples, isPrepass: true);
		phases.DrawPrepass(ref renderPass, index, device.Errors);
		pass.End();
		textures.Get(views[index]).HasDepth = true;
	}

	public void Dispose()
	{
		foreach (var targets in _targets)
			targets.Dispose();
		_targets.Clear();
	}
}
