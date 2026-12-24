using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// Meshes of every kind, on a <see cref="BlankDevice"/>: three 3D cameras, one of them mirrored and one with a prepass, one for 2D, a light of each kind with shadows,
/// and a drawer of a user between the two of the renderer. <see cref="Expected"/> says what is drawn, one thing at a time and sorted, without any of the code that shares it out
/// or keeps it. Only whether a box is in view it asks <see cref="CullView"/>, which has tests of its own: a plain test may round the other way at a plane.
/// </summary>
internal sealed class MeshScene : IDisposable
{
	/// <summary>Draws nothing, but notes its draws like one that does. An item is a thing.</summary>
	private sealed class Stamps(BlankDevice device) : IDrawer
	{
		public static readonly (int Phase, ulong Group, float Z)[] All = [(0, 7, 0), (0, 5, 0), (2, 5, -9), (0, 7, 0), (1, 1, 0), (0, 5, 0)];
		public static MeshInstance InstanceOf(int stamp) => new(Matrix4x4.CreateTranslation(1000 + stamp, 0, 0));

		public int Number;
		private readonly List<MeshInstance> _instances = [];

		public void Queue(RenderPhases phases, List<ExtractedView> views)
		{
			_instances.Clear();
			for (var view = 0; view < views.Count; view++)
			{
				for (var i = 0; i < All.Length && views[view].Is3d; i++)
				{
					var of = All[i].Phase switch { 0 => phases[view].Opaque, 1 => phases[view].AlphaMask, _ => phases[view].Transparent };
					of.Add(new() { Drawer = Number, Group = All[i].Group, Z = All[i].Z, Instance = i });
				}
			}
		}

