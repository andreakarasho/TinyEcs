using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// Meshes of every kind, on a <see cref="BlankDevice"/>: three 3D cameras, one of them mirrored and one with a prepass, one for 2D, a light of each kind with shadows,
/// and a drawer of a user between the two of the renderer. <see cref="Expected"/> says what is drawn, one thing at a time and sorted, without any of the code that shares it out.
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

	/// <summary>One mesh, as the renderer took it before it did so in parts.</summary>
	private readonly record struct Thing(int Drawer, ulong Entity, ulong Group, AlphaMode Alpha, float Bias, Matrix4x4 World, Aabb Box, bool Culled, RenderLayers Layers, bool Seen, bool Casts, bool Receives);

	private readonly record struct Item(int Phase, int Drawer, ulong Group, float Z, MeshInstance Instance, MeshInstance Before);

	public readonly BlankDevice Device = new() { KeepsData = true };
	public readonly RenderHarness H;
	private readonly SystemExecutor? _executor;
	private readonly Dictionary<ulong, Vector3> _ways = [];
	private Dictionary<ulong, Matrix4x4> _last = [];

	/// <param name="workers">Threads beside the caller, which get all that can be done in parts; null for an app without any.</param>
	public MeshScene(int? workers, int things)
	{
		_executor = workers is { } count ? new ThreadedSystemExecutor(count) : null;
		H = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: Device, executor: _executor);
		if (_executor is not null)
			H.App.FewThings = 1;
		var world = H.App.GetWorld();
		var stamps = new Stamps(Device);
		stamps.Number = H.Render.App.GetResource<RenderPhases>().AddDrawer(stamps);
		H.App.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = H.Shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });
		H.Render.App.AddSystem((Res<RenderPhases> phases, Res<ExtractedViews> views) => stamps.Queue(phases.Value, views.Value.Views)).InStage(RenderSteps.Queue).Build();

		EntityView Camera(int order, Transform at) => world.Entity().Set(at).Set(new Camera { Order = order, Target = new() { Image = H.Target } });
		Camera(0, Transform.FromXYZ(0, 0, 30)).Set(new Camera3d());
		Camera(1, Transform.FromXYZ(10, 0, 25) with { Scale = new(-1, 1, 1) }).Set(new Camera3d()).Set(new RenderLayers { Mask = 0b11 });
		Camera(2, new()).Set(new Camera2d());
		Camera(3, Transform.FromXYZ(-20, 20, 20).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new Camera3d()).Set(new MotionBlur());
		world.Entity().Set(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		world.Entity().Set(Transform.FromXYZ(5, 5, 5)).Set(new PointLight { Range = 12, ShadowMapsEnabled = true });
		world.Entity().Set(Transform.FromXYZ(0, 10, 10).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new SpotLight { Range = 30, ShadowMapsEnabled = true });

		var meshes = Enumerable.Range(1, 5).Select(i => H.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(i, 1, 1))).ToArray();
		var standard = new StandardMaterial[]
		{
			new(), new() { AlphaMode = AlphaMode.Blend }, new() { DepthBias = 2 }, new() { AlphaMode = AlphaMode.Mask(0.5f) },
			new() { AlphaMode = AlphaMode.Add, DepthBias = 1 }, new() { CullMode = CullMode.None },
		}.Select(H.App.GetResource<Assets<StandardMaterial>>().Add).ToArray();
		var stripes = Enumerable.Range(0, 2).Select(_ => H.App.GetResource<Assets<DocExamples.Stripes3d>>().Add(new())).ToArray();
		var random = new Random(5);
		for (var i = 0; i < things; i++)
		{
			var at = Transform.FromXYZ(random.Next(-25, 25), random.Next(-25, 25), random.Next(-25, 35));
			at.Rotation = Quaternion.CreateFromYawPitchRoll(i, 0, 0);
			if (random.Next(3) == 0)
				at.Scale = new(1, -1, 1);
			var entity = world.Entity().Set(at).Set(new Mesh3d { Mesh = meshes[random.Next(meshes.Length)] });
			if (random.Next(4) == 0)
				entity.Set(new MeshMaterial3d<DocExamples.Stripes3d> { Material = stripes[random.Next(stripes.Length)] });
			else
				entity.Set(new MeshMaterial3d<StandardMaterial> { Material = standard[random.Next(standard.Length)] });
			if (random.Next(3) == 0)
				entity.Set<NotShadowReceiver>();
			if (random.Next(5) == 0)
				entity.Set<NotShadowCaster>();
			if (random.Next(6) == 0)
				entity.Set(new NoFrustumCulling());
			if (random.Next(4) == 0)
				entity.Set(RenderLayers.Layer(random.Next(3)));
			if (random.Next(10) == 0)
				entity.Set(Visibility.Hidden);
			// Half of them keep their depth for the first camera, where many have the same.
			_ways[entity.ID] = new(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, i % 2 * (random.NextSingle() - 0.5f));
		}
	}

	public RenderPhases Phases => H.Render.App.GetResource<RenderPhases>();

	/// <summary>Moves each mesh a way of its own, and draws.</summary>
	public void Frame()
	{
		_last = _ways.Keys.Where(H.App.GetWorld().Has<GlobalTransform>).ToDictionary(entity => entity, entity => H.Get<GlobalTransform>(entity).Value);
		foreach (var (entity, way) in _ways)
			H.Get<Transform>(entity).Translation += way;
		H.Frame();
		Assert.Empty(H.Errors);
		Assert.Empty(Device.Mistakes);
	}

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

		Item ItemOf(in Thing thing, int phase, ulong group, float z = 0) => new(phase, thing.Drawer, thing.Group | group, z, new(thing.World), new(_last[thing.Entity]));
		// The drawers are in the order in which they were added, and what is equal in all of it stays as it was.
		static List<Item> Sorted(IEnumerable<Item> items)
			=> [.. items.Where(item => item.Phase < 2).OrderBy(item => item.Phase).ThenBy(item => item.Drawer).ThenBy(item => item.Group), .. items.Where(item => item.Phase == 2).OrderBy(item => item.Z)];
		static (MeshInstance, MeshInstance)[][] Draws(List<Item> items, bool hasBefore)
		{
			var draws = new List<List<(MeshInstance, MeshInstance)>>();
			for (var i = 0; i < items.Count; i++)
			{
				if (i == 0 || (items[i].Phase, items[i].Drawer, items[i].Group) != (items[i - 1].Phase, items[i - 1].Drawer, items[i - 1].Group))
					draws.Add([]);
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
					.Where(thing => !thing.Culled || map.Frustum.Intersects(thing.Box, thing.World) && (!map.IsOfCube || thing.Box.IsWithin(thing.World, map.Position, map.Range)))
					.Select(thing => ItemOf(thing, thing.Alpha.Kind == AlphaKind.Opaque ? 0 : 1, IsMirrored(thing.World) != map.Mirrored ? 1u << 31 : 0))), false)));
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
			var items = things.Where(thing => thing.Seen && camera.Layers.Intersects(thing.Layers) && (!thing.Culled || camera.Frustum.Intersects(thing.Box, thing.World)))
				.Select(thing => ItemOf(thing, thing.Alpha.Kind switch { AlphaKind.Opaque => 0, AlphaKind.Mask => 1, _ => 2 },
					(IsMirrored(thing.World) != camera.Mirrored ? 1u << 31 : 0) | (thing.Receives ? 0 : 1u << 30),
					Vector3.Transform(Vector3.Transform(thing.Box.Center, thing.World), camera.ViewFromWorld).Z + thing.Bias)).ToList();
			if (render.GetResource<Prepasses>()[i].Exists)
				passes.Add(("prepass", Draws([.. Sorted(items).Where(item => item.Phase < 2)], true)));
			items.AddRange(Stamps.All.Select((stamp, number) => new Item(stamp.Phase, 1, stamp.Group, stamp.Z, Stamps.InstanceOf(number), default)));
			passes.Add(("camera pass", Draws(Sorted(items), false)));
		}
		return passes;
	}

	private static bool IsMirrored(in Matrix4x4 world) => world.GetDeterminant() < 0;

	// Those that are culled first, each in the order in which a query gives them.
	private List<Thing> Things<T>(int drawer) where T : struct, IMaterial<T>
	{
		var world = H.App.GetWorld();
		var things = new List<Thing>();
		foreach (var (entity, mesh, material, global, shown, seen, box) in world.Query<Data<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb>, Filter<Without<NoFrustumCulling>>>())
			Add(entity.Ref, mesh.Ref, material.Ref, global.Ref, shown.Ref, seen.Ref, box.Ref, true);
		foreach (var (entity, mesh, material, global, shown, seen, box) in world.Query<Data<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb>, Filter<With<NoFrustumCulling>>>())
			Add(entity.Ref, mesh.Ref, material.Ref, global.Ref, shown.Ref, seen.Ref, box.Ref, false);
		return things;

		void Add(ulong entity, Mesh3d mesh, MeshMaterial3d<T> material, GlobalTransform global, InheritedVisibility shown, ViewVisibility seen, Aabb box, bool culled)
		{
			if (!H.App.GetResource<Assets<T>>().TryGet(material.Material, out var of))
				return;
			things.Add(new(drawer, entity, (ulong)material.Material.Index << 32 | mesh.Mesh.Index, of.AlphaMode, of.DepthBias, global.Value, box, culled,
				world.Has<RenderLayers>(entity) ? world.Get<RenderLayers>(entity) : new(), seen.Value, shown.Value && !world.Has<NotShadowCaster>(entity), !world.Has<NotShadowReceiver>(entity)));
		}
	}

	public void Dispose()
	{
		H.Dispose();
		(_executor as IDisposable)?.Dispose();
	}
}
