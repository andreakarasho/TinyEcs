using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Draws every <see cref="TilemapChunk"/>, and gives each what it needs and its <see cref="Bounds2d"/>. <see cref="RenderPlugin"/> adds it.</summary>
internal struct TilemapPlugin : IPlugin
{
	/// <summary>Of <see cref="VisibilitySystems.CalculateBounds"/>: writes the <see cref="Bounds2d"/> of chunks.</summary>
	internal static readonly SystemSet Bounds = new("tilemap:bounds");

	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		AddBounds(app);

		render.App.AddResource(new ExtractedChunks());
		var shader = app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::tilemap_chunk", Source = TilemapShader.Source });
		var drawer = render.Own(new TilemapDrawer(render, shader));
		app.AddSystem((
			Query<View<TilemapChunk, TilemapChunkTileData, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> chunks,
			RenderRes<ExtractedChunks> extracted) => extracted.Value.Extract(chunks))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<ExtractedChunks> chunks, Res<ExtractedAssets<Image>> images, Res<ExtractedViews> views, Res<RenderPhases> phases)
				=> drawer.Queue(chunks.Value.All, images.Value, views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem(() => drawer.Upload()).InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}

	/// <summary>The half that needs no GPU.</summary>
	internal static void AddBounds(App app)
	{
		app.AddPlugin(new CameraPlugin());
		app.RequireComponent<TilemapChunk, TilemapChunkTileData>();
		app.RequireComponent<TilemapChunk, Transform>(() => new Transform());
		app.RequireComponent<TilemapChunk, Visibility>();
		app.RequireComponent<TilemapChunk, Bounds2d>();

		app.AddSystem((Query<Data<Read<TilemapChunk>, Bounds2d>, Empty> chunks) =>
		{
			foreach (var (chunk, bounds) in chunks)
				bounds.Ref = SpriteSlices.Bounds(chunk.Ref.Value.Size * chunk.Ref.Value.TileDisplaySize, default);
		})
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).InSet(Bounds)
			.After(SpritePlugin.Bounds).After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}
}

internal struct ExtractedChunk
{
	public ulong Entity;
	public TilemapChunk Chunk;
	public TileData[]? Tiles;
	public Matrix4x4 World;
	public RenderLayers Layers;
	public bool IsSeen;
}

/// <summary>Resource of the render app: every chunk there is, also those that no camera sees: what is not here any more is let go of.</summary>
internal sealed class ExtractedChunks
{
	public readonly List<ExtractedChunk> All = [];

	public void Extract(Query<View<TilemapChunk, TilemapChunkTileData, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> chunks)
	{
		All.Clear();
		foreach (var (entity, chunk, data, global, seen, layers) in chunks)
			All.Add(new() { Entity = entity.Ref, Chunk = chunk.Ref, Tiles = data.Ref.Tiles, World = global.Ref.Value, Layers = layers.IsValid() ? layers.Ref : new(), IsSeen = seen.Ref.Value });
	}
}

/// <summary>Draws chunks of tiles, one item each: neighbours with the same tileset and alpha mode in one draw.</summary>
internal sealed unsafe class TilemapDrawer : IDrawer, IDisposable
{
	/// <summary>A chunk as the shader takes it: an affine transform of the unit square, whose origin is the bottom left.</summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct Instance
	{
		public Vector2 AxisX, AxisY, Origin;
		public float Z, Threshold;
		public Vector2Int Size;
		/// <summary>Where its tiles begin in the buffer.</summary>
		public int First;
		/// <summary>How many tiles its tileset has.</summary>
		public int Layers;
	}

	/// <summary>What the GPU has of a chunk.</summary>
	private sealed class SentChunk
	{
		public TileData[] Tiles = [];
		public MeshPlace Place;
		public uint Frame;
		public bool IsReported;
	}

	// Unchanged tiles between two that changed are sent with them when they are fewer: a write costs as much as some thousand bytes.
	private const int Gap = 512;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly BindGroupLayoutId _viewLayout;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer, _opaque, _mask;
	private readonly GpuBuffer<Instance> _instances = new("tilemap chunks", BufferUsage.Vertex);
	private readonly BindGroupShape _shape = new("Tileset");
	private readonly ImageGroups _tilesets;
	private readonly MeshBuffers _tiles;
	private readonly Dictionary<ulong, SentChunk> _sent = [];
	// Of the buffers of tiles, by their number, as long as those have the same version.
	private readonly Dictionary<int, BindGroupId> _tileGroups = [];
	private int _tilesVersion;
	private BindGroupLayoutId _tilesLayout;
	private List<ExtractedChunk> _chunks = [];
	private int _layout = -1;
	private uint _frame;

