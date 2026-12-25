using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: puts what blends in order pixel by pixel, so that things that go through each other, or a mesh with several layers, look right. Without it whole meshes are
/// drawn from the farthest to the nearest. It needs <see cref="Msaa.Off"/>.
/// </summary>
public struct OrderIndependentTransparencySettings
{
	/// <summary>How many layers of a pixel, the nearest, are in the right order, from 1 to 32. Those behind them are mixed evenly. 8.</summary>
	public int SortedFragmentMaxCount;
	/// <summary>How many layers there is room for, for each pixel of the picture on average: each takes 16 bytes. What finds no room is drawn as without this component. 4.</summary>
	public float FragmentsPerPixelAverage;
	/// <summary>What has less alpha than this is left out. 0.</summary>
	public float AlphaThreshold;

	/// <summary>The values above.</summary>
	public OrderIndependentTransparencySettings() => (SortedFragmentMaxCount, FragmentsPerPixelAverage) = (8, 4);

	internal readonly bool IsOn => SortedFragmentMaxCount > 0 && FragmentsPerPixelAverage > 0;
}

/// <summary>Resource of the render app: the lists of what blends at each pixel, for each camera with <see cref="OrderIndependentTransparencySettings"/>, and the pass that puts them in order.</summary>
internal sealed class TransparencyLists : IDisposable
{
	private const string Lists = """
		struct tinyecs_Fragments {
			// So far in this frame.
			count: atomic<u32>,
			// Pixels in a row. 0 for a camera that has no lists.
			width: u32,
			// Where in the words they begin, four for each: red and green, blue and alpha, the depth, and the number of the next one at its pixel. How many there is room for.
			first: u32,
			room: u32,
			alpha_threshold: f32,
			sorted: u32,
			// First for each pixel the number of the last one there, from 1 on, and 0 for none.
			words: array<atomic<u32>>,
		}

		""";

	/// <summary><c>tinyecs::fragments</c>: what a lit shader does with what blends.</summary>
	public const string Import = """
		#ifdef OPAQUE
		fn tinyecs_keep_fragment(position: vec4f, color: vec4f) -> vec4f { return color; }
		#else
		#ifdef MASK
		fn tinyecs_keep_fragment(position: vec4f, color: vec4f) -> vec4f { return color; }
		#else
		#ifdef FORWARD_DECAL
		// It lies on what is solid, below all else that blends.
		fn tinyecs_keep_fragment(position: vec4f, color: vec4f) -> vec4f { return color; }
		#else
		""" + "\n" + Lists + """
		@group(3) @binding(24) var<storage, read_write> tinyecs_fragments: tinyecs_Fragments;

		// Keeps a colour, multiplied by its alpha, until all are there. Gives what is to be drawn now: nothing, or the colour itself where there are no lists or no room.
		fn tinyecs_keep_fragment(position: vec4f, color: vec4f) -> vec4f {
			if (tinyecs_fragments.width == 0) {
				return color;
			}
			// What only adds light has an alpha of 0.
			if (all(color == vec4f(0)) || (color.a > 0 && color.a < tinyecs_fragments.alpha_threshold)) {
				return vec4f(0);
			}
			let number = atomicAdd(&tinyecs_fragments.count, 1);
			if (number >= tinyecs_fragments.room) {
				return color;
			}
			let at = tinyecs_fragments.first + number * 4;
			atomicStore(&tinyecs_fragments.words[at], pack2x16float(color.rg));
			atomicStore(&tinyecs_fragments.words[at + 1], pack2x16float(color.ba));
			atomicStore(&tinyecs_fragments.words[at + 2], bitcast<u32>(position.z));
			let pixel = vec2u(position.xy);
			atomicStore(&tinyecs_fragments.words[at + 3], atomicExchange(&tinyecs_fragments.words[pixel.y * tinyecs_fragments.width + pixel.x], number + 1));
			return vec4f(0);
		}
		#endif
		#endif
		#endif
		""";

