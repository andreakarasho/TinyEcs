using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

public enum QuadPhase { Opaque, AlphaMask, Transparent }

/// <summary>A rectangle of the world that <see cref="QuadPlugin"/> draws: what a plugin of the render app has to do, at its smallest.</summary>
public struct Quad
{
	public Vector2 Center, Size;
	public float Z, Turn;
	public Vector4 Color;
	public QuadPhase Phase;
	/// <summary>Draws with a shader of its own, instead of the plugin's.</summary>
	public Handle<Shader> Shader;
	/// <summary>The fragment shader, when that is another asset than <see cref="Shader"/>.</summary>
	public Handle<Shader> Fragment;
	public Handle<Image> Image;

	public Quad()
	{
		Size = new(16);
		Color = Vector4.One;
		Phase = QuadPhase.Transparent;
	}
}

public sealed class ExtractedQuads
{
	public readonly List<Quad> Quads = [];
}

public struct QuadPlugin : IPlugin
{
	public const string Vertex = """
		#import tinyecs::view
		struct Varyings { @builtin(position) position: vec4f, @location(0) color: vec4f, @location(1) uv: vec2f }
		@vertex fn vertex(@builtin(vertex_index) i: u32, @location(0) center: vec3f, @location(1) turn: f32, @location(2) size: vec2f, @location(3) color: vec4f) -> Varyings {
			let c = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1))[i];
			let p = (c - 0.5) * size;
			let r = vec2f(p.x * cos(turn) - p.y * sin(turn), p.x * sin(turn) + p.y * cos(turn));
			return Varyings(view.clip_from_world * vec4f(center.xy + r, center.z, 1), color, vec2f(c.x, 1 - c.y));
		}

		""";

	public const string Fragment = """
		@group(1) @binding(0) var<uniform> tint: vec4f;
		@group(1) @binding(1) var image: texture_2d<f32>;
		@group(1) @binding(2) var image_sampler: sampler;
		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let color = in.color * tint * textureSample(image, image_sampler, in.uv);
			return vec4f(color.rgb * color.a, color.a);
		}
		""";

	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		var shader = app.GetResource<Assets<Shader>>().Add(new Shader { Source = Vertex + Fragment });
		var white = app.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		var drawer = render.Own(new QuadDrawer(render, shader, white));
		render.App.AddResource(new ExtractedQuads());

		app.AddSystem((Query<Data<Quad>> quads, RenderRes<ExtractedQuads> extracted) =>
		{
			extracted.Value.Quads.Clear();
			foreach (var (_, quad) in quads)
				extracted.Value.Quads.Add(quad.Ref);
		}).InStage(RenderStages.Extract).Build();

		render.App.AddSystem((Res<ExtractedQuads> quads, Res<ExtractedViews> views, ResMut<RenderPhases> phases) => drawer.Queue(quads.Value, views.Value, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem(() => drawer.Upload()).InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}
}

public sealed unsafe class QuadDrawer : IDrawer, IDisposable
{
	[StructLayout(LayoutKind.Sequential)]
	private struct Instance
	{
		public Vector3 Center;
		public float Turn;
		public Vector2 Size;
		public Vector4 Color;
	}

	private readonly RenderApp _render;
	private readonly Handle<Shader> _shader;
	private readonly Handle<Image> _white;
	private readonly GpuBuffer<Instance> _instances = new("quads", BufferUsage.Vertex);
	private readonly BindGroupShape _shape = new("Quad");
	private readonly Dictionary<Handle<Image>, BoundGroup> _groups = [];
	private readonly int _drawer;
	private int _layout = -1;
	private List<Quad> _quads = [];

	public Handle<Shader> Shader => _shader;

	public QuadDrawer(RenderApp render, Handle<Shader> shader, Handle<Image> white)
	{
		(_render, _shader, _white) = (render, shader, white);
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	public void Queue(ExtractedQuads quads, ExtractedViews views, RenderPhases phases)
	{
		_quads = quads.Quads;
		_instances.Clear();
		for (var view = 0; view < views.Views.Count; view++)
		for (var i = 0; i < _quads.Count; i++)
		{
			var quad = _quads[i];
			var phase = quad.Phase switch
			{
				QuadPhase.Opaque => phases[view].Opaque,
				QuadPhase.AlphaMask => phases[view].AlphaMask,
				_ => phases[view].Transparent,
			};
			phase.Add(new() { Z = quad.Z, Drawer = _drawer, Group = (ulong)quad.Shader.Index << 32 | quad.Image.Index, Instance = i });
		}
	}

	public void Prepare(int view, Span<PhaseItem> run)
	{
		foreach (ref var item in run)
		{
			var quad = _quads[item.Instance];
			// The first index a batch draws with; its quad is read again there.
			item.Instance = _instances.Add(new() { Center = new(quad.Center, quad.Z), Turn = quad.Turn, Size = quad.Size, Color = quad.Color });
			Bind(quad.Image == default ? _white : quad.Image);
			_drawn[item.Instance] = quad;
		}
	}

	private readonly Dictionary<int, Quad> _drawn = [];

	public void Upload() => _instances.Upload(_render.Device);

	private void Bind(Handle<Image> image)
	{
		if (!_groups.TryGetValue(image, out var group))
			_groups.Add(image, group = new BoundGroup());
		var groups = _render.App.GetResource<BindGroups>();
		var builder = groups.Begin();
		builder.Uniform(0, Vector4.One);
		builder.Texture(1, image);
		builder.Sampler(2, image);
		groups.End(_shape, group);
		if (_layout < 0)
			_layout = _render.App.GetResource<PipelineCache>().AddLayout(
				[_render.App.GetResource<ViewUniforms>().Layout, _shape.Layout],
				new VertexBuffer(sizeof(Instance), PerInstance: true,
				[
					new(VertexFormat.Float32x3, 0, 0), new(VertexFormat.Float32, 12, 1),
					new(VertexFormat.Float32x2, 16, 2), new(VertexFormat.Float32x4, 24, 3),
				]));
	}

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var quad = _drawn[batch[0].Instance];
		var shader = quad.Shader == default ? _shader : quad.Shader;
		var key = new PipelineKey(shader, quad.Fragment == default ? shader : quad.Fragment, 0, _layout, pass.Format, pass.Samples,
			quad.Phase == QuadPhase.Transparent ? BlendMode.BlendWithDepth : BlendMode.Opaque);
		var group = _groups[quad.Image == default ? _white : quad.Image].Group;
		if (group.IsNull || _instances.Buffer.IsNull || !_render.App.GetResource<PipelineCache>().TryGet(key, out var pipeline))
			return;

		wgpuRenderPassEncoderSetPipeline(pass.Encoder, WgpuDevice.Native(pipeline));
		wgpuRenderPassEncoderSetBindGroup(pass.Encoder, 1, WgpuDevice.Native(group), 0, null);
		wgpuRenderPassEncoderSetVertexBuffer(pass.Encoder, 0, WgpuDevice.Native(_instances.Buffer), 0, WGPU_WHOLE_SIZE);
		wgpuRenderPassEncoderDraw(pass.Encoder, 6, (uint)batch.Length, 0, (uint)batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		_shape.Dispose();
		foreach (var group in _groups.Values)
			group.Dispose();
	}
}