	public TilemapDrawer(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_viewLayout = render.App.GetResource<ViewUniforms>().Layout;
		_shader = shader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		_opaque = _pipelines.AddDefines(TilemapShader.Opaque);
		_mask = _pipelines.AddDefines(TilemapShader.Mask);
		_tilesets = new(render.App.GetResource<BindGroups>(), _shape, BindingKind.TextureArray);
		_tiles = new(_device, BufferUsage.Storage, ("tiles", sizeof(TileData)));
	}

	public void Queue(List<ExtractedChunk> chunks, ExtractedAssets<Image> images, List<ExtractedView> views, RenderPhases phases)
	{
		_tilesets.Forget(images);
		_chunks = chunks;
		_instances.Clear();
		_frame++;
		var cameras = CollectionsMarshal.AsSpan(views);
		var all = CollectionsMarshal.AsSpan(chunks);
		for (var i = 0; i < all.Length; i++)
		{
			ref readonly var chunk = ref all[i];
			if (!_sent.TryGetValue(chunk.Entity, out var sent))
				_sent.Add(chunk.Entity, sent = new());
			sent.Frame = _frame;
			if (!chunk.IsSeen || !TrySend(chunk, sent))
				continue;

			var alpha = chunk.Chunk.AlphaMode.Kind;
			PhaseItem item = new() { Z = chunk.World.M43, Group = (ulong)alpha << 56 | (ulong)sent.Place.Buffer << 32 | chunk.Chunk.Tileset.Index, Drawer = _drawer, Instance = i };
			var half = chunk.Chunk.Size * chunk.Chunk.TileDisplaySize / 2;
			for (var view = 0; view < cameras.Length; view++)
			{
				if (cameras[view].Is3d || !float.IsFinite(item.Z) || !VisibilitySystems.Sees(cameras[view].WorldArea, cameras[view].Layers, chunk.Layers, new Bounds2d { Min = -half, Max = half }, chunk.World))
					continue;
				var phase = alpha switch
				{
					AlphaMode2d.Mode.Opaque => phases[view].Opaque,
					AlphaMode2d.Mode.Mask => phases[view].AlphaMask,
					_ => phases[view].Transparent,
				};
				phase.Add(item);
			}
		}

		if (_sent.Count > all.Length)
		{
			foreach (var (entity, sent) in _sent)
			{
				if (sent.Frame == _frame)
					continue;
				_tiles.Free(ref sent.Place);
				_sent.Remove(entity);
			}
		}
		if (_tilesVersion != _tiles.Version)
		{
			_tilesVersion = _tiles.Version;
			ReleaseTileGroups();
		}
	}

	/// <summary>Sends the tiles that the GPU does not have yet. False when the chunk cannot be drawn.</summary>
	private bool TrySend(in ExtractedChunk chunk, SentChunk sent)
	{
		if (chunk.Tiles is not { } tiles)
			return false;
		var size = chunk.Chunk.ChunkSize;
		if (size.X <= 0 || size.Y <= 0 || tiles.Length != (long)size.X * size.Y)
		{
			if (!sent.IsReported)
				_device.Errors.Add($"tilemap chunk {chunk.Entity}", $"it has {tiles.Length} tiles for {size.X}x{size.Y}: it is not drawn");
			sent.IsReported = true;
			return false;
		}
		sent.IsReported = false;

		if (sent.Tiles.Length != tiles.Length)
		{
			if (!_tiles.TryPlace(tiles.Length, $"tilemap chunk {chunk.Entity}", MeshExtras.None, ref sent.Place))
			{
				sent.Tiles = [];
				return false;
			}
			sent.Tiles = tiles.AsSpan().ToArray();
			_tiles.Write(sent.Place, 0, MemoryMarshal.AsBytes(tiles.AsSpan()));
			return true;
		}
		for (var at = 0; TryGetChange(tiles, sent.Tiles, ref at, out var first);)
		{
			var changed = tiles.AsSpan(first, at - first);
			changed.CopyTo(sent.Tiles.AsSpan(first));
			_tiles.Write(sent.Place, 0, MemoryMarshal.AsBytes(changed), first);
		}
		return true;
	}