	/// <summary>Puts the lists over the picture and empties them.</summary>
	public const string ShaderSource = Lists + """
		@group(0) @binding(0) var<storage, read_write> fragments: tinyecs_Fragments;
		@group(0) @binding(1) var depths: texture_depth_2d;

		fn color_of(fragment: vec3u) -> vec4f {
			return vec4f(unpack2x16float(fragment.x), unpack2x16float(fragment.y));
		}

		// Two of the same depth come in any order, so their colours settle it: else they would change places from frame to frame.
		fn is_before(a: vec3u, b: vec3u) -> bool {
			if (a.z != b.z) {
				return a.z > b.z;
			}
			return a.x > b.x || (a.x == b.x && a.y > b.y);
		}

		@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
			let pixel = vec2u(position.xy);
			var next = atomicExchange(&fragments.words[pixel.y * fragments.width + pixel.x], 0);
			if (next == 0) {
				discard;
			}
			// A shader that writes is run also for what is hidden.
			let hidden = textureLoad(depths, pixel, 0);
			// The nearest first. The bits of numbers that are not negative are in the order of the numbers.
			var sorted: array<vec3u, 32>;
			var count = 0u;
			// Of those behind them the mean, as they come in another order in each frame: the sum of the colours, what of the light behind passes, and what adds light alone.
			var sum = vec4f(0);
			var passing = 1.0;
			var added = vec3f(0);
			while (next != 0) {
				let at = fragments.first + (next - 1) * 4;
				let fragment = vec3u(atomicLoad(&fragments.words[at]), atomicLoad(&fragments.words[at + 1]), atomicLoad(&fragments.words[at + 2]));
				next = atomicLoad(&fragments.words[at + 3]);
				if (bitcast<f32>(fragment.z) < hidden) {
					continue;
				}
				if (count == fragments.sorted) {
					let farthest = sorted[count - 1];
					let is_nearer = is_before(fragment, farthest);
					let color = color_of(select(fragment, farthest, is_nearer));
					if (color.a > 0) {
						sum += color;
						passing *= 1 - color.a;
					} else {
						added += color.rgb;
					}
					if (!is_nearer) {
						continue;
					}
					count--;
				}
				var place = count;
				while (place > 0 && is_before(fragment, sorted[place - 1])) {
					sorted[place] = sorted[place - 1];
					place--;
				}
				sorted[place] = fragment;
				count++;
			}
			var shown = vec4f(added, 1 - passing);
			if (sum.a > 0) {
				shown += vec4f(sum.rgb * ((1 - passing) / sum.a), 0);
			}
			while (count > 0) {
				count--;
				let color = color_of(sorted[count]);
				shown = color + shown * (1 - color.a);
			}
			return shown;
		}
		""";

	// The words of tinyecs_Fragments before the array.
	[StructLayout(LayoutKind.Sequential)]
	private struct Head
	{
		public int Count, Width, First, Room;
		public float AlphaThreshold;
		public int Sorted;
	}

	private const string Label = "transparent fragments";
	private const int MostSorted = 32, FragmentSize = 16;
	/// <summary>Of <see cref="Of"/> at least: the head and one word.</summary>
	public static int LeastSize => sizeof(Head) + 4;

	/// <summary>Of one camera.</summary>
	private sealed class CameraList
	{
		public (int Width, int Height, int Room) Size;
		public BufferId Buffer;
		public bool Used;
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Handle<Shader> _vertex, _shader;
	private int _pipelineLayout;
	private readonly List<(ulong Camera, OrderIndependentTransparencySettings Settings)> _wanted = [];
	private readonly Dictionary<ulong, CameraList> _lists = [];
	private readonly List<CameraList?> _views = [];
	private BindGroupLayoutId _layout;
	private BufferId _none;
	private bool _reportedDevice, _reportedSamples;

	private TransparencyLists(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		(_vertex, _shader) = (render.App.GetResource<Blitter>().Shader, shader);
	}

	private bool IsPossible => _device.CanPrepass && _device.CanWriteInFragments;

	/// <summary>Another one when what <see cref="Of"/> gave is no longer of use.</summary>
	public uint Version { get; private set; }

	/// <summary>Whether a camera has lists in this frame. Settled before <see cref="LightUniforms.Upload"/>.</summary>
	public bool IsSeen { get; private set; }

	/// <summary>The lists of a view, or what says that it has none, while <see cref="IsSeen"/>.</summary>
	public BufferId Of(int view) => _views[view]?.Buffer ?? _none;

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::fragments", Source = Import });
		render.Own(new TransparencyLists(render, shaders.Add(new() { ImportName = "tinyecs::order_independent_transparency", Source = ShaderSource })));
		app.AddSystem((Query<View<Camera, OrderIndependentTransparencySettings, Msaa>, Optional<Msaa>> cameras, RenderRes<TransparencyLists> lists) => lists.Value.Extract(cameras)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<TransparencyLists> lists, Res<ExtractedViews> views, Res<CameraTextures> textures) => lists.Value.KeepDepth(views.Value.Views, textures.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Cameras).After(PrepassSets.Prepared).Build();
		render.App.AddSystem((Res<TransparencyLists> lists, Res<ExtractedViews> views) => lists.Value.Prepare(views.Value.Views)).InStage(RenderSteps.PrepareViews).After(ViewSets.Cameras).Before(ViewSets.Upload).Build();
		render.App.AddSystem((Res<TransparencyLists> lists, Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures) => lists.Value.Draw(current.Value.Index, views.Value.Views, textures.Value))
			.InStage(RenderSteps.Core3d).InSet(EffectSets.Transparency).Build();
	}

	private void Extract(Query<View<Camera, OrderIndependentTransparencySettings, Msaa>, Optional<Msaa>> cameras)
	{
		_wanted.Clear();
		foreach (var (entity, camera, settings, msaa) in cameras)
		{
			if (!camera.Ref.Is3d || !camera.Ref.Draws || !settings.Ref.IsOn)
				continue;
			if (!IsPossible)
			{
				if (!_reportedDevice)
					_device.Errors.Add("cameras", $"The shaders of this GPU cannot keep what is transparent, which {nameof(OrderIndependentTransparencySettings)} needs: it is left out.");
				_reportedDevice = true;
			}
			else if (!msaa.IsValid() || msaa.Ref != Msaa.Off)
			{
				if (!_reportedSamples)
					_device.Errors.Add("cameras", $"{nameof(OrderIndependentTransparencySettings)} needs a camera with {nameof(Msaa)}.{nameof(Msaa.Off)}: insert that beside it. It is left out until then.");
				_reportedSamples = true;
			}
			else
				_wanted.Add((entity.Ref, settings.Ref));
		}
	}