		public void Prepare(int view, Span<PhaseItem> run)
		{
			foreach (ref var item in run)
			{
				_instances.Add(InstanceOf(item.Instance));
				item.Instance = _instances.Count - 1;
			}
		}

		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
			=> device.Drawn.Add(new(device.Passes.Count - 1, batch[0].Instance, batch.Length, new Dictionary<int, byte[]> { [1] = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_instances)).ToArray() }));
	}

	/// <summary>One mesh. It has no layers while it is hidden. <paramref name="Before"/> is where it was in the last frame.</summary>
	private readonly record struct Thing(int Drawer, ulong Group, AlphaMode Alpha, float Bias, Matrix4x4 World, Matrix4x4 Before, Aabb Box, bool Culled, RenderLayers Layers, bool Casts, bool Receives);

	private readonly record struct Item(int Phase, int Drawer, ulong Group, float Z, MeshInstance Instance, MeshInstance Before);

	public readonly BlankDevice Device = new() { KeepsData = true };
	public readonly RenderHarness H;
	public readonly Handle<Mesh>[] Meshes;
	public readonly Handle<StandardMaterial>[] Standard;
	public readonly Handle<DocExamples.Stripes3d>[] Stripes;
	/// <summary>The camera that has a prepass.</summary>
	public readonly EntityView Blurred;
	public readonly EntityView[] Lights;
	/// <summary>Whether the frames that follow do not reach the GPU.</summary>
	public bool Drops;
	/// <summary>What the device refuses to make from now on, by its label. That it is reported is no error.</summary>
	public string? Refused;
	private readonly Random _random = new(5);
	private readonly Dictionary<ulong, Vector3> _ways = [];
	// Where those that are shown were in the last frame that reached the GPU and had a prepass, and in this one.
	private Dictionary<ulong, Matrix4x4> _last = [], _now = [];
	private int _added;

	/// <param name="workers">Threads beside the caller, which get all that can be done in parts; null for an app without any.</param>
	public MeshScene(int? workers, int things, int meshes = 5)
	{
		H = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: Device, executor: workers is { } count ? new ThreadedSystemExecutor(count) : null);
		if (workers is not null)
			H.App.FewThings = 1;
		// Actual reads what the CPU gives to each draw.
		Culling.Mode = CullingMode.Never;
		Device.Refuses = label => label == Refused;
		var world = H.App.GetWorld();
		var stamps = new Stamps(Device);
		stamps.Number = H.Render.App.GetResource<RenderPhases>().AddDrawer(stamps);
		H.App.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = H.Shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });
		H.Render.App.AddSystem((Res<RenderPhases> phases, Res<ExtractedViews> views) => stamps.Queue(phases.Value, views.Value.Views)).InStage(RenderSteps.Queue).Build();
		H.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (Drops)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Queue).Build();

		EntityView Camera(int order, Transform at) => world.Entity().Set(at).Set(new Camera { Order = order, Target = new() { Image = H.Target } });
		Camera(0, Transform.FromXYZ(0, 0, 30)).Set(new Camera3d());
		Camera(1, Transform.FromXYZ(10, 0, 25) with { Scale = new(-1, 1, 1) }).Set(new Camera3d()).Set(new RenderLayers { Mask = 0b11 });
		Camera(2, new()).Set(new Camera2d());
		Blurred = Camera(3, Transform.FromXYZ(-20, 20, 20).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new Camera3d()).Set(new MotionBlur());
		Lights = [
			world.Entity().Set(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true }),
			world.Entity().Set(Transform.FromXYZ(5, 5, 5)).Set(new PointLight { Range = 12, ShadowMapsEnabled = true }),
			world.Entity().Set(Transform.FromXYZ(0, 10, 10).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new SpotLight { Range = 30, ShadowMapsEnabled = true })];

		Meshes = Enumerable.Range(1, meshes).Select(i => H.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(i, 1, 1))).ToArray();
		Standard = new StandardMaterial[]
		{
			new(), new() { AlphaMode = AlphaMode.Blend }, new() { DepthBias = 2 }, new() { AlphaMode = AlphaMode.Mask(0.5f) },
			new() { AlphaMode = AlphaMode.Add, DepthBias = 1 }, new() { CullMode = CullMode.None },
		}.Select(H.App.GetResource<Assets<StandardMaterial>>().Add).ToArray();
		Stripes = Enumerable.Range(0, 2).Select(_ => H.App.GetResource<Assets<DocExamples.Stripes3d>>().Add(new())).ToArray();
		for (var i = 0; i < things; i++)
			Add();
	}

	/// <summary>Spawns a mesh of any kind.</summary>
	public EntityView Add()
	{
		var i = _added++;
		var at = Transform.FromXYZ(_random.Next(-25, 25), _random.Next(-25, 25), _random.Next(-25, 35));
		at.Rotation = Quaternion.CreateFromYawPitchRoll(i, 0, 0);
		if (_random.Next(3) == 0)
			at.Scale = new(1, -1, 1);
		var entity = H.App.GetWorld().Entity().Set(at).Set(new Mesh3d { Mesh = Meshes[_random.Next(Meshes.Length)] });
		if (_random.Next(4) == 0)
			entity.Set(new MeshMaterial3d<DocExamples.Stripes3d> { Material = Stripes[_random.Next(Stripes.Length)] });
		else
			entity.Set(new MeshMaterial3d<StandardMaterial> { Material = Standard[_random.Next(Standard.Length)] });
		if (_random.Next(3) == 0)
			entity.Set<NotShadowReceiver>();
		if (_random.Next(5) == 0)
			entity.Set<NotShadowCaster>();
		if (_random.Next(6) == 0)
			entity.Set(new NoFrustumCulling());
		if (_random.Next(4) == 0)
			entity.Set(RenderLayers.Layer(_random.Next(3)));
		if (_random.Next(10) == 0)
			entity.Set(Visibility.Hidden);
		// Half of them keep their depth for the first camera, where many have the same.
		_ways[entity.ID] = new(_random.NextSingle() - 0.5f, _random.NextSingle() - 0.5f, i % 2 * (_random.NextSingle() - 0.5f));
		return entity;
	}

	public CullingSettings Culling => H.Render.App.GetResource<CullingSettings>();

	public RenderPhases Phases => H.Render.App.GetResource<RenderPhases>();

	/// <summary>Moves each mesh a way of its own, and draws.</summary>
	public void Frame()
	{
		foreach (var (entity, way) in _ways)
			H.Get<Transform>(entity).Translation += way;
		Draw();
	}

	/// <summary>Draws all as it is.</summary>
	public void Draw()
	{
		H.Frame();
		if (Drops)
			H.Errors.RemoveAll(error => error.Source == "test");
		// After a refused buffer it also says who culls from then on.
		Assert.DoesNotContain(H.Errors, error => error.Source != Refused && (Refused is null || error.Source != "mesh culling"));
		Assert.Empty(Device.Mistakes);
		(_last, _now) = (_now, []);
		if (Drops || !H.Render.App.GetResource<Prepasses>().IsWanted)
			return;
		foreach (var (entity, _, global, shown) in H.App.GetWorld().Query<Data<Mesh3d, GlobalTransform, InheritedVisibility>>())
		{
			if (shown.Ref.Value)
				_now[entity.Ref] = global.Ref.Value;
		}
	}

	/// <summary>Calls of drawers in the last frame, by <see cref="Expected"/>: of what follows each other with one material, drawn in one way, all is one.</summary>
	public int ExpectedBatches { get; private set; }

	/// <summary>What the last frame drew: each pass, the draws of it, and the instances of those, with what they were in the frame before if the shader gets that.</summary>
	public List<(string Pass, (MeshInstance Now, MeshInstance Before)[][] Draws)> Actual()
	{
		var passes = new List<(string, (MeshInstance, MeshInstance)[][])>();
		for (var i = 0; i < Device.Passes.Count; i++)
		{
			if (Device.Passes[i] is not ("shadow pass" or "prepass" or "camera pass"))
				continue;
			passes.Add((Device.Passes[i], [.. Device.Drawn.Where(draw => draw.Pass == i && draw.Buffers.ContainsKey(1)).Select(draw =>
			{
				MeshInstance[] Of(int slot) => MemoryMarshal.Cast<byte, MeshInstance>(draw.Buffers[slot]).Slice(draw.First, draw.Instances).ToArray();
				var now = Of(1);
				return now.Zip(Device.Passes[i] == "prepass" ? Of(3) : new MeshInstance[now.Length]).ToArray();
			})]));
		}
		return passes;
	}

	/// <summary>The same, from the world as it is.</summary>
	public List<(string Pass, (MeshInstance Now, MeshInstance Before)[][] Draws)> Expected()
	{
		var render = H.Render.App;
		var (cameras, maps) = (render.GetResource<ExtractedViews>().Views, render.GetResource<ShadowMaps>().Views);
		List<Thing> things = [];
		things.AddRange(Things<StandardMaterial>(0));
		things.AddRange(Things<DocExamples.Stripes3d>(2));
		ExpectedBatches = 0;

		static Item ItemOf(in Thing thing, int phase, float z = 0) => new(phase, thing.Drawer, thing.Group, z, new(thing.World), new(thing.Before));
		// The drawers are in the order in which they were added, and what is equal in all of it stays as it was.
		static List<Item> Sorted(IEnumerable<Item> items)
			=> [.. items.Where(item => item.Phase < 2).OrderBy(item => item.Phase).ThenBy(item => item.Drawer).ThenBy(item => item.Group), .. items.Where(item => item.Phase == 2).OrderBy(item => item.Z)];
		static bool Sees(CullView view, in Thing thing) => !thing.Culled || view.Sees(new(thing.World), CullBounds.Of(new(thing.World), thing.Box, true, true, false, thing.Layers, 0));
		(MeshInstance, MeshInstance)[][] Draws(List<Item> items, bool hasBefore)
		{
			var draws = new List<List<(MeshInstance, MeshInstance)>>();
			for (var i = 0; i < items.Count; i++)
			{
				if (i == 0 || (items[i].Phase, items[i].Drawer, items[i].Group) != (items[i - 1].Phase, items[i - 1].Drawer, items[i - 1].Group))
				{
					draws.Add([]);
					// The mesh is in the lowest bits. All meshes are in the same buffers.
					ulong Batch(int item) => items[item].Drawer == 1 || items[item].Phase == 2 ? items[item].Group : items[item].Group >> 30;
					if (i == 0 || (items[i].Phase, items[i].Drawer, Batch(i)) != (items[i - 1].Phase, items[i - 1].Drawer, Batch(i - 1)))
						ExpectedBatches++;
				}
				draws[^1].Add((items[i].Instance, hasBefore ? items[i].Before : default));
			}
			return [.. draws.Select(draw => draw.ToArray())];
		}

		var passes = new List<(string, (MeshInstance, MeshInstance)[][])>();
		void AddMaps(int camera)
		{
			foreach (var map in maps.Where(map => map.Camera == camera))
			{
				passes.Add(("shadow pass", Draws(Sorted(things
					.Where(thing => thing.Casts && map.Layers.Intersects(thing.Layers))
					.Where(thing => Sees(CullView.Of(map), thing))
					.Select(thing => ItemOf(thing, thing.Alpha.Kind == AlphaKind.Opaque ? 0 : 1))), false)));
			}
		}
		AddMaps(-1);
		for (var i = 0; i < cameras.Count; i++)
		{
			var camera = cameras[i];
			AddMaps(i);
			if (!camera.Is3d)
			{
				passes.Add(("camera pass", []));
				continue;
			}
			var items = things.Where(thing => camera.Layers.Intersects(thing.Layers) && Sees(CullView.Of(camera), thing))
				.Select(thing => ItemOf(thing, thing.Alpha.Kind switch { AlphaKind.Opaque => 0, AlphaKind.Mask => 1, _ => 2 },
					Vector3.Transform(Vector3.Transform(thing.Box.Center, thing.World), camera.ViewFromWorld).Z + thing.Bias)).ToList();
			if (render.GetResource<Prepasses>()[i].Exists)
				passes.Add(("prepass", Draws([.. Sorted(items).Where(item => item.Phase < 2)], true)));
			items.AddRange(Stamps.All.Select((stamp, number) => new Item(stamp.Phase, 1, stamp.Group, stamp.Z, Stamps.InstanceOf(number), default)));
			passes.Add(("camera pass", Draws(Sorted(items), false)));
		}
		return passes;
	}

	private static bool IsMirrored(in Matrix4x4 world) => world.GetDeterminant() < 0;

	// Those that are culled first, each in the order in which a query gives them. Not those of which something is missing.
	private List<Thing> Things<T>(int drawer) where T : struct, IMaterial<T>
	{
		var world = H.App.GetWorld();
		var things = new List<Thing>();
		var hasShadows = Lights[0].Get<DirectionalLight>().ShadowMapsEnabled || Lights[1].Get<PointLight>().ShadowMapsEnabled || Lights[2].Get<SpotLight>().ShadowMapsEnabled;
		foreach (var isCulled in new[] { true, false })
		{
			foreach (var (entity, mesh, material, global, shown) in world.Query<Data<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility>>())
			{
				if (isCulled == world.Has<NoFrustumCulling>(entity.Ref) || !H.App.GetResource<Assets<T>>().TryGet(material.Ref.Material, out var of) || !H.App.GetResource<Assets<Mesh>>().TryGet(mesh.Ref.Mesh, out _)
					|| of is StandardMaterial { BaseColorTexture: var image } && image != default && !H.Images.TryGet(image, out _))
					continue;
				var receives = !hasShadows || !world.Has<NotShadowReceiver>(entity.Ref);
				var group = (ulong)material.Ref.Material.Index << 32 | (IsMirrored(global.Ref.Value) ? 1u << 31 : 0) | (receives ? 0 : 1u << 30) | mesh.Ref.Mesh.Index;
				var layers = !shown.Ref.Value ? new() { Mask = 0 } : world.Has<RenderLayers>(entity.Ref) ? world.Get<RenderLayers>(entity.Ref) : new RenderLayers();
				things.Add(new(drawer, group, of.AlphaMode, of.DepthBias, global.Ref.Value, _last.GetValueOrDefault(entity.Ref, global.Ref.Value), world.Has<Aabb>(entity.Ref) ? world.Get<Aabb>(entity.Ref) : default,
					isCulled && world.Has<Aabb>(entity.Ref), layers, !world.Has<NotShadowCaster>(entity.Ref), receives));
			}
		}
		return things;
	}

	public void Dispose() => H.Dispose();
}
