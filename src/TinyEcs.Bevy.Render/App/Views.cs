using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>An active camera of the frame.</summary>
public struct ExtractedView
{
	/// <summary>The camera entity, in the game's world.</summary>
	public ulong Camera;
	/// <summary>Its <see cref="Camera.Order"/>.</summary>
	public int Order;
	/// <summary>Whether it is a <see cref="Camera3d"/>: then nothing of 2D is drawn, and <see cref="RenderSteps.Core3d"/> runs.</summary>
	public bool Is3d;
	/// <summary>From the world to clip space, for row vectors.</summary>
	public Matrix4x4 ClipFromWorld;
	/// <summary>From the world to the camera's space, for row vectors.</summary>
	public Matrix4x4 ViewFromWorld;
	/// <summary>Whether it mirrors what it shows, by a negative scale: fronts go round the other way then.</summary>
	internal bool Mirrored;
	/// <summary>Where the camera is.</summary>
	public Vector3 WorldPosition;
	/// <summary>The rectangle of the world around what it shows, for 2D; without end for a perspective.</summary>
	public Rect WorldArea;
	/// <summary>What it shows, for 3D.</summary>
	internal Frustum Frustum;
	/// <summary>From the camera's space to clip space, and to the world.</summary>
	internal Matrix4x4 ClipFromView, WorldFromView;
	/// <summary>What light is multiplied by: <c>2^-Ev100 / 1.2</c> of its <see cref="Render.Exposure"/>.</summary>
	public float Exposure;
	/// <summary>Whether it has <see cref="Hdr"/>: it draws light into a <see cref="TextureFormat.Rgba16Float"/>, and the last pass applies <see cref="Tonemapping"/>.</summary>
	public bool IsHdr;
	/// <summary>The component; <see cref="Tonemapping.None"/> without one.</summary>
	public Tonemapping Tonemapping;
	/// <summary>The component; <c>default</c>, which has no glow, without one or without <see cref="Hdr"/>.</summary>
	internal Bloom Bloom;
	/// <summary>The component; <c>default</c>, which is not enabled, without one.</summary>
	internal Fxaa Fxaa;
	/// <summary>Null without one.</summary>
	internal SmaaPreset? Smaa;
	/// <summary>Its <see cref="ContrastAdaptiveSharpening.Strength"/> is 0 without one.</summary>
	internal ContrastAdaptiveSharpening Sharpening;
	/// <summary>What else its last pass does. Nothing without <see cref="Hdr"/>.</summary>
	internal FinalEffects Final;
	/// <summary>Whether there is a prepass for it. Settled in <see cref="ViewSets.Cameras"/>.</summary>
	internal bool HasPrepass;
	/// <summary>
	/// How far what it draws is moved in clip space, by less than a pixel, for TAA: another way in each frame, and none without it. Settled in <see cref="ViewSets.Cameras"/>. No matrix here has it:
	/// whoever draws, or reads the depth of what was drawn, asks <see cref="Jittered"/>.
	/// </summary>
	internal Vector2 Jitter;
	/// <summary>How often the picture so far is given to what shows it, such as glass. Settled in <see cref="ViewSets.Upload"/>.</summary>
	internal int TransmissionSteps;
	/// <summary>The part of the target it draws to, within the target.</summary>
	public Viewport Viewport;
	/// <summary>What it draws to.</summary>
	public RenderTarget Target;
	/// <summary>What it is filled with first.</summary>
	public ClearColorConfig Clear;
	/// <summary>The layers it draws.</summary>
	public RenderLayers Layers;
	/// <summary>Samples per pixel, 1 or 4.</summary>
	public int Samples;

	internal int Spawned;

	/// <summary><see cref="ClipFromWorld"/> or <see cref="ClipFromView"/>, with the <see cref="Jitter"/>.</summary>
	internal readonly Matrix4x4 Jittered(Matrix4x4 clip)
	{
		// Times w, by which it is divided: 1 in an orthographic view.
		(clip.M11, clip.M12) = (clip.M11 + Jitter.X * clip.M14, clip.M12 + Jitter.Y * clip.M14);
		(clip.M21, clip.M22) = (clip.M21 + Jitter.X * clip.M24, clip.M22 + Jitter.Y * clip.M24);
		(clip.M31, clip.M32) = (clip.M31 + Jitter.X * clip.M34, clip.M32 + Jitter.Y * clip.M34);
		(clip.M41, clip.M42) = (clip.M41 + Jitter.X * clip.M44, clip.M42 + Jitter.Y * clip.M44);
		return clip;
	}
}

/// <summary>Resource of the render app: the views of the frame, in the order they are drawn.</summary>
public sealed class ExtractedViews
{
	/// <summary>By order, then by when the camera was spawned.</summary>
	public List<ExtractedView> Views = [];

	/// <summary>The <see cref="Render.ClearColor"/> resource, as <see cref="Premultiplied"/> gives it.</summary>
	internal Vector4 ClearColor;
	/// <summary>The same for what has <see cref="GpuImage.IsUi"/>: sRGB values times alpha.</summary>
	internal Vector4 ClearColorOfUi;

