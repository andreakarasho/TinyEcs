using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>An active camera of the frame.</summary>
public struct ExtractedView
{
	/// <summary>The camera entity, in the game's world.</summary>
	public ulong Camera;
	/// <summary>Its <see cref="Camera.Order"/>.</summary>
	public int Order;
	/// <summary>From the world to clip space, for row vectors.</summary>
	public Matrix4x4 ClipFromWorld;
	/// <summary>The rectangle of the world around what it shows.</summary>
	public Rect WorldArea;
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

	internal void Extract(Query<Data<Camera, CameraSpawned, RenderLayers, Msaa>, Filter<With<Camera2d>, Optional<CameraSpawned>, Optional<RenderLayers>, Optional<Msaa>>> cameras, ClearColor clearColor)
	{
		var color = clearColor.Value;
		ClearColor = Premultiplied(color);
		ClearColorOfUi = new(color.R * color.A, color.G * color.A, color.B * color.A, color.A);
		Views.Clear();
		foreach (var (entity, cameraPtr, spawned, layers, msaa) in cameras)
		{
			ref var camera = ref cameraPtr.Ref;
			if (!camera.Draws)
				continue;
			Views.Add(new()
			{
				Camera = entity.Ref,
				Order = camera.Order,
				ClipFromWorld = camera.ViewFromWorld * camera.ClipFromView,
				WorldArea = camera.WorldArea,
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

/// <summary>Resource of the render app: which of <see cref="ExtractedViews"/> <see cref="RenderSteps.Core2d"/> runs for.</summary>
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

/// <summary>Resource of the render app: <c>@group(0)</c> of a camera's pass, one place per view.</summary>
internal sealed unsafe class ViewUniforms : IDisposable
{
	public const string ShaderSource = """
		struct View { clip_from_world: mat4x4f }
		@group(0) @binding(0) var<uniform> view: View;
		""";

	// As far apart as every GPU takes the offsets. Its rows are what WGSL reads as columns, so a row vector times
	// the matrix here is the matrix times a column vector there.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Matrix4x4 ClipFromWorld;
	}

	private readonly RenderDevice _device;
	private readonly GpuBuffer<Uniform> _uniforms = new("views", WGPUBufferUsage.Uniform);
	private WGPUBuffer _bound;
	private WGPUBindGroup _group;

	/// <summary>The layout of the group, for <see cref="PipelineCache.AddLayout"/>.</summary>
	public WGPUBindGroupLayout Layout { get; private set; }

	public ViewUniforms(RenderDevice device)
	{
		_device = device;
		Layout = device.CreateLayout("views",
		[
			new()
			{
				binding = 0,
				visibility = WGPUShaderStage.Vertex | WGPUShaderStage.Fragment,
				buffer = new() { type = WGPUBufferBindingType.Uniform, hasDynamicOffset = true, minBindingSize = (ulong)sizeof(Matrix4x4) },
			},
		]);
	}

	/// <summary>False when the GPU refused it, which was reported: then no view can be drawn.</summary>
	public bool Upload(List<ExtractedView> views)
	{
		_uniforms.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			_uniforms.Add(new() { ClipFromWorld = view.ClipFromWorld });
		_uniforms.Upload(_device);

		if (_uniforms.Buffer == _bound)
			return views.Count == 0 || _group.IsNotNull;
		ReleaseGroup();
		if (_uniforms.Buffer.IsNull)
			return false;
		_bound = _uniforms.Buffer;
		_group = _device.CreateBindGroup("views", Layout, [new() { binding = 0, buffer = _bound, size = (ulong)sizeof(Matrix4x4) }]);
		return _group.IsNotNull;
	}

	/// <summary>Sets <c>@group(0)</c> to a view.</summary>
	public void Bind(PassState pass, int view) => pass.SetBindGroup(0, _group, (uint)(view * sizeof(Uniform)));

	public void Dispose()
	{
		ReleaseGroup();
		_uniforms.Dispose();
		if (Layout.IsNotNull)
			wgpuBindGroupLayoutRelease(Layout);
		Layout = default;
	}

	private void ReleaseGroup()
	{
		if (_group.IsNotNull)
			wgpuBindGroupRelease(_group);
		_group = default;
		_bound = default;
	}
}