	private bool TryGetWanted(ulong camera, out OrderIndependentTransparencySettings settings)
	{
		foreach (var wanted in _wanted)
		{
			if (wanted.Camera == camera)
			{
				settings = wanted.Settings;
				return true;
			}
		}
		settings = default;
		return false;
	}

	// Shaders read only the depth of a view that has a prepass, or says so.
	private void KeepDepth(List<ExtractedView> views, CameraTextures textures)
	{
		foreach (ref var view in CollectionsMarshal.AsSpan(views))
		{
			if (view.HasPrepass || !TryGetWanted(view.Camera, out _))
				continue;
			view.HasPrepass = true;
			// Perhaps one without is to be had.
			view.HasPrepass = textures.Get(view).IsUsable;
		}
	}

	private void Prepare(List<ExtractedView> views)
	{
		_views.Clear();
		IsSeen = false;
		if (_wanted.Count > 0 && _layout.IsNull)
		{
			_layout = _device.CreateLayout("transparency", [new(0, BindingKind.StorageWrite, ShaderStages.Fragment, LeastSize), new(1, BindingKind.DepthTexture, ShaderStages.Fragment)]);
			_pipelineLayout = _pipelines.AddLayout([_layout]);
		}
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			// Without the pass that empties them nothing may be put into them.
			var list = view.HasPrepass && TryGetWanted(view.Camera, out var settings) && _pipelines.TryGet(KeyOf(view), out _) ? Get(view, settings) : null;
			_views.Add(list);
			IsSeen |= list is not null;
		}
		foreach (var (camera, list) in _lists)
		{
			if (!list.Used)
			{
				_device.Release(list.Buffer);
				_lists.Remove(camera); // which a dictionary allows while it is walked through
				Version++;
			}
			list.Used = false;
		}
		if (!IsSeen || _none.IsNotNull)
			return;
		_none = _device.CreateBuffer(Label, BufferUsage.Storage, (ulong)LeastSize);
		if (_none.IsNotNull)
			_device.WriteBuffer(_none, 0, stackalloc byte[LeastSize]);
		else
			IsSeen = false;
	}

	private CameraList? Get(in ExtractedView view, in OrderIndependentTransparencySettings settings)
	{
		var (width, height) = (view.Viewport.Width, view.Viewport.Height);
		var pixels = width * height;
		// Not more than there can be in one buffer, and numbers of 32 bits for all words.
		var most = (Math.Min(_device.MaxBufferSize, int.MaxValue) - (ulong)(sizeof(Head) + 4L * pixels)) / FragmentSize;
		var room = (int)Math.Clamp((double)pixels * settings.FragmentsPerPixelAverage, 1, most);
		if (!_lists.TryGetValue(view.Camera, out var list))
			_lists.Add(view.Camera, list = new());
		list.Used = true;
		if (list.Size != (width, height, room))
		{
			_device.Release(list.Buffer);
			// A new buffer is empty: there is nothing at any pixel.
			(list.Size, list.Buffer) = ((width, height, room), _device.CreateBuffer(Label, BufferUsage.Storage, (ulong)sizeof(Head) + 4 * (ulong)pixels + FragmentSize * (ulong)room));
			Version++;
		}
		if (list.Buffer.IsNull)
			return null;
		Head head = new() { Width = width, First = pixels, Room = room, AlphaThreshold = settings.AlphaThreshold, Sorted = Math.Min(settings.SortedFragmentMaxCount, MostSorted) };
		_device.WriteBuffer(list.Buffer, 0, MemoryMarshal.AsBytes(new ReadOnlySpan<Head>(in head)));
		return list;
	}

	private PipelineKey KeyOf(in ExtractedView view) => new(_vertex, _shader, 0, _pipelineLayout, view.IsHdr ? TextureFormat.Rgba16Float : TextureFormat.Rgba8UnormSrgb, 1, BlendMode.Blend);

	private void Draw(int view, List<ExtractedView> views, CameraTextures textures)
	{
		if (_views[view] is not { } list || !_pipelines.TryGet(KeyOf(views[view]), out var pipeline))
			return;
		var picture = textures.Get(views[view]);
		// Made each time: it costs little, and nothing has to notice that a texture was replaced.
		var group = _device.CreateBindGroup("transparency", _layout, [new(0, list.Buffer), new(1, picture.Depth)]);
		if (group.IsNull)
			return;
		var pass = _device.BeginPass("transparency", new(picture.View, LoadOp.Load));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		_device.Release(group);
	}

	public void Dispose()
	{
		foreach (var list in _lists.Values)
			_device.Release(list.Buffer);
		_lists.Clear();
		_device.Release(_none);
		_device.Release(_layout);
		(_none, _layout) = (default, default);
	}
}