	/// <summary>The index of the last one that draws to an image; -1 when none does.</summary>
	internal int LastOf(Handle<Image> target)
	{
		for (var i = Views.Count - 1; i >= 0; i--)
		{
			if (Views[i].Target.Image == target)
				return i;
		}
		return -1;
	}

	internal static Vector4 Premultiplied(Color color)
	{
		var linear = color.ToLinear();
		return new(linear.AsVector3() * linear.W, linear.W);
	}

	internal Vector4 ClearOf(in ExtractedView view) => view.Clear.Kind switch
	{
		ClearColorConfig.Mode.None => default,
		ClearColorConfig.Mode.Custom => Premultiplied(view.Clear.Color),
		_ => ClearColor,
	};

	internal void Extract(
		Query<View<Camera, GlobalTransform, CameraSpawned, RenderLayers, Msaa, Exposure, Tonemapping, Bloom, Fxaa, Smaa, ContrastAdaptiveSharpening>,
			Filter<Optional<CameraSpawned>, Optional<RenderLayers>, Optional<Msaa>, Optional<Exposure>, Optional<Tonemapping>, Optional<Bloom>, Optional<Fxaa>, Optional<Smaa>, Optional<ContrastAdaptiveSharpening>>> cameras,
		Query<View<ColorGrading, DebandDither, AutoExposure, ChromaticAberration, Vignette, LensDistortion>,
			Filter<With<Hdr>, Optional<ColorGrading>, Optional<DebandDither>, Optional<AutoExposure>, Optional<ChromaticAberration>, Optional<Vignette>, Optional<LensDistortion>>> hdr, ClearColor clearColor)
	{
		var color = clearColor.Value;
		ClearColor = Premultiplied(color);
		ClearColorOfUi = new(color.R * color.A, color.G * color.A, color.B * color.A, color.A);
		Views.Clear();
		foreach (var (entity, cameraPtr, global, spawned, layers, msaa, exposure, tonemapping, bloom, fxaa, smaa, sharpening) in cameras)
		{
			ref readonly var camera = ref cameraPtr.Ref;
			if (!camera.Draws || camera.Kind == Camera.Marker.None)
				continue;
			var curve = tonemapping.IsValid() ? tonemapping.Ref : Tonemapping.None;
			FinalEffects final = default;
			var isHdr = hdr.TryGet(entity.Ref, out var effects);
			if (isHdr)
			{
				var (grading, dither, metering, aberration, vignette, distortion) = effects;
				if (aberration.IsValid() && aberration.Ref.IsOn)
					(final.On, final.Aberration) = (final.On | FinalParts.Aberration, aberration.Ref);
				if (vignette.IsValid() && vignette.Ref.IsOn)
					(final.On, final.Vignette) = (final.On | FinalParts.Vignette, vignette.Ref);
				if (distortion.IsValid() && distortion.Ref.IsOn)
					(final.On, final.Distortion) = (final.On | FinalParts.Distortion, distortion.Ref);
				// None that was given lets everything through. Without the component there is just no curve, as with a Camera2d.
				if (curve != Tonemapping.None || !tonemapping.IsValid())
				{
					if (grading.IsValid() && grading.Ref.IsOn)
						(final.On, final.Grading) = (final.On | FinalParts.Graded, grading.Ref);
					if (dither.IsValid() && dither.Ref == DebandDither.Enabled)
						final.On |= FinalParts.Dither;
					if (metering.IsValid() && metering.Ref.IsOn)
						final.On |= FinalParts.AutoExposure;
				}
			}
			// No material knows the later curves.
			isHdr |= curve is Tonemapping.AgX or Tonemapping.SomewhatBoringDisplayTransform or Tonemapping.KhronosPbrNeutral;
			Views.Add(new()
			{
				Camera = entity.Ref,
				Order = camera.Order,
				Is3d = camera.Is3d,
				ClipFromWorld = camera.ViewFromWorld * camera.ClipFromView,
				ViewFromWorld = camera.ViewFromWorld,
				ClipFromView = camera.ClipFromView,
				WorldFromView = global.Ref.Value,
				Mirrored = camera.ViewFromWorld.GetDeterminant() < 0,
				WorldPosition = global.Ref.Translation,
				WorldArea = camera.WorldArea,
				Frustum = camera.Frustum,
				Exposure = (exposure.IsValid() ? exposure.Ref : new()).Factor,
				IsHdr = isHdr,
				Tonemapping = curve,
				Final = final,
				Bloom = isHdr && bloom.IsValid() ? bloom.Ref : default,
				Fxaa = fxaa.IsValid() ? fxaa.Ref : default,
				Smaa = smaa.IsValid() ? smaa.Ref.Preset : null,
				Sharpening = sharpening.IsValid() ? sharpening.Ref : default,
				Viewport = camera.PhysicalViewport,
				Target = camera.Target,
				Clear = camera.ClearColor,
				Layers = layers.IsValid() ? layers.Ref : new(),
				Samples = msaa.IsValid() && msaa.Ref == Msaa.Off ? 1 : 4,
				Spawned = spawned.IsValid() ? spawned.Ref.Number : 0,
			});
		}
		Views.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Spawned.CompareTo(b.Spawned));
	}
}

