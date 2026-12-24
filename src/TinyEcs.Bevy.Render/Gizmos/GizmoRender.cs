using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Draws what <see cref="Gizmos{T}"/> collected, in the pass of each camera, after all else. <see cref="RenderPlugin"/> adds it.</summary>
internal struct GizmoPlugin : IPlugin
{
	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		if (!app.HasResource<GizmoConfigStore>())
			app.AddResource(new GizmoConfigStore());

		app.AddSystem((Query<View<Aabb, GlobalTransform, ViewVisibility>> boxes, Query<View<Bounds2d, GlobalTransform, ViewVisibility>> rectangles,
				Gizmos<AabbGizmoConfigGroup> gizmos, Gizmos<AabbGizmoConfigGroup> gizmos2d, Res<GizmoConfigStore> store)
				=> AabbGizmoConfigGroup.Draw(boxes, rectangles, gizmos, gizmos2d, store.Value))
			.InStage(Stage.PostUpdate).After(VisibilitySystems.Check).Build();

		render.App.AddResource(new ExtractedGizmos());
		render.Own(new GizmoDrawer(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::gizmos", Source = GizmoDrawer.ShaderSource })));
		app.AddSystem((ResMut<GizmoConfigStore> store, RenderRes<ExtractedGizmos> extracted) => extracted.Value.Extract(store.Value))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<GizmoDrawer> drawer, Res<ExtractedGizmos> gizmos, Res<ExtractedViews> views, Res<RenderPhases> phases)
				=> drawer.Value.Queue(gizmos.Value, views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem((Res<GizmoDrawer> drawer, Res<ExtractedGizmos> gizmos) => drawer.Value.Upload(gizmos.Value))
			.InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}
}

/// <summary>Lines that follow each other and are drawn alike.</summary>
internal struct GizmoRun
{
	/// <summary>In <see cref="ExtractedGizmos.Lines"/>.</summary>
	public int First, Count;
	public float Width, DepthBias;
	public RenderLayers Layers;
	public GizmoCameras Cameras;
	public GizmoConfig Config;
}

/// <summary>Resource of the render app: the lines of the frame.</summary>
internal sealed class ExtractedGizmos
{
	public readonly List<GizmoLine> Lines = [];
	public readonly List<GizmoRun> Runs = [];

	/// <summary>Takes them out of the store.</summary>
	public void Extract(GizmoConfigStore store)
	{
		Lines.Clear();
		Runs.Clear();
		var written = store.TakeWritten();
		foreach (var lines in written)
		{
			var config = lines.Config;
			// It may have been turned off after they were written.
			if (store.Enabled && config.Enabled && config.Line.Width > 0)
			{
				if (Runs.Count == 0 || Runs[^1].Config != config || Runs[^1].Cameras != lines.Cameras)
					Runs.Add(new() { First = Lines.Count, Width = config.Line.Width, DepthBias = config.DepthBias, Layers = config.RenderLayers, Cameras = lines.Cameras, Config = config });
				CollectionsMarshal.AsSpan(Runs)[^1].Count += lines.Items.Count;
				Lines.AddRange(lines.Items);
			}
			lines.Items.Clear();
		}
		written.Clear();
	}
}

/// <summary>Resource of the render app: draws the lines, each as two triangles as wide as the camera shows them.</summary>
internal sealed unsafe class GizmoDrawer : IDrawer, IDisposable
{
	public const string ShaderSource = """
		#import tinyecs::view
		struct Gizmos {
			// Of the picture, in pixels.
			size: vec2f,
			width: f32,
			depth_bias: f32,
		}
		@group(1) @binding(0) var<uniform> gizmos: Gizmos;

		struct Varyings {
			@builtin(position) position: vec4f,
			@location(0) @interpolate(flat) color: vec4f,
		}

		@vertex fn vertex(@builtin(vertex_index) i: u32, @location(0) start: vec3f, @location(1) end: vec3f, @location(2) color: vec4f) -> Varyings {
			var corners = array(vec2f(0, -1), vec2f(1, -1), vec2f(1, 1), vec2f(0, -1), vec2f(1, 1), vec2f(0, 1));
			let corner = corners[i];
			var a = view.clip_from_world * vec4f(start, 1);
			var b = view.clip_from_world * vec4f(end, 1);

			// The part before the near plane, where z is w: behind it there is no place on the picture to go from. Each end is cut from the ends as they were.
			let before_a = a.w - a.z;
			let before_b = b.w - b.z;
			if (before_a < 0 && before_b < 0) {
				return Varyings(vec4f(0, 0, 0, 1), vec4f(0));
			}
			var cut = mix(a, b, before_a / (before_a - before_b));
			cut.w = cut.z; // as it is there: of a very long line the mix is far off
			a = select(a, cut, before_a < 0);
			b = select(b, cut, before_b < 0);

			// In pixels from the middle.
			let half = gizmos.size / 2;
			let along = (b.xy / b.w - a.xy / a.w) * half;
			let length = length(along);
			let across = select(vec2f(0), vec2f(-along.y, along.x) / length, length > 0);
			let width = max(gizmos.width, 1);
			var position = select(a, b, corner.x > 0);
			position += vec4f(across * corner.y * width / 2 / half * position.w, 0, 0);
			if (gizmos.depth_bias >= 0) {
				position.z *= 1 - gizmos.depth_bias;
			} else if (gizmos.depth_bias <= -1) {
				position.z = position.w;
			} else {
				position.z = min(position.w * pow(max(position.z / position.w, 1e-30), 1 + gizmos.depth_bias), position.w);
			}
			let alpha = saturate(color.a) * min(gizmos.width, 1);
			return Varyings(position, vec4f(color.rgb * alpha, alpha));
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			return in.color;
		}
		""";

