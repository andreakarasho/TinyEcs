using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The 3D meshes that are kept from frame to frame, against those of a list that has just been made, and against what a plain loop says is drawn.</summary>
public class MeshListTests
{
	private struct Strength
	{
		public int Value;
	}

	/// <summary>A list of the same world that is made anew in each frame.</summary>
	private sealed class NewList<T> where T : struct, IMaterial<T>
	{
		private readonly App _app;
		private MeshList<T> _new = null!;

		public NewList(App app)
		{
			_app = app;
			var render = RenderApp.Of(app).App;
			var (prepasses, lights) = (render.GetResource<Prepasses>(), render.GetResource<ExtractedLights>());
			app.AddSystem((
				Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Aabb, RenderLayers>,
					Filter<Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> culled,
				Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Aabb, RenderLayers>,
					Filter<With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> unculled) =>
			{
				_new = new(RenderApp.Of(app).Device.Errors);
				_new.Extract(app, culled.Inner, unculled.Inner, lights.HasShadows, prepasses);
			}).InStage(RenderStages.Extract).After(LightPlugin.Extracted).After(PrepassSets.Wanted).Before(PrepassSets.Remembered).Build();
		}

		/// <summary>After a frame: the kept one is the same.</summary>
		public void Check(BlankDevice device)
		{
			var render = RenderApp.Of(_app).App;
			var kept = render.GetResource<MeshList<T>>();
			_new.Settle(_app, kept.Materials, render.GetResource<GpuMeshes>());
			var (expected, table) = (_new.Table, kept.Table);
			// With ranges a number in a key is that of a mesh with its range, among some that are gone in the kept one: only the order counts.
			Assert.Equal(expected.Groups.Select((group, i) => KeyOf(_new, group, i)), table.Groups.Select((group, i) => KeyOf(kept, group, i)));
			Assert.Equal(expected.Ranges, table.Ranges);
			Assert.Equal(expected.Count, table.Count);
			Assert.Equal(expected.Worlds[..table.Count], table.Worlds[..table.Count]);
			Assert.Equal(expected.Bounds[..table.Count], table.Bounds[..table.Count]);
			// There is none when nothing has a place.
			if (table.Count > 0)
				Assert.Equal(expected.Before.Length > 0, table.Before.Length > 0);
			if (table.Before.Length > 0)
				Assert.Equal(expected.Before[..table.Count], table.Before[..table.Count]);
			Assert.Equal(_new.Batches, kept.Batches);
			Assert.Equal(_new.Blended.ToArray(), kept.Blended.ToArray());
			Assert.Equal(table.Groups.Count, kept.Batches.Sum(batch => batch.Groups));
			if (render.GetResource<Mesh3dDrawer<T>>().IsOnGpu)
				CheckGpu(device, kept, render.GetResource<GpuMeshes>());
		}

		private static (ulong, int, int, long) KeyOf(MeshList<T> list, MeshGroup group, int i)
			=> (list.Table.Ranges.Count == 0 ? group.Key : group.Key & ~(ulong)(MeshList<T>.Unshadowed - 1), group.First, group.Count, list.MeshOf(i));

		// What the shaders read is that too, whoever culled in the frames before.
		private static void CheckGpu(BlankDevice device, MeshList<T> list, GpuMeshes meshes)
		{
			void Has<TItem>(string label, ReadOnlySpan<TItem> items) where TItem : unmanaged
			{
				var bytes = MemoryMarshal.AsBytes(items).ToArray();
				// The other list has one with the same label.
				Assert.True(device.Data.Any(buffer => buffer.Label == label && buffer.Data.AsSpan().StartsWith(bytes)), $"{label} of {typeof(T).Name}: something else is on the GPU");
			}
			var table = list.Table;
			Has<MeshInstance>("culling worlds", table.Worlds.AsSpan(0, table.Count));
			Has<CullBounds>("culling bounds", table.Bounds.AsSpan(0, table.Count));
			// While no camera draws any of it, that is not sent.
			if (table.Before.Length > 0 && list.Batches.Any(batch => !batch.Blends && list.Materials.IsReady(list.Materials[batch.Material])))
				Has<MeshInstance>("culling worlds before", table.Before.AsSpan(0, table.Count));
			Has<CullGroup>("culling groups", table.Groups.Select((group, i) =>
			{
				var mesh = meshes[list.MeshOf(i)];
				return new CullGroup { First = group.First, Count = group.Count, Indices = mesh.IndexCount, FirstIndex = mesh.Indices.First, BaseVertex = mesh.Vertices.First };
			}).ToArray());
		}
	}