	/// <summary>Finds the next tiles that are others than before.</summary>
	/// <param name="tiles">As they are.</param>
	/// <param name="before">As many.</param>
	/// <param name="at">Where to look from; gets where they end.</param>
	/// <param name="first">Where they begin.</param>
	internal static bool TryGetChange(ReadOnlySpan<TileData> tiles, ReadOnlySpan<TileData> before, ref int at, out int first)
	{
		// As numbers they are compared many at once.
		var now = MemoryMarshal.Cast<TileData, ulong>(tiles);
		var then = MemoryMarshal.Cast<TileData, ulong>(before);
		first = at + now[at..].CommonPrefixLength(then[at..]);
		if (first == now.Length)
			return false;
		at = first + 1;
		while (true)
		{
			var next = Math.Min(Gap, now.Length - at);
			var same = now.Slice(at, next).CommonPrefixLength(then.Slice(at, next));
			if (same == next)
				return true;
			at += same + 1;
		}
	}

	public void Prepare(int view, Span<PhaseItem> run)
	{
		var chunks = CollectionsMarshal.AsSpan(_chunks);
		var (bound, layers) = (ulong.MaxValue, 0);
		foreach (ref var item in run)
		{
			ref readonly var chunk = ref chunks[item.Instance];
			if (item.Group != bound)
			{
				bound = item.Group;
				Bind(chunk.Chunk.Tileset, _sent[chunk.Entity].Place.Buffer);
				layers = _images.TryGetAny(chunk.Chunk.Tileset, out var tileset) ? tileset.Layers : 0;
			}
			var size = chunk.Chunk.Size * chunk.Chunk.TileDisplaySize;
			item.Instance = _instances.Add(new()
			{
				AxisX = new Vector2(chunk.World.M11, chunk.World.M12) * size.X,
				AxisY = new Vector2(chunk.World.M21, chunk.World.M22) * size.Y,
				Origin = Vector2.Transform(-size / 2, chunk.World),
				Z = chunk.World.M43,
				Threshold = chunk.Chunk.AlphaMode.Threshold,
				Size = chunk.Chunk.ChunkSize,
				First = _sent[chunk.Entity].Place.First,
				Layers = layers,
			});
		}
	}

	public void Upload() => _instances.Upload(_device);

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var group = batch[0].Group;
		var (blend, defines) = (AlphaMode2d.Mode)(group >> 56) switch
		{
			AlphaMode2d.Mode.Opaque => (BlendMode.Opaque, _opaque),
			AlphaMode2d.Mode.Mask => (BlendMode.Opaque, _mask),
			_ => (BlendMode.BlendWithDepth, 0),
		};
		var (tileset, tiles) = (_tilesets[(uint)group], _tileGroups.GetValueOrDefault((int)(group >> 32 & 0xffffff)));
		if (tileset.IsNull || tiles.IsNull || _instances.Buffer.IsNull || !_pipelines.TryGet(new(_shader, _shader, defines, _layout, pass.Format, pass.Samples, blend), out var pipeline))
			return;

		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, tiles);
		pass.State.SetBindGroup(2, tileset);
		pass.State.SetVertexBuffer(0, _instances.Buffer);
		pass.State.Draw(6, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		ReleaseTileGroups();
		_tiles.Dispose();
		_tilesets.Dispose();
		_device.Release(_tilesLayout);
		_tilesLayout = default;
	}

	private void ReleaseTileGroups()
	{
		foreach (var group in _tileGroups.Values)
			_device.Release(group);
		_tileGroups.Clear();
	}

	private void Bind(Handle<Image> tileset, int buffer)
	{
		if (!_tilesets.Bind(tileset))
			return;
		if (_tilesLayout.IsNull)
			_tilesLayout = _device.CreateLayout("tiles", [new(0, BindingKind.Storage, ShaderStages.Fragment)]);
		if (!_tileGroups.ContainsKey(buffer))
			_tileGroups.Add(buffer, _device.CreateBindGroup("tiles", _tilesLayout, [new(0, _tiles[buffer, 0])]));
		if (_layout < 0)
			_layout = _pipelines.AddLayout([_viewLayout, _tilesLayout, _shape.Layout], new VertexBuffer(sizeof(Instance), PerInstance: true,
			[
				new(VertexFormat.Float32x4, 0, 0), new(VertexFormat.Float32x4, 16, 1), new(VertexFormat.Uint32, 32, 2), new(VertexFormat.Uint32, 36, 3), new(VertexFormat.Uint32, 40, 4), new(VertexFormat.Uint32, 44, 5),
			]));
	}
}