/// <summary>A view that is no camera, such as a light's for its shadow map. For the fields see <see cref="ExtractedView"/>.</summary>
internal struct ExtraView
{
	public Matrix4x4 ClipFromWorld, ViewFromWorld;
	public Vector3 WorldPosition;

	public readonly bool Mirrored => ViewFromWorld.GetDeterminant() < 0;
}

/// <summary>
/// Resource of the render app: the views of the frame that are no cameras, filled in <see cref="ViewSets.Extra"/>. In
/// <see cref="ViewUniforms"/> and <see cref="RenderPhases"/> the first of them comes after the last camera.
/// </summary>
internal sealed class ExtraViews
{
	public readonly List<ExtraView> Views = [];
}

/// <summary>Resource of the render app: which of <see cref="ExtractedViews"/> <see cref="RenderSteps.Core2d"/> or <see cref="RenderSteps.Core3d"/> runs for.</summary>
public sealed class CurrentView
{
	/// <summary>Index of the view.</summary>
	public int Index;
}

/// <summary>Component of a camera: how many were spawned before it. An id does not tell, as it is used again.</summary>
internal struct CameraSpawned
{
	public int Number;
}

/// <summary>Resource of the render app: <c>@group(0)</c> of a camera's pass, one place per view: the cameras, then <see cref="ExtraViews"/>.</summary>
internal sealed unsafe class ViewUniforms : IDisposable
{
	public const string ShaderSource = """
		struct View {
			clip_from_world: mat4x4f,
			view_from_world: mat4x4f,
			world_position: vec3f,
			// What light is multiplied by.
			exposure: f32,
			// 0 none, 1 Reinhard, 2 Reinhard by luminance, 3 ACES fitted, 4 TonyMcMapface. 0 in a camera with Hdr too: its curve comes last.
			tonemapping: u32,
		}
		@group(0) @binding(0) var<uniform> view: View;
		""";

	// As far apart as every GPU takes the offsets. Its rows are what WGSL reads as columns, so a row vector times
	// the matrix here is the matrix times a column vector there.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Matrix4x4 ClipFromWorld, ViewFromWorld;
		public Vector3 WorldPosition;
		public float Exposure;
		public uint Tonemapping;
	}

	// Of View in the shader: a struct there ends at a multiple of 16.
	private const int ViewSize = 160;

	private readonly RenderDevice _device;
	private readonly ToneTable _table;
	private readonly GpuBuffer<Uniform> _uniforms = new("views", BufferUsage.Uniform);
	private BufferId _bound;
	private BindGroupId _group;

	/// <summary>The layout of the group, for <see cref="PipelineCache.AddLayout"/>.</summary>
	public BindGroupLayoutId Layout { get; private set; }

	public ViewUniforms(RenderDevice device, ToneTable table)
	{
		(_device, _table) = (device, table);
		Layout = device.CreateLayout("views", [new(0, BindingKind.Uniform, ShaderStages.Vertex | ShaderStages.Fragment, ViewSize, HasOffset: true)]);
	}

	/// <summary>False when the GPU refused it, which was reported: then no view can be drawn.</summary>
	public bool Upload(List<ExtractedView> views, List<ExtraView> extra)
	{
		_uniforms.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			_uniforms.Add(new()
			{
				ClipFromWorld = view.Jittered(view.ClipFromWorld),
				ViewFromWorld = view.ViewFromWorld,
				WorldPosition = view.WorldPosition,
				Exposure = view.Exposure,
				Tonemapping = view.IsHdr ? 0 : _table.CurveOf(view.Tonemapping),
			});
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(extra))
			_uniforms.Add(new() { ClipFromWorld = view.ClipFromWorld, ViewFromWorld = view.ViewFromWorld, WorldPosition = view.WorldPosition });
		_uniforms.Upload(_device);

		if (_uniforms.Buffer == _bound)
			return _uniforms.Count == 0 || _group.IsNotNull;
		ReleaseGroup();
		if (_uniforms.Buffer.IsNull)
			return false;
		_bound = _uniforms.Buffer;
		_group = _device.CreateBindGroup("views", Layout, [new(0, _bound, size: ViewSize)]);
		return _group.IsNotNull;
	}

	/// <summary>Sets <c>@group(0)</c> to a view.</summary>
	public void Bind(PassState pass, int view) => pass.SetView(_group, (uint)(view * sizeof(Uniform)));

	public void Dispose()
	{
		ReleaseGroup();
		_uniforms.Dispose();
		_device.Release(Layout);
		Layout = default;
	}

	private void ReleaseGroup()
	{
		_device.Release(_group);
		_group = default;
		_bound = default;
	}
}