	private static MeshList<StandardMaterial> ListOf(RenderHarness h) => h.Render.App.GetResource<MeshList<StandardMaterial>>();

	// Takes the marks of all three away.
	private static (int First, int Count)[][] Changes(MeshList<StandardMaterial> list)
		=> [.. Enum.GetValues<TableBuffer>().Select(buffer => list.TakeChanges(buffer).ToArray())];

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4, true)]
	[InlineData(5, true)]
	[InlineData(6, false, true)]
	[InlineData(7, true, true)]
	public void KeptListIsThatOfANewOne(int seed, bool changesHands = false, bool hasRanges = false)
	{
		var random = new Random(seed);
		using var scene = new MeshScene(seed == 1 ? null : 2, 300, meshes: 12);
		var (app, world) = (scene.H.App, scene.H.App.GetWorld());
		var (standard, stripes) = (new NewList<StandardMaterial>(app), new NewList<DocExamples.Stripes3d>(app));
		var (meshes, materials) = (app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>());
		var things = new List<EntityView>();
		foreach (var (entity, _) in world.Query<Data<Mesh3d>>())
			things.Add(world.Entity(entity.Ref));
		var parents = Enumerable.Range(0, 3).Select(i => world.Entity().Set(Transform.FromXYZ(i, 0, 0)).Set(Visibility.Inherited)).ToArray();
		// What it had once, and what an image that is added will have.
		var image = scene.H.Images.Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		var hasImage = true;

		void Toggle<T>(EntityView entity, T value = default) where T : struct
		{
			if (entity.Has<T>())
				entity.Unset<T>();
			else
				entity.Set(value);
		}
		string Change()
		{
			var thing = things[random.Next(things.Count)];
			ref var at = ref thing.Get<Transform>();
			var parent = parents[random.Next(3)];
			var (mesh, material) = (random.Next(scene.Meshes.Length), random.Next(scene.Standard.Length));
			var what = random.Next(hasRanges ? 33 : 30);
			switch (what)
			{
				case 0 or 1: at.Translation += new Vector3(random.Next(-9, 10), random.Next(-9, 10), random.Next(-9, 10)) / 4; break;
				case 2: at.Scale = new(1, random.Next(2) * 2 - 1, 1 + random.NextSingle()); break;
				case 3: thing.Set(Visibility.Hidden); break;
				case 4: thing.Set(random.Next(2) == 0 ? Visibility.Visible : Visibility.Inherited); break;
				case 5: Toggle(thing, RenderLayers.Layer(random.Next(3))); break;
				case 6 when thing.Has<RenderLayers>(): thing.Get<RenderLayers>() = RenderLayers.Layer(random.Next(3)); break;
				case 7: things.Add(scene.Add()); break;
				case 8:
					things.Remove(thing);
					thing.Delete();
					break;
				case 9:
					// The new one gets the id again.
					things.Remove(thing);
					thing.Delete();
					things.Add(scene.Add());
					break;
				case 10: thing.Set(new Mesh3d { Mesh = scene.Meshes[mesh] }); break;
				case 11 when thing.Has<MeshMaterial3d<StandardMaterial>>(): thing.Get<MeshMaterial3d<StandardMaterial>>().Material = scene.Standard[material]; break;
				case 12: Toggle<NotShadowCaster>(thing); break;
				case 13: Toggle<NotShadowReceiver>(thing); break;
				case 14: Toggle<NoFrustumCulling>(thing); break;
				case 15: Toggle<Strength>(thing); break;
				case 16: world.AddChild(parent.ID, thing.ID); break;
				case 17: world.RemoveChild(thing.ID); break;
				case 18: parent.Get<Transform>().Translation.X += 0.5f; break;
				case 19: parent.Get<Visibility>() = random.Next(2) == 0 ? Visibility.Hidden : Visibility.Inherited; break;
				case 20 when meshes.TryGet(scene.Meshes[mesh], out _):
					meshes.GetMut(scene.Meshes[mesh]) = random.Next(3) switch { 0 => Mesh.Sphere(0.5f + mesh / 9f), 1 => Mesh.Rectangle(1, 2), _ => Mesh.Cuboid(mesh + 1, 1, 1) };
					break;
				case 21: meshes.Remove(scene.Meshes[mesh]); break;
				case 22 when !meshes.TryGet(scene.Meshes[mesh], out _): scene.Meshes[mesh] = meshes.Add(Mesh.Cuboid(1, mesh + 1, 1)); break;
				case 23 when materials.TryGet(scene.Standard[material], out _): materials.GetMut(scene.Standard[material]).BaseColor = Color.Srgb(random.NextSingle(), 0, 0); break;
				case 24 when materials.TryGet(scene.Standard[material], out _):
					materials.GetMut(scene.Standard[material]).AlphaMode = random.Next(4) switch { 0 => AlphaMode.Opaque, 1 => AlphaMode.Mask(0.5f), 2 => AlphaMode.Blend, _ => AlphaMode.Add };
					break;
				case 25: materials.Remove(scene.Standard[material]); break;
				case 26 when !materials.TryGet(scene.Standard[material], out _): scene.Standard[material] = materials.Add(new() { DepthBias = material % 3 }); break;
				case 27 when materials.TryGet(scene.Standard[material], out _):
					ref var texture = ref materials.GetMut(scene.Standard[material]).BaseColorTexture;
					texture = texture == default ? image : default;
					break;
				case 28:
					if (hasImage)
						scene.H.Images.Remove(image);
					var next = image with { Generation = image.Generation + 1 };
					if (!hasImage)
						Assert.Equal(image, scene.H.Images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255])));
					else
					{
						// Those that have it wait for the one that comes.
						foreach (var handle in scene.Standard)
						{
							if (materials.TryGet(handle, out var of) && of.BaseColorTexture == image && random.Next(2) == 0)
								materials.GetMut(handle).BaseColorTexture = next;
						}
						image = next;
					}
					hasImage = !hasImage;
					break;
				case 29:
					if (random.Next(2) == 0)
						Toggle(scene.Blurred, new MotionBlur());
					else
					{
						var isOn = random.Next(2) == 0;
						scene.Lights[0].Get<DirectionalLight>().ShadowMapsEnabled = isOn;
						scene.Lights[1].Get<PointLight>().ShadowMapsEnabled = isOn;
						scene.Lights[2].Get<SpotLight>().ShadowMapsEnabled = isOn && random.Next(2) == 0;
					}
					break;
				case 30: Toggle(thing, VisibilityRange.Abrupt(0, random.Next(5) * 4)); break;
				case 31: thing.Set(new VisibilityRange { EndMargin = new(random.Next(3), 3 + random.Next(3) * 5), UseAabb = random.Next(2) == 0 }); break;
				// One that never was, on many: these make what is gone be forgotten.
				case 32:
					foreach (var one in things.Take(random.Next(80)))
						one.Set(VisibilityRange.Abrupt(0, random.NextSingle() * 30));
					break;
			}
			return what.ToString();
		}

		var (remakes, onGpu) = (0, 0);
		for (var frame = 0; frame < 1000; frame++)
		{
			var changes = string.Join(' ', Enumerable.Range(0, frame == 0 ? 0 : random.Next(6)).Select(_ => Change()));
			scene.Drops = random.Next(20) == 0;
			if (changesHands && random.Next(5) == 0)
				scene.Culling.Mode = random.Next(2) == 0 ? CullingMode.Never : CullingMode.Always;
			var before = ListOf(scene.H).Remakes;
			try
			{
				scene.Draw();
				remakes += ListOf(scene.H).Remakes - before;
				standard.Check(scene.Device);
				stripes.Check(scene.Device);
				onGpu += scene.H.Render.App.GetResource<Mesh3dDrawer<StandardMaterial>>().IsOnGpu ? 1 : 0;
				if (!hasRanges && !scene.Drops && scene.Culling.Mode == CullingMode.Never)
				{
					var expected = scene.Expected();
					Assert.Equal(expected, scene.Actual());
					Assert.Equal(scene.ExpectedBatches, scene.Phases.Batches);
				}
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"seed {seed}, frame {frame}, changes {changes}: {e.Message}", e);
			}
		}
		// Otherwise it would show nothing of either.
		Assert.InRange(remakes, 200, 800);
		Assert.InRange(onGpu, changesHands ? 200 : 0, changesHands ? 700 : 0);
	}

	/// <summary>A camera and a row of cubes, all with one mesh and one material: the place of each is its number.</summary>
	private static (RenderHarness H, EntityView[] Cubes) Row(int count, bool isBlurred = false)
	{
		var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice { KeepsData = true });
		// Tests count the instances of its draws, and take the changes that the GPU would get.
		h.CullsOnGpu(false);
		var camera = h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		if (isBlurred)
			camera.Set(new MotionBlur());
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		var material = h.App.GetResource<Assets<StandardMaterial>>().Add(new());
		return (h, [.. Enumerable.Range(0, count).Select(i => Cube(h, mesh, material, i))]);
	}

	private static EntityView Cube(RenderHarness h, Handle<Mesh> mesh, Handle<StandardMaterial> material, float x)
		=> h.App.GetWorld().Entity().Set(Transform.FromXYZ(x, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });

	private static void Move(EntityView entity) => entity.Get<Transform>().Translation.Y += 1;

	private static void Frame(RenderHarness h)
	{
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(((BlankDevice)h.Render.Device).Mistakes);
	}

	// The instances that were drawn in the pass of the camera.
	private static int Drawn(RenderHarness h, string pass = "camera pass")
	{
		var device = (BlankDevice)h.Render.Device;
		return device.Drawn.Where(draw => device.Passes[draw.Pass] == pass && draw.Buffers.ContainsKey(1)).Sum(draw => draw.Instances);
	}

	[Fact]
	public void OnlyWhatMovedIsMarked()
	{
		var (h, cubes) = Row(1000, isBlurred: true);
		using var _ = h;
		var list = ListOf(h);
		Frame(h);
		(int, int)[] all = [(0, 1000)], none = [], third = [(128, 64)], last = [(960, 40)];
		Assert.Equal([all, all, all], Changes(list));
		Frame(h);
		Assert.Equal([none, none, none], Changes(list));
		Move(cubes[130]);
		Frame(h);
		Assert.Equal([third, none, none], Changes(list));
		// It stopped: only where it was is another place.
		Frame(h);
		Assert.Equal([none, third, none], Changes(list));
		Frame(h);
		Assert.Equal([none, none, none], Changes(list));
		cubes[999].Set(Visibility.Hidden);
		Frame(h);
		Assert.Equal([none, none, last], Changes(list));
		// Of frames in which nobody asks for them they pile up.
		Move(cubes[0]);
		Frame(h);
		Move(cubes[70]);
		Frame(h);
		Frame(h);
		(int, int)[] two = [(0, 128)];
		Assert.Equal([two, two, none], Changes(list));
		Assert.Equal(1, list.Remakes);
	}

	[Fact]
	public void SixteenRanges()
	{
		var (h, cubes) = Row(64 * 40 + 1);
		using var _ = h;
		Frame(h);
		Changes(ListOf(h));
		void MoveEvery(params int[] blocks)
		{
			foreach (var block in blocks)
				Move(cubes[block * 64 + block % 64]);
			Frame(h);
		}
		int[] apart = [.. Enumerable.Range(0, 16).Select(i => i * 2 + 1)];
		MoveEvery(apart);
		Assert.Equal(apart.Select(block => (block * 64, 64)), ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
		// Neighbours are one, also as the last of 16.
		MoveEvery([.. apart, 32, 33]);
		Assert.Equal([.. apart[..15].Select(block => (block * 64, 64)), (31 * 64, 3 * 64)], ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
		MoveEvery([.. apart, 35]);
		Assert.Equal([(64, 35 * 64)], ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
		MoveEvery([.. apart, 35, 37]);
		Assert.Equal([(64, 37 * 64)], ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
		// And no farther than there are things.
		Move(cubes[^1]);
		MoveEvery(apart);
		Assert.Equal([(64, 39 * 64 + 1)], ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
		Assert.Empty(ListOf(h).TakeChanges(TableBuffer.Worlds).ToArray());
	}

	[Fact]
	public void AllIsMarkedAfterFewer()
	{
		var (h, cubes) = Row(1000);
		using var _ = h;
		Frame(h);
		Changes(ListOf(h));
		foreach (var cube in cubes[100..])
			cube.Delete();
		Frame(h);
		(int, int)[] all = [(0, 100)];
		Assert.Equal([all, [], all], Changes(ListOf(h)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void OneGoesAndOneComes(bool isLast)
	{
		using var scene = new MeshScene(null, 50);
		scene.Draw();
		var list = ListOf(scene.H);
		for (var i = 1; i <= 10; i++)
		{
			var all = new List<ulong>();
			foreach (var (entity, _) in scene.H.App.GetWorld().Query<Data<MeshMaterial3d<StandardMaterial>>>())
				all.Add(entity.Ref);
			var gone = all[isLast ? ^1 : i];
			var (count, remakes) = (list.Table.Count, list.Remakes);
			scene.H.App.GetWorld().Delete(gone);
			EntityView come;
			do
				come = scene.Add(); // until it has the other type of material
			while (!come.Has<MeshMaterial3d<StandardMaterial>>());
			scene.Draw();
			Assert.Equal((count, remakes + 1), (list.Table.Count, list.Remakes));
			Assert.Equal(scene.Expected(), scene.Actual());
		}
	}

	[Fact]
	public void RecycledIdIsAnotherThing()
	{
		var (h, cubes) = Row(1, isBlurred: true);
		using var _ = h;
		Frame(h);
		var (mesh, material) = (cubes[0].Get<Mesh3d>().Mesh, cubes[0].Get<MeshMaterial3d<StandardMaterial>>().Material);
		cubes[0].Delete();
		var next = Cube(h, mesh, material, 7);
		Assert.Equal((uint)cubes[0].ID, (uint)next.ID);
		Frame(h);
		Assert.Equal((2, next.ID), (ListOf(h).Remakes, ListOf(h)[0].Entity));
		Assert.Equal(7, ListOf(h).Table.Before[0].Origin.X);
	}

	[Fact]
	public void SameEntityAnotherTag()
	{
		var (h, cubes) = Row(1);
		using var _ = h;
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 5, 5).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		Frame(h);
		Assert.Equal((1, true), (Drawn(h), Drawn(h, "shadow pass") > 0));
		cubes[0].Set<NotShadowCaster>();
		Frame(h);
		Assert.Equal((1, 0), (Drawn(h), Drawn(h, "shadow pass")));
		// Behind the camera.
		cubes[0].Get<Transform>().Translation.Z = 100;
		Frame(h);
		Assert.Equal(0, Drawn(h));
		cubes[0].Set(new NoFrustumCulling());
		Frame(h);
		Assert.Equal(1, Drawn(h));
		cubes[0].Unset<NoFrustumCulling>();
		Frame(h);
		Assert.Equal(0, Drawn(h));
		cubes[0].Unset<Aabb>();
		Frame(h);
		Assert.Equal(1, Drawn(h));
		cubes[0].Unset<NotShadowCaster>();
		Frame(h);
		Assert.True(Drawn(h, "shadow pass") > 0);
	}

	[Theory]
	[InlineData("rest")]
	[InlineData("spawn")]
	[InlineData("drop")]
	[InlineData("hide")]
	public void WhatStoppedHasNoMotion(string between)
	{
		var (h, cubes) = Row(3, isBlurred: true);
		using var _ = h;
		var isDropped = false;
		h.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (isDropped)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Queue).Build();
		var table = ListOf(h).Table;
		(float Before, float Now) Heights()
		{
			var place = 0;
			while (ListOf(h)[place].Entity != cubes[1].ID)
				place++;
			place = ListOf(h)[place].Place;
			return (table.Before[place].Origin.Y, table.Worlds[place].Origin.Y);
		}
		Frame(h);
		Move(cubes[1]);
		Frame(h);
		Assert.Equal((0, 1), Heights());
		switch (between)
		{
			case "spawn":
				Cube(h, cubes[0].Get<Mesh3d>().Mesh, cubes[0].Get<MeshMaterial3d<StandardMaterial>>().Material, -3);
				break;
			case "drop":
				isDropped = true;
				Move(cubes[1]);
				h.Frame();
				Assert.Equal((1, 2), Heights());
				h.Errors.Clear();
				isDropped = false;
				// Not where it was in the frame that nobody saw, nor in the one before that.
				Move(cubes[1]);
				break;
			case "hide":
				cubes[1].Set(Visibility.Hidden);
				Frame(h);
				Move(cubes[1]);
				Frame(h);
				cubes[1].Set(Visibility.Inherited);
				break;
		}
		Frame(h);
		var (before, now) = Heights();
		Assert.Equal(now, before);
		Assert.Equal(between switch { "drop" => 3, "hide" => 2, _ => 1 }, now);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(3)]
	public void NewMeshWasWhereItIs(int framesBefore3d)
	{
		using var h = new RenderHarness(camera: false, device: new BlankDevice());
		for (var i = 0; i < framesBefore3d; i++)
			h.Frame();
		Assert.Equal((uint)framesBefore3d, h.GpuImages.FramesSent);
		h.App.AddPlugin(new PbrPlugin());
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		Cube(h, h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()), h.App.GetResource<Assets<StandardMaterial>>().Add(new()), 7);
		Frame(h);
		var table = ListOf(h).Table;
		Assert.Equal((1, 7), (table.Count, table.Worlds[0].Origin.X));
		Assert.Equal(table.Worlds[0], table.Before[0]);
	}

	[Fact]
	public void FirstFrameWithAnEffect()
	{
		var (h, cubes) = Row(100);
		using var _ = h;
		var camera = 0ul;
		foreach (var (entity, _) in h.App.GetWorld().Query<Data<Camera>>())
			camera = entity.Ref;
		var table = ListOf(h).Table;
		void MoveAll()
		{
			foreach (var cube in cubes)
				Move(cube);
			Frame(h);
		}
		for (var round = 0; round < 3; round++)
		{
			MoveAll();
			Assert.Empty(table.Before);
			h.App.GetWorld().Entity(camera).Set(new MotionBlur());
			Changes(ListOf(h));
			MoveAll();
			Assert.Equal(table.Worlds[..100], table.Before[..100]);
			// Whoever has a buffer of it has nothing of this one.
			Assert.Equal([(0, 100)], ListOf(h).TakeChanges(TableBuffer.Before).ToArray());
			MoveAll();
			Assert.All(Enumerable.Range(0, 100), i => Assert.Equal(1, table.Worlds[i].Origin.Y - table.Before[i].Origin.Y));
			h.App.GetWorld().Entity(camera).Unset<MotionBlur>();
		}
		MoveAll();
		Assert.Empty(table.Before);
		Assert.Empty(ListOf(h).TakeChanges(TableBuffer.Before).ToArray());
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void MeshThatMovesInItsBuffer(bool isOnGpu)
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		h.CullsOnGpu(isOnGpu);
		var (world, meshes) = (h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>());
		world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(Tonemapping.None).Set(new Camera3d()).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		var white = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { Unlit = true });
		var mesh = meshes.Add(Mesh.Rectangle(1, 1));
		Cube(h, mesh, white, 0);
		// So that it cannot grow where it is.
		Cube(h, meshes.Add(Mesh.Rectangle(0.1f, 0.1f)), white, 1.5f);
		h.Frame();
		var (gpu, list) = (h.Render.App.GetResource<GpuMeshes>(), ListOf(h));
		var first = gpu[mesh.Index].Vertices.First;
		Assert.Equal((255, 0), (h.Pixel(32, 32).R, h.Pixel(32, 5).R));
		meshes.GetMut(mesh) = Mesh.Sphere(1.9f);
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.NotEqual(first, gpu[mesh.Index].Vertices.First);
		Assert.Equal(1, list.Remakes);
		Assert.Equal((255, 255), (h.Pixel(32, 32).R, h.Pixel(32, 5).R));
	}

	[Fact]
	public void MaterialThatIsNotReady()
	{
		var (h, cubes) = Row(3);
		using var _ = h;
		// The one that will be added.
		var old = h.Images.Add(Image.FromPixels(1, 1, [1, 2, 3, 255]));
		h.Images.Remove(old);
		var image = old with { Generation = old.Generation + 1 };
		cubes[1].Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColorTexture = image }) });
		for (var i = 0; i < 3; i++)
		{
			var sent = h.GpuImages.FramesSent;
			Frame(h);
			Assert.Equal((sent + 1, 2, 1, 3, 2), (h.GpuImages.FramesSent, Drawn(h), ListOf(h).Remakes, ListOf(h).Table.Count, ListOf(h).Batches.Count));
		}
		Assert.Equal(image, h.Images.Add(Image.FromPixels(1, 1, [1, 2, 3, 255])));
		Frame(h);
		Assert.Equal((3, 1), (Drawn(h), ListOf(h).Remakes));
		h.Images.Remove(image);
		Frame(h);
		Assert.Equal((2, 1), (Drawn(h), ListOf(h).Remakes));
	}

	[Fact]
	public void SetInvisibleByAGame()
	{
		var (h, cubes) = Row(3);
		using var _ = h;
		h.App.AddSystem((Query<Data<ViewVisibility>> seen) =>
		{
			foreach (var (_, value) in seen)
				value.Ref.Value = false;
		}).InStage(Stage.PostUpdate).After(VisibilitySystems.Check).Build();
		Frame(h);
		Assert.Equal(3, Drawn(h));
		cubes[1].Set(Visibility.Hidden);
		Frame(h);
		Assert.Equal(2, Drawn(h));
	}

	[Fact]
	public void MissingTangents()
	{
		var (h, _) = Row(1);
		using var __ = h;
		var (meshes, materials) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		var flat = materials.Add(new());
		var bumps = h.Images.Add(Image.FromPixels(1, 1, [128, 128, 255, 255]));
		var bumpy = materials.Add(new() { NormalMapTexture = bumps });
		var bare = meshes.Add(Mesh.Cuboid());
		// Behind the camera, with a material that needs none.
		var cube = Cube(h, bare, flat, 0);
		cube.Get<Transform>().Translation.Z = 100;
		Frame(h);
		cube.Get<MeshMaterial3d<StandardMaterial>>().Material = bumpy;
		void ReportsOnly(Handle<Mesh> mesh)
		{
			h.Frame();
			var (source, error) = Assert.Single(h.Errors);
			Assert.Equal((GpuMeshes.NameOf(mesh), "It has no tangents, so what its material needs them for is left out, as normal maps, depth maps and anisotropy. Mesh.GenerateTangents makes them."), (source, error.Message));
			h.Errors.Clear();
		}
		ReportsOnly(bare);
		// Not again when the list is made anew, nor with another material.
		Cube(h, bare, materials.Add(new() { NormalMapTexture = bumps, Metallic = 1 }), 1);
		Frame(h);
		// The material that is there begins to need them.
		var second = meshes.Add(Mesh.Cuboid());
		Cube(h, second, flat, 2);
		Frame(h);
		materials.GetMut(flat).NormalMapTexture = bumps;
		ReportsOnly(second);
	}

	[Fact]
	public void BatchHasOneBufferOfEach()
	{
		var (h, cubes) = Row(1);
		using var _ = h;
		var meshes = h.App.GetResource<Assets<Mesh>>();
		var material = cubes[0].Get<MeshMaterial3d<StandardMaterial>>().Material;
		// More than there is room for in the first buffers: once of the indices alone, once of both. Then a small one again.
		Mesh manyIndices = Mesh.Rectangle(1, 1), many = new() { Positions = new Vector3[300_000] };
		manyIndices.Indices = [.. Enumerable.Repeat(manyIndices.Indices!, 50_000).SelectMany(all => all)];
		foreach (var mesh in new[] { manyIndices, many, Mesh.Cuboid() })
			Cube(h, meshes.Add(mesh), material, 0);
		Frame(h);
		var (gpu, list) = (h.Render.App.GetResource<GpuMeshes>(), ListOf(h));
		Assert.Equal([2, 1, 1], list.Batches.Select(batch => batch.Groups));
		Assert.Equal([0, 2, 3], list.Batches.Select(batch => batch.FirstGroup));
		Assert.Equal([(0, 0), (0, 1), (1, 2)], list.Batches.Select(batch => (batch.VertexBuffer, batch.IndexBuffer)));
		foreach (var batch in list.Batches)
		{
			for (var group = batch.FirstGroup; group < batch.FirstGroup + batch.Groups; group++)
				Assert.Equal((batch.VertexBuffer, batch.IndexBuffer), (gpu[list.MeshOf(group)].Vertices.Buffer, gpu[list.MeshOf(group)].Indices.Buffer));
		}
		Assert.Equal(4, Drawn(h));
	}

	[Fact]
	public void RowIsOneCacheLine() => Assert.Equal(64, Unsafe.SizeOf<MeshRow<StandardMaterial>>());

	[Theory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	[InlineData(1e20f)]
	public void WhatIsTooFarAwayComesBack(float x)
	{
		var (h, cubes) = Row(3);
		using var _ = h;
		var list = ListOf(h);
		Frame(h);
		Changes(list);
		cubes[1].Get<Transform>().Translation.X = x;
		(int, int)[] none = [], all = [(0, 3)];
		// What is no number is seen by nobody. What is only too large to compute with is not culled.
		var isSeen = float.IsFinite(x);
		for (var i = 0; i < 2; i++)
		{
			Frame(h);
			Assert.Equal(i == 0 ? [all, none, all] : [none, none, none], Changes(list));
			Assert.Equal(isSeen ? 3 : 2, Drawn(h));
			Assert.Equal((0u, isSeen ? 1u : 0), (list.Table.Bounds[1].Group & CullBounds.Culled, list.Table.Bounds[1].Layers));
		}
		cubes[1].Get<Transform>().Translation.X = 1;
		Frame(h);
		Assert.Equal([all, none, all], Changes(list));
		Assert.Equal(3, Drawn(h));
		// Behind the camera it is culled again.
		cubes[1].Get<Transform>().Translation.Z = 100;
		Frame(h);
		Assert.Equal([all, none, none], Changes(list));
		Assert.Equal(2, Drawn(h));
	}

	private struct ByIndex : IMaterial<ByIndex>
	{
		public float First;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, First);
	}

	[GpuFact]
	public void VertexIndexCountsFromThePlace()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var (world, meshes) = (h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>());
		h.App.AddPlugin(new MaterialPlugin<ByIndex>
		{
			VertexShader = h.Shaders.Add(new() { ImportName = "test::by_index", Source = """
				#import tinyecs::mesh3d
				@group(2) @binding(0) var<uniform> first: f32;
				@vertex fn vertex(in: VertexInput, @builtin(vertex_index) i: u32) -> VertexOutput {
					var out = mesh3d_vertex(in);
					let n = i - u32(first);
					out.color = vec4f(f32(n == 0), f32(n == 1), f32(n == 2), 1);
					return out;
				}
				""" }),
			FragmentShader = h.Shaders.Add(new() { ImportName = "test::its_colour", Source = """
				#import tinyecs::mesh3d
				@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return apply_alpha_mode(in.color); }
				""" }),
		});
		world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(Tonemapping.None).Set(new Camera3d()).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		meshes.Add(Mesh.Cuboid());
		var triangle = meshes.Add(Mesh.Triangle(new(-1.8f, -1.8f), new(1.8f, -1.8f), new(0, 1.8f)));
		var materials = h.App.GetResource<Assets<ByIndex>>();
		var material = materials.Add(new());
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = triangle }).Set(new MeshMaterial3d<ByIndex> { Material = material });
		h.Frame();
		var first = h.Render.App.GetResource<GpuMeshes>()[triangle.Index].Vertices.First;
		// The cube has 24, and is before it.
		Assert.True(first >= 24);
		// None of them is one of the first three.
		Assert.Equal((0, 0, 0, 255), h.Pixel(32, 40));
		materials.GetMut(material).First = first;
		h.Frame();
		Assert.Empty(h.Errors);
		var (left, right, top) = (h.Pixel(8, 57), h.Pixel(55, 57), h.Pixel(32, 10));
		Assert.True(left.R > 200 && left.G < 100 && left.B < 100, left.ToString());
		Assert.True(right.G > 200 && right.R < 100 && right.B < 100, right.ToString());
		Assert.True(top.B > 200 && top.R < 100 && top.G < 100, top.ToString());
	}

	[Fact]
	public void SpawningTakesOneRemake()
	{
		var (h, cubes) = Row(10, isBlurred: true);
		using var _ = h;
		var list = ListOf(h);
		Frame(h);
		Frame(h);
		Assert.Equal(1, list.Remakes);
		Cube(h, cubes[0].Get<Mesh3d>().Mesh, cubes[0].Get<MeshMaterial3d<StandardMaterial>>().Material, -5);
		Frame(h);
		Assert.Equal(2, list.Remakes);
		Frame(h);
		Frame(h);
		Assert.Equal(2, list.Remakes);
	}

	[GpuTheory]
	[InlineData("rest", false)]
	[InlineData("move", false)]
	[InlineData("churn", false)]
	[InlineData("rest", true)]
	[InlineData("move", true)]
	[InlineData("churn", true)]
	public void ThousandThingsAllocateNothing(string what, bool isOnGpu)
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), executor: new ThreadedSystemExecutor(4));
		h.CullsOnGpu(isOnGpu);
		h.App.FewThings = 100;
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		var meshes = Enumerable.Range(1, 4).Select(i => h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(i))).ToArray();
		var materials = new StandardMaterial[] { new(), new() { AlphaMode = AlphaMode.Blend } }.Select(h.App.GetResource<Assets<StandardMaterial>>().Add).ToArray();
		var cubes = new Queue<EntityView>(Enumerable.Range(0, 1000).Select(i => Cube(h, meshes[i % 4], materials[i % 7 / 6], i % 20 - 10)));
		var list = ListOf(h);
		// All but what the world does with the things: from the last stage of the game to the end of the frame.
		long before = 0, bytes = 0;
		h.App.AddSystem(() => before = WorkerBytes.Of(h.App)).InStage(Stage.Last).Build();
		void Step(int i)
		{
			if (what == "move")
			{
				foreach (var cube in cubes)
					Move(cube);
			}
			if (what == "churn")
			{
				cubes.Dequeue().Delete();
				cubes.Enqueue(Cube(h, meshes[i % 4], materials[i % 7 / 6], i % 20 - 10));
			}
			h.App.Update();
			bytes += WorkerBytes.Of(h.App) - before;
		}
		for (var i = 0; i < 100; i++)
			Step(i);
		// In rounds, for the reason that WorkerBytes.OfWarmFrames has.
		var least = long.MaxValue;
		for (var round = 0; round < 5 && least > 0; round++)
		{
			var remakes = list.Remakes;
			bytes = 0;
			for (var i = 0; i < 100; i++)
				Step(i);
			least = Math.Min(least, bytes);
			Assert.Equal((1000, what == "churn" ? 100 : 0), (list.Table.Count, list.Remakes - remakes));
		}
		Assert.Empty(h.Errors);
		Assert.Equal(isOnGpu, h.Render.App.GetResource<Mesh3dDrawer<StandardMaterial>>().IsOnGpu);
		Assert.Equal(0, least);
	}
}
