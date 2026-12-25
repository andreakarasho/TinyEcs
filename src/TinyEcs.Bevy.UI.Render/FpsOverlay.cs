using System.Globalization;
using TinyEcs.Bevy.Render;
using Color = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>What <see cref="FpsOverlayPlugin"/> shows, a resource: to change while the app runs.</summary>
public sealed class FpsOverlayConfig
{
	/// <summary>Font and size of the text. The graph is six times as wide as the size, and twice as high.</summary>
	public TextFont TextConfig = new() { Size = 32 };
	/// <summary>Colour of the text.</summary>
	public Color TextColor = Color.White;
	/// <summary>Whether the text shows. The graph has a switch of its own.</summary>
	public bool Enabled = true;
	/// <summary>How long a number stays, by the clock no pause stops.</summary>
	public TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(100);
	/// <summary>The graph under the text.</summary>
	public FrameTimeGraphConfig FrameTimeGraphConfig = FrameTimeGraphConfig.Target(60);
}

/// <summary>The graph of <see cref="FpsOverlayPlugin"/>: a bar for each of the last frames, the newest at the right. One that took long is higher, wider and more red.</summary>
public struct FrameTimeGraphConfig
{
	/// <summary>Whether it shows.</summary>
	public bool Enabled;
	/// <summary>With as few frames a second as this, or fewer, a bar has the full height and is red.</summary>
	public float MinFps;
	/// <summary>What the game should reach. At a fifth more a bar has no height.</summary>
	public float TargetFps;

	/// <summary>For a game that should reach so many frames a second, with half of it as <see cref="MinFps"/>.</summary>
	public static FrameTimeGraphConfig Target(float fps) => new() { Enabled = true, MinFps = fps / 2, TargetFps = fps };
}

/// <summary>
/// Shows how many frames there are in a second, and a graph of how long each took, in the top left corner over all of the UI. The pointer goes through it.
/// Add it after <see cref="UiRenderPlugin"/>. It measures with <see cref="FrameTimeDiagnosticsPlugin"/>, which it adds.
/// </summary>
public sealed class FpsOverlayPlugin : IPlugin
{
	/// <summary>The <see cref="GlobalZIndex"/> of it: what is to be over it has a greater one.</summary>
	public const int ZIndex = int.MaxValue - 32;

	/// <summary>What it shows. The resource later.</summary>
	public FpsOverlayConfig Config { get; init; } = new();

	private struct FpsText;

	private struct FpsGraph;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="UiRenderPlugin"/> yet.</exception>
	public void Build(App app)
	{
		if (!app.IsPluginAdded<UiRenderPlugin>())
			throw new InvalidOperationException("FpsOverlayPlugin shows a UI: add UiRenderPlugin before it.");
		app.AddPlugin(new FrameTimeDiagnosticsPlugin());
		app.AddResource(Config);
		// Without a renderer nothing is painted, and there is no graph.
		FrameTimeGraph? graph = null;
		if (app.HasResource<RenderApp>() && app.GetResource<RenderApp>() is { IsDisposed: false } render)
			graph = render.Own(new FrameTimeGraph(render.Device, render.App.GetResource<PipelineCache>(), app.GetResource<Assets<Shader>>(), app.GetResource<DiagnosticsStore>()));

		app.AddSystem((Commands commands) =>
		{
			var root = commands.Spawn()
				.Insert(new Node { PositionType = PositionType.Absolute, FlexDirection = FlexDirection.Column })
				.Insert(new GlobalZIndex(ZIndex))
				.Insert(new UiPointerEventsNone());
			commands.AddChild(root, commands.Spawn().Insert(new FpsText()).Insert(new Node()).Insert(new Text("FPS: ")).Insert(Config.TextConfig).Insert(new TextColor(Config.TextColor)).Insert(new UiPointerEventsNone()));
			commands.AddChild(root, commands.Spawn().Insert(new FpsGraph()).Insert(new Node()).Insert(new UiCustom { Data = graph }).Insert(new UiPointerEventsNone()));
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Res<FpsOverlayConfig> config, Res<DiagnosticsStore> store, Res<Time.Real> time, Local<TimeSpan> next,
			Query<Data<Node, Text, TextFont, TextColor>, With<FpsText>> texts, Query<Data<Node>, With<FpsGraph>> graphs) =>
		{
			var wanted = config.Value;
			var isTime = time.Value.Elapsed >= next.Value;
			if (isTime)
				next.Value = time.Value.Elapsed + wanted.RefreshInterval;
			// What is laid out is marked only when it changes, or the UI would be laid out in each frame.
			foreach (var (entity, node, text, font, color) in texts)
			{
				if (Show(ref node.Ref, wanted.Enabled))
					texts.SetChanged<Node>(entity.Ref);
				if (font.Ref.Size != wanted.TextConfig.Size || font.Ref.FontId != wanted.TextConfig.FontId)
				{
					font.Ref = wanted.TextConfig;
					texts.SetChanged<TextFont>(entity.Ref);
				}
				if (!color.Ref.Value.Equals(wanted.TextColor))
				{
					color.Ref.Value = wanted.TextColor;
					texts.SetChanged<TextColor>(entity.Ref);
				}
				if (isTime && wanted.Enabled && store.Value.Get(FrameTimeDiagnosticsPlugin.Fps)?.Smoothed is { } fps)
				{
					text.Ref.Value = string.Create(CultureInfo.InvariantCulture, $"FPS: {fps:F2}");
					texts.SetChanged<Text>(entity.Ref);
				}
			}
			if (graph is not null)
				graph.Config = wanted.FrameTimeGraphConfig;
			foreach (var (entity, node) in graphs)
			{
				var isChanged = Show(ref node.Ref, wanted.FrameTimeGraphConfig.Enabled);
				var (width, height) = (Val.Px(wanted.TextConfig.Size * 6), Val.Px(wanted.TextConfig.Size * 2));
				if (node.Ref.Width != width || node.Ref.Height != height)
				{
					(node.Ref.Width, node.Ref.Height) = (width, height);
					isChanged = true;
				}
				if (isChanged)
					graphs.SetChanged<Node>(entity.Ref);
			}
		}).InStage(Stage.PostUpdate).Build();
	}