	[StructLayout(LayoutKind.Sequential)]
	private struct Uniform
	{
		public Vector2 Size;
		public float Width, DepthBias;
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly BindGroups _groups;
	private readonly BindGroupLayoutId _viewLayout;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer;
	private readonly GpuBuffer<GizmoLine> _instances = new("gizmos", BufferUsage.Vertex);
	private readonly BindGroupShape _shape = new("gizmos");
	// One for each run in each view that shows it, and which lines those are.
	private readonly List<BoundGroup> _bound = [];
	private readonly List<(int First, int Count)> _draws = [];
	private int? _pipelineLayout;

	public GizmoDrawer(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_groups = render.App.GetResource<BindGroups>();
		_viewLayout = render.App.GetResource<ViewUniforms>().Layout;
		_shader = shader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	public void Queue(ExtractedGizmos gizmos, List<ExtractedView> views, RenderPhases phases)
	{
		_draws.Clear();
		if (gizmos.Runs.Count == 0)
			return;
		for (var view = 0; view < views.Count; view++)
		{
			ref readonly var camera = ref CollectionsMarshal.AsSpan(views)[view];
			foreach (ref readonly var run in CollectionsMarshal.AsSpan(gizmos.Runs))
			{
				if (!camera.Layers.Intersects(run.Layers) || run.Cameras == (camera.Is3d ? GizmoCameras.Only2d : GizmoCameras.Only3d))
					continue;
				var number = _draws.Count;
				if (number == _bound.Count)
					_bound.Add(new());
				_groups.Begin().Uniform(0, new Uniform
				{
					Size = new(camera.Viewport.Width, camera.Viewport.Height),
					Width = MathF.Min(run.Width, 1 << 14),
					DepthBias = camera.Is3d ? run.DepthBias : -1,
				});
				if (!_groups.End(_shape, _bound[number]))
					continue;
				_draws.Add((run.First, run.Count));
				// The last of the pass, in the order they were added.
				phases[view].Transparent.Add(new() { Z = float.PositiveInfinity, Group = (ulong)number, Drawer = _drawer, Instance = number });
			}
		}
	}

	public void Upload(ExtractedGizmos gizmos)
	{
		_instances.Clear();
		if (_draws.Count == 0)
			return;
		CollectionsMarshal.AsSpan(gizmos.Lines).CopyTo(_instances.AddRange(gizmos.Lines.Count));
		_instances.Upload(_device);
	}

	/// <summary>Nothing: the lines are there already, once for all views.</summary>
	public void Prepare(int view, Span<PhaseItem> run) { }

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		_pipelineLayout ??= _pipelines.AddLayout([_viewLayout, _shape.Layout], new VertexBuffer(sizeof(GizmoLine), PerInstance: true,
			[new(VertexFormat.Float32x3, 0, 0), new(VertexFormat.Float32x3, 12, 1), new(VertexFormat.Float32x4, 24, 2)]));
		if (_instances.Buffer.IsNull || !_pipelines.TryGet(new(_shader, _shader, 0, _pipelineLayout.Value, pass.Format, pass.Samples, BlendMode.BlendWithDepth), out var pipeline))
			return;
		pass.State.SetPipeline(pipeline);
		pass.State.SetVertexBuffer(0, _instances.Buffer);
		foreach (ref readonly var item in batch)
		{
			pass.State.SetBindGroup(1, _bound[item.Instance].Group);
			pass.State.Draw(6, _draws[item.Instance].Count, _draws[item.Instance].First);
		}
	}

	public void Dispose()
	{
		foreach (var bound in _bound)
			bound.Dispose();
		_shape.Dispose();
		_instances.Dispose();
	}
}