	private static bool Show(ref Node node, bool isShown)
	{
		var display = isShown ? Display.Flex : Display.None;
		if (node.Display == display)
			return false;
		node.Display = display;
		return true;
	}
}

/// <summary>Paints the graph of a <see cref="FpsOverlayPlugin"/>.</summary>
internal sealed class FrameTimeGraph : IUiPainter, IDisposable
{
	/// <summary>Bevy's, in the colours of the UI.</summary>
	private const string Source = """
		struct Graph {
			least: f32,
			most: f32,
			count: f32,
			seconds: array<f32>,
		}

		@group(0) @binding(0) var<storage, read> graph: Graph;

		struct Corner {
			@builtin(position) position: vec4f,
			@location(0) uv: vec2f,
		}

		@vertex fn vertex(@builtin(vertex_index) index: u32) -> Corner {
			let uv = vec2f(f32(index & 1u), f32(index >> 1u)) * 2.0;
			return Corner(vec4f(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0), uv);
		}

		@fragment fn fragment(in: Corner) -> @location(0) vec4f {
			let count = i32(graph.count);
			var right = 1.0;
			for (var i = count - 1; i >= 0 && right > 0.0; i--) {
				let seconds = graph.seconds[i];
				let left = right - seconds / graph.least / graph.count;
				if in.uv.x > left && in.uv.x <= right {
					let height = (log2(seconds) - log2(graph.least)) / max(log2(graph.most) - log2(graph.least), 0.000001);
					if 1.0 - in.uv.y < height {
						return vec4f(mix(vec3f(0.0, 1.0, 0.0), vec3f(1.0, 0.0, 0.0), min(seconds / graph.most, 1.0)), 1.0);
					}
					break;
				}
				right = left;
			}
			return vec4f(0.0, 0.0, 0.0, 0.5);
		}
		""";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly DiagnosticsStore _store;
	private readonly GpuBuffer<float> _values = new("frame time graph", BufferUsage.Storage);
	private readonly PipelineKey _key;
	private readonly BindGroupLayoutId _layout;
	private BufferId _bound;
	private BindGroupId _group;

	public FrameTimeGraphConfig Config;

	public FrameTimeGraph(RenderDevice device, PipelineCache pipelines, Assets<Shader> shaders, DiagnosticsStore store)
	{
		(_device, _pipelines, _store) = (device, pipelines, store);
		_layout = device.CreateLayout("frame time graph", [new(0, BindingKind.Storage, ShaderStages.Fragment, 4 * sizeof(float))]);
		var shader = shaders.Add(new() { ImportName = "tinyecs::frame_time_graph", Source = Source });
		_key = new(shader, shader, 0, pipelines.AddLayout([_layout]), UiPainter.Format, 1, BlendMode.Blend);
	}

	public void Paint(ref UiPaintContext context)
	{
		if (_store.Get(FrameTimeDiagnosticsPlugin.FrameTime) is not { } times || !_pipelines.TryGet(_key, out var pipeline))
			return;
		_values.Clear();
		_values.Add(1 / (Math.Max(Config.TargetFps, 1e-3f) * 1.2f));
		_values.Add(1 / Math.Max(Config.MinFps, 1e-3f));
		_values.Add(times.HistoryLength);
		for (var i = 0; i < times.HistoryLength; i++)
			_values.Add((float)(times[i].Value / 1000));
		if (times.HistoryLength == 0)
			_values.Add(0); // the shader wants one at least
		_values.Upload(_device);
		if (_values.Buffer != _bound)
		{
			_device.Release(_group);
			_bound = _values.Buffer;
			_group = _bound.IsNull ? default : _device.CreateBindGroup("frame time graph", _layout, [new(0, _bound)]);
		}
		if (_group.IsNull)
			return;
		context.Pass.SetPipeline(pipeline);
		context.Pass.SetBindGroup(0, _group);
		context.Pass.Draw(3);
	}

	public void Dispose()
	{
		_device.Release(_group);
		_values.Dispose();
		_device.Release(_layout);
	}
}
