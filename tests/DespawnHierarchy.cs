using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using TinyEcs.Bevy;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class DespawnHierarchyTests
	{
		private struct Owns { }
		private struct Hp { public int Value; }

		private const int Deep = 100_000;

		// --- What handlers see, in order, over a tree with several branches -------------------------------

		// Everything a handler can still read of an entity, its parent and its children, in one line per event.
		private sealed class Recorder
		{
			public readonly App App = new(ThreadingMode.Single);
			public readonly World World;
			public readonly List<string> Lines = new();
			private readonly Dictionary<ulong, string> _names = new();

			public Recorder(CleanupPolicy owns)
			{
				World = App.GetWorld();
				World.OnEntityDeleted += (_, id) => Add("deleted", id);
				App.AddObserver<OnDespawn>(t => Add("OnDespawn", t.EntityId));
				App.AddObserver<OnRemove<Hp>>(t => Add("OnRemove<Hp>", t.EntityId));
				App.AddObserver<OnRemove<Parent>>(t => Add("OnRemove<Parent>", t.EntityId));
				App.AddObserver<OnRemove<Children>>(t => Add("OnRemove<Children>", t.EntityId));
				App.AddObserver<OnRemove<Parent<Owns>>>(t => Add("OnRemove<Parent<Owns>>", t.EntityId));
				App.AddObserver<OnRemove<Children<Owns>>>(t => Add("OnRemove<Children<Owns>>", t.EntityId));
				World.SetCleanupPolicy<Owns>(owns);
				World.OnEntityDeleted += (_, id) => Add("deleted, last", id);
			}

			public ulong Spawn(string name, ulong parent = 0, ulong owner = 0)
			{
				ulong id = World.Entity().Set(new Hp { Value = _names.Count });
				_names[id] = name;
				if (parent != 0)
					World.AddChild(parent, id);
				if (owner != 0)
					World.AddChild<Owns>(owner, id);
				return id;
			}

			private string Name(ulong id) => _names.GetValueOrDefault(id, "new") + (World.Exists(id) ? "" : "+");

			private string Read(ulong id)
			{
				if (!World.Exists(id))
					return "dead";
				var text = Name(id);
				if (World.Has<Hp>(id))
					text += " hp " + World.Get<Hp>(id).Value;
				if (World.GetParent(id) != 0)
					text += " in " + Name(World.GetParent(id));
				if (World.Has<Parent>(id))
					text += " Parent " + Name(World.Get<Parent>(id).Id);
				if (World.Has<Children>(id))
					text += " Children" + Names(World.Get<Children>(id).GetEnumerator());
				if (World.GetParent<Owns>(id) != 0)
					text += " of " + Name(World.GetParent<Owns>(id));
				if (World.Has<Parent<Owns>>(id))
					text += " Owner " + Name(World.Get<Parent<Owns>>(id).Id);
				if (World.Has<Children<Owns>>(id))
					text += " Owned" + Names(World.Get<Children<Owns>>(id).GetEnumerator());
				return text;
			}

			private string Names(List<ulong>.Enumerator ids)
			{
				var text = "[";
				while (ids.MoveNext())
					text += (text.Length > 1 ? " " : "") + Name(ids.Current);
				return text + "]";
			}

			private void Add(string what, ulong id)
			{
				if (!_names.ContainsKey(id))
					return;
				var parent = World.Has<Parent>(id) ? (ulong)World.Get<Parent>(id).Id : 0;
				Lines.Add($"{what}: {Read(id)}" + (parent != 0 ? $" | {Read(parent)}" : ""));
			}

			public string State(params ulong[] ids) => string.Join("\n", ids.Select(Read));
		}

		[Theory]
		[InlineData(CleanupPolicy.DeleteDescendants)]
		[InlineData(CleanupPolicy.UnlinkDescendants)]
		public void HandlersSeeATreeInThisOrder(CleanupPolicy owns)
		{
			var r = new Recorder(owns);
			var top = r.Spawn("top");
			var before = r.Spawn("before", top);
			var root = r.Spawn("root", top);
			var after = r.Spawn("after", top);
			var a = r.Spawn("a", root);
			var a1 = r.Spawn("a1", a);
			r.Spawn("a11", a1);
			r.Spawn("a2", a);
			var b = r.Spawn("b", root);
			r.Spawn("c", root);
			// Chains that change the relationship at each level, and an entity in both.
			var d = r.Spawn("d", owner: b);
			var d1 = r.Spawn("d1", d);
			var d2 = r.Spawn("d2", owner: d1);
			var d3 = r.Spawn("d3", owner: d2);
			var e = r.Spawn("e", owner: d);
			var f = r.Spawn("f", owner: e);
			r.Spawn("both", a1, b);

			r.Lines.Clear();
			r.World.Delete(root);

			var expected = owns == CleanupPolicy.DeleteDescendants ? Deleted : Unlinked;
			Assert.Equal(expected, "\n" + string.Join("\n", r.Lines) + "\n--\n" + r.State(top, before, after, d, d1, d2, d3, e, f) + "\n", ignoreLineEndingDifferences: true);
		}

		private const string Deleted = @"
OnRemove<Parent>: root hp 2 Parent top Children[a b c] | top hp 0 Children[before root after]
OnRemove<Parent>: a hp 4 Parent root Children[a1 a2] | root hp 2 Children[a b c]
OnRemove<Parent>: a1 hp 5 Parent a Children[a11 both] | a hp 4 Children[a1 a2]
OnRemove<Parent>: a11 hp 6 Parent a1 | a1 hp 5 Children[a11 both]
deleted: a11 hp 6
OnDespawn: a11 hp 6
deleted, last: a11 hp 6
OnRemove<Hp>: a11 hp 6
OnRemove<Parent>: both hp 16 Parent a1 of b Owner b | a1 hp 5 Children[a11+ both]
deleted: both hp 16 of b Owner b
OnDespawn: both hp 16 of b Owner b
OnRemove<Parent<Owns>>: both hp 16 Owner b
deleted, last: both hp 16
OnRemove<Hp>: both hp 16
OnRemove<Children>: a1 hp 5 Children[]
deleted: a1 hp 5
OnDespawn: a1 hp 5
deleted, last: a1 hp 5
OnRemove<Hp>: a1 hp 5
OnRemove<Parent>: a2 hp 7 Parent a | a hp 4 Children[a1+ a2]
deleted: a2 hp 7
OnDespawn: a2 hp 7
deleted, last: a2 hp 7
OnRemove<Hp>: a2 hp 7
OnRemove<Children>: a hp 4 Children[]
deleted: a hp 4
OnDespawn: a hp 4
deleted, last: a hp 4
OnRemove<Hp>: a hp 4
OnRemove<Parent>: b hp 8 Parent root Owned[d] | root hp 2 Children[a+ b c]
deleted: b hp 8 Owned[d]
OnDespawn: b hp 8 Owned[d]
OnRemove<Parent<Owns>>: d hp 10 Children[d1] Owner b Owned[e]
OnRemove<Parent>: d1 hp 11 Parent d Owned[d2] | d hp 10 Children[d1] Owned[e]
deleted: d1 hp 11 Owned[d2]
OnDespawn: d1 hp 11 Owned[d2]
OnRemove<Parent<Owns>>: d2 hp 12 Owner d1 Owned[d3]
deleted: d2 hp 12 Owned[d3]
OnDespawn: d2 hp 12 Owned[d3]
OnRemove<Parent<Owns>>: d3 hp 13 Owner d2
deleted: d3 hp 13
OnDespawn: d3 hp 13
deleted, last: d3 hp 13
OnRemove<Hp>: d3 hp 13
OnRemove<Children<Owns>>: d2 hp 12 Owned[]
deleted, last: d2 hp 12
OnRemove<Hp>: d2 hp 12
OnRemove<Children<Owns>>: d1 hp 11 Owned[]
deleted, last: d1 hp 11
OnRemove<Hp>: d1 hp 11
OnRemove<Children>: d hp 10 Children[] Owned[e]
deleted: d hp 10 Owned[e]
OnDespawn: d hp 10 Owned[e]
OnRemove<Parent<Owns>>: e hp 14 Owner d Owned[f]
deleted: e hp 14 Owned[f]
OnDespawn: e hp 14 Owned[f]
OnRemove<Parent<Owns>>: f hp 15 Owner e
deleted: f hp 15
OnDespawn: f hp 15
deleted, last: f hp 15
OnRemove<Hp>: f hp 15
OnRemove<Children<Owns>>: e hp 14 Owned[]
deleted, last: e hp 14
OnRemove<Hp>: e hp 14
OnRemove<Children<Owns>>: d hp 10 Owned[]
deleted, last: d hp 10
OnRemove<Hp>: d hp 10
OnRemove<Children<Owns>>: b hp 8 Owned[]
deleted, last: b hp 8
OnRemove<Hp>: b hp 8
OnRemove<Parent>: c hp 9 Parent root | root hp 2 Children[a+ b+ c]
deleted: c hp 9
OnDespawn: c hp 9
deleted, last: c hp 9
OnRemove<Hp>: c hp 9
OnRemove<Children>: root hp 2 Children[]
deleted: root hp 2
OnDespawn: root hp 2
deleted, last: root hp 2
OnRemove<Hp>: root hp 2
--
top hp 0 Children[before after]
before hp 1 in top Parent top
after hp 3 in top Parent top
dead
dead
dead
dead
dead
dead
";
		private const string Unlinked = @"
OnRemove<Parent>: root hp 2 Parent top Children[a b c] | top hp 0 Children[before root after]
OnRemove<Parent>: a hp 4 Parent root Children[a1 a2] | root hp 2 Children[a b c]
OnRemove<Parent>: a1 hp 5 Parent a Children[a11 both] | a hp 4 Children[a1 a2]
OnRemove<Parent>: a11 hp 6 Parent a1 | a1 hp 5 Children[a11 both]
deleted: a11 hp 6
OnDespawn: a11 hp 6
deleted, last: a11 hp 6
OnRemove<Hp>: a11 hp 6
OnRemove<Parent>: both hp 16 Parent a1 of b Owner b | a1 hp 5 Children[a11+ both]
deleted: both hp 16 of b Owner b
OnDespawn: both hp 16 of b Owner b
OnRemove<Parent<Owns>>: both hp 16 Owner b
deleted, last: both hp 16
OnRemove<Hp>: both hp 16
OnRemove<Children>: a1 hp 5 Children[]
deleted: a1 hp 5
OnDespawn: a1 hp 5
deleted, last: a1 hp 5
OnRemove<Hp>: a1 hp 5
OnRemove<Parent>: a2 hp 7 Parent a | a hp 4 Children[a1+ a2]
deleted: a2 hp 7
OnDespawn: a2 hp 7
deleted, last: a2 hp 7
OnRemove<Hp>: a2 hp 7
OnRemove<Children>: a hp 4 Children[]
deleted: a hp 4
OnDespawn: a hp 4
deleted, last: a hp 4
OnRemove<Hp>: a hp 4
OnRemove<Parent>: b hp 8 Parent root Owned[d] | root hp 2 Children[a+ b c]
deleted: b hp 8 Owned[d]
OnDespawn: b hp 8 Owned[d]
OnRemove<Parent<Owns>>: d hp 10 Children[d1] Owner b Owned[e]
OnRemove<Parent<Owns>>: e hp 14 Owner d Owned[f]
OnRemove<Parent<Owns>>: f hp 15 Owner e
OnRemove<Children<Owns>>: e hp 14 Owned[]
OnRemove<Children<Owns>>: d hp 10 Children[d1] Owned[]
OnRemove<Children<Owns>>: b hp 8 Owned[]
deleted, last: b hp 8
OnRemove<Hp>: b hp 8
OnRemove<Parent>: c hp 9 Parent root | root hp 2 Children[a+ b+ c]
deleted: c hp 9
OnDespawn: c hp 9
deleted, last: c hp 9
OnRemove<Hp>: c hp 9
OnRemove<Children>: root hp 2 Children[]
deleted: root hp 2
OnDespawn: root hp 2
deleted, last: root hp 2
OnRemove<Hp>: root hp 2
--
top hp 0 Children[before after]
before hp 1 in top Parent top
after hp 3 in top Parent top
d hp 10 Children[d1]
d1 hp 11 in d Parent d Owned[d2]
d2 hp 12 of d1 Owner d1 Owned[d3]
d3 hp 13 of d2 Owner d2
e hp 14
f hp 15
";

		// --- Handlers that change the tree they are called from ------------------------------------------

		// root { a { a1 }, b { b1 }, c } beside other; the action runs in the OnDespawn of a1.
		private static (Recorder R, ulong[] Ids) DespawnWith(Action<World, ulong[]> action, bool deferred = false)
		{
			var r = new Recorder(CleanupPolicy.UnlinkDescendants);
			var root = r.Spawn("root");
			var a = r.Spawn("a", root);
			var b = r.Spawn("b", root);
			ulong[] ids = [root, a, r.Spawn("a1", a), b, r.Spawn("b1", b), r.Spawn("c", root), r.Spawn("other")];
			var ran = false;
			r.App.AddObserver<OnDespawn>(t =>
			{
				if (ran || t.EntityId != ids[2])
					return;
				ran = true;
				action(r.World, ids);
			});

			r.Lines.Clear();
			if (deferred)
				r.World.Deferred(w => w.Delete(root));
			else
				r.World.Delete(root);

			Assert.True(ran);
			Assert.All(ids[..3], id => Assert.False(r.World.Exists(id)));
			var despawned = r.Lines.Where(l => l.StartsWith("OnDespawn")).Select(l => l.Split(' ')[1]).ToArray();
			Assert.Equal(despawned.Distinct(), despawned);
			return (r, ids);
		}

		private static string[] Order(Recorder r)
			=> r.Lines.Where(l => l.StartsWith("OnDespawn")).Select(l => l.Split(' ')[1]).ToArray();

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AHandlerDespawnsASiblingThatWaits(bool deferred)
		{
			var (r, _) = DespawnWith((w, ids) => w.Delete(ids[3]), deferred);
			Assert.Equal(["a1", "b1", "b", "a", "c", "root"], Order(r));
		}

		[Theory]
		[InlineData(0, false)]
		[InlineData(1, false)]
		[InlineData(2, false)]
		[InlineData(0, true)]
		public void AHandlerDespawnsWhatIsBeingDespawned(int which, bool deferred)
		{
			var (r, _) = DespawnWith((w, ids) => w.Delete(ids[which]), deferred);
			Assert.Equal(["a1", "a", "b1", "b", "c", "root"], Order(r));
		}

		[Theory]
		[InlineData(0)]
		[InlineData(1)]
		[InlineData(2)]
		public void AChildLinkedToTheDyingIsOnlyUnlinked(int parent)
		{
			ulong late = 0, below = 0;
			var (r, _) = DespawnWith((w, ids) =>
			{
				late = w.Entity();
				below = w.Entity();
				w.AddChild(ids[parent], late);
				w.AddChild(late, below);
			});
			Assert.True(r.World.Exists(late));
			Assert.Equal(0ul, (ulong)r.World.GetParent(late));
			Assert.False(r.World.Has<Parent>(late));
			Assert.Equal(late, (ulong)r.World.GetParent(below));
		}

		[Fact]
		public void AHandlerSpawnsAChildUnderASiblingThatWaits()
		{
			ulong late = 0, below = 0;
			var (r, _) = DespawnWith((w, ids) =>
			{
				late = w.Entity();
				below = w.Entity();
				w.AddChild(ids[3], late);
				w.AddChild(late, below);
			});
			Assert.False(r.World.Exists(late));
			Assert.False(r.World.Exists(below));
		}

		[Fact]
		public void AHandlerThatAnswersEachDespawnWithAChildOfTheDyingEnds()
		{
			using var world = new World();
			ulong root = world.Entity(), child = world.Entity();
			world.AddChild(root, child);
			var calls = 0;
			world.OnEntityDeleted += (_, id) =>
			{
				Assert.True(++calls < 100);
				world.AddChild(id, world.Entity());
			};

			world.Delete(root);
			Assert.Equal(2, calls);
			Assert.Equal(2, world.EntityCount);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AChildLinkedToTheDyingCanBeTakenAwayAgain(bool delete)
		{
			var r = new Recorder(CleanupPolicy.UnlinkDescendants);
			var root = r.Spawn("root");
			var a = r.Spawn("a", root);
			var other = r.Spawn("other");
			r.World.OnEntityDeleted += (_, id) =>
			{
				if (id == a)
					r.World.AddChild(root, other);
				else if (id == root && delete)
					r.World.Delete(other);
				else if (id == root)
					r.World.RemoveChild(other);
			};

			r.World.Delete(root);
			Assert.False(r.World.Exists(root));
			Assert.Equal(!delete, r.World.Exists(other));
			Assert.Equal(0ul, (ulong)r.World.GetParent(other));
		}

		[Fact]
		public void AHandlerLinksATypedChildToTheDying()
		{
			ulong late = 0;
			var (r, _) = DespawnWith((w, ids) =>
			{
				late = w.Entity();
				w.AddChild<Hp>(ids[2], late); // the first use of the relationship
			});
			Assert.True(r.World.Exists(late));
			Assert.False(r.World.Has<Parent<Hp>>(late));
			Assert.Equal(0ul, (ulong)r.World.GetParent<Hp>(late));
		}

		[Fact]
		public void AHandlerMovesAnotherEntityIntoTheDyingTree()
		{
			var (r, ids) = DespawnWith((w, ids) => w.AddChild(ids[3], ids[6]));
			Assert.Equal(["a1", "a", "b1", "other", "b", "c", "root"], Order(r));
			Assert.False(r.World.Exists(ids[6]));
		}

		[Fact]
		public void AHandlerMovesAChildOfAWaitingSiblingOut()
		{
			var (r, ids) = DespawnWith((w, ids) => w.AddChild(ids[6], ids[4]));
			Assert.Equal(["a1", "a", "b", "c", "root"], Order(r));
			Assert.Equal(ids[6], (ulong)r.World.GetParent(ids[4]));
			Assert.Equal(ids[6], (ulong)r.World.Get<Parent>(ids[4]).Id);
		}

		[Fact]
		public void AHandlerUnlinksASiblingThatWaits()
		{
			var (r, ids) = DespawnWith((w, ids) => w.RemoveChild(ids[3]));
			Assert.True(r.World.Exists(ids[3]));
			Assert.Equal(0ul, (ulong)r.World.GetParent(ids[3]));
			Assert.False(r.World.Has<Parent>(ids[3]));
			Assert.Equal(ids[3], (ulong)r.World.GetParent(ids[4]));
			Assert.Equal(ids[3], (ulong)r.World.Get<Parent>(ids[4]).Id);
		}

		[Fact]
		public void AHandlerMovesASiblingThatWaitsOut()
		{
			var (r, ids) = DespawnWith((w, ids) => w.AddChild(ids[6], ids[3]));
			Assert.Equal(["a1", "a", "c", "root"], Order(r));
			Assert.Equal("other hp 6 Children[b]\nb hp 2 in other Parent other Children[b1]\nb1 hp 4 in b Parent b", r.State(ids[6], ids[3], ids[4]));
		}

		[Fact]
		public void AHandlerLinksASiblingThatWaitsAnew()
		{
			var (r, ids) = DespawnWith((w, ids) =>
			{
				w.RemoveChild(ids[3]);
				w.AddChild(ids[0], ids[3]);
			});
			Assert.Equal(["a1", "a", "c", "root"], Order(r));
			Assert.Equal("b hp 2 Children[b1]\nb1 hp 4 in b Parent b", r.State(ids[3], ids[4]));
		}

		[Fact]
		public void AHandlerMovesASiblingThatWaitsToBeUnlinked()
		{
			var r = new Recorder(CleanupPolicy.UnlinkDescendants);
			var root = r.Spawn("root");
			var a = r.Spawn("a", owner: root);
			var b = r.Spawn("b", owner: root);
			var x = r.Spawn("x");
			var y = r.Spawn("y");
			r.App.AddObserver<OnRemove<Parent<Owns>>>(t =>
			{
				if (t.EntityId == a)
					r.World.AddChild<Owns>(x, b);
			});

			r.World.Delete(root);
			Assert.Equal("a hp 1\nb hp 2 of x Owner x\nx hp 3 Owned[b]", r.State(a, b, x));
			r.World.AddChild<Owns>(y, b);
			r.World.Delete(x);
			Assert.Equal("b hp 2 of y Owner y\ny hp 4 Owned[b]", r.State(b, y));
		}

		[Fact]
		public void AHandlerSpawnsWithTheIdsOfTheDeleted()
		{
			using var world = new World();
			ulong root = world.Entity(), a = world.Entity(), b = world.Entity(), b1 = world.Entity(), late = 0, below = 0;
			world.AddChild(root, a);
			world.AddChild(root, b);
			world.AddChild(b, b1);
			world.OnEntityDeleted += (_, id) =>
			{
				if (id != a)
					return;
				world.Delete(b);
				(late, below) = (world.Entity(), world.Entity());
				world.AddChild(late, below);
			};

			world.Delete(root);
			Assert.Equal(new[] { (uint)b, (uint)b1 }.Order(), new[] { (uint)late, (uint)below }.Order());
			Assert.Equal(2, world.EntityCount);
			Assert.Equal(late, (ulong)world.GetParent(below));
			world.Delete(late);
			Assert.Equal(0, world.EntityCount);
		}

		[Fact]
		public void AHandlerDeletesInASecondWorldThatDeletesInTheFirst()
		{
			using var second = new World();
			ulong top = second.Entity(), first = second.Entity(), last = second.Entity();
			second.AddChild(top, first);
			second.AddChild(top, last);
			World? one = null;
			ulong b = 0;
			second.OnEntityDeleted += (_, id) =>
			{
				if (id == first)
					one!.Delete(b);
			};

			var (r, _) = DespawnWith((w, ids) =>
			{
				(one, b) = (w, ids[3]);
				second.Delete(top);
			});
			Assert.Equal(["a1", "b1", "b", "a", "c", "root"], Order(r));
			Assert.False(second.Exists(top) || second.Exists(first) || second.Exists(last));
		}

		[Fact]
		public void AHandlerLinksTheDyingToAnotherParent()
		{
			var (r, ids) = DespawnWith((w, ids) => w.AddChild(ids[6], ids[2]));
			Assert.Equal("other hp 6", r.State(ids[6]));
			Assert.Equal(0ul, (ulong)r.World.GetParent(ids[2]));
			r.World.Delete(ids[6]);
			Assert.False(r.World.Exists(ids[6]));
		}

		[Fact]
		public void AHandlerLinksTheDyingAndDeletesAnother()
		{
			using var world = new World();
			ulong dying = world.Entity(), other = world.Entity(), third = world.Entity();
			world.OnEntityDeleted += (w, id) =>
			{
				if (id != dying)
					return;
				w.AddChild(other, dying);
				w.Delete(third);
			};
			world.Delete(dying);
			Assert.False(world.Has<Children>(other));
		}

		[Fact]
		public void AHandlerLinksToTheDyingAndADeleteItCatchesThrows()
		{
			using var world = new World();
			ulong dying = world.Entity(), late = world.Entity(), third = world.Entity();
			world.OnEntityDeleted += (w, id) =>
			{
				if (id == third)
					throw new InvalidOperationException();
				w.AddChild(dying, late);
				Assert.Throws<InvalidOperationException>(() => w.Delete(third));
			};
			world.Delete(dying);
			Assert.False(world.Has<Parent>(late));
			Assert.Equal(0ul, (ulong)world.GetParent(late));
		}

		[Fact]
		public void AHandlerMovesALateChildWhileAnotherIsUnlinked()
		{
			using var world = new World();
			ulong dying = world.Entity(), other = world.Entity(), first = world.Entity(), second = world.Entity();
			world.OnEntityDeleted += (w, _) =>
			{
				w.AddChild(dying, first);
				w.AddChild(dying, second);
			};
			world.OnComponentUnset += (w, id, _) =>
			{
				if (id == first)
					w.AddChild(other, second);
			};
			world.Delete(dying);
			Assert.Equal(0ul, (ulong)world.GetParent(first));
			Assert.Equal(other, (ulong)world.GetParent(second));
			Assert.Equal(other, (ulong)world.Get<Parent>(second).Id);
		}

		[Fact]
		public void AHandlerOfTheUnlinkedMovesItOutOfTheDyingTree()
		{
			using var world = new World();
			ulong root = world.Entity(), child = world.Entity(), below = world.Entity(), other = world.Entity();
			world.AddChild(root, child);
			world.AddChild(child, below);
			var parent = world.Component<Parent>().ID;
			world.OnComponentUnset += (w, id, component) =>
			{
				if (id == child && component.ID == parent)
					w.AddChild(other, child);
			};
			world.Delete(root);
			Assert.Equal(other, (ulong)world.Get<Parent>(child).Id);
			Assert.Equal(child, (ulong)world.Get<Parent>(below).Id);
		}

		[Fact]
		public void AfterAHandlerThrewTheRestCanBeDespawned()
		{
			using var world = new World();
			ulong root = world.Entity(), mid = world.Entity(), leaf = world.Entity();
			world.AddChild(root, mid);
			world.AddChild(mid, leaf);
			var throws = true;
			world.OnEntityDeleted += (_, id) =>
			{
				if (throws && id == leaf)
					throw new InvalidOperationException();
			};

			Assert.Throws<InvalidOperationException>(() => world.Delete(root));
			throws = false;
			foreach (var id in new[] { leaf, mid, root })
			{
				Assert.True(world.Exists(id));
				world.Delete(id);
				Assert.False(world.Exists(id));
			}
		}

		// --- Deep hierarchies ----------------------------------------------------------------------------

		public enum Link { BuiltIn, TypedDelete, TypedUnlink, Alternating }
		public enum Way { Delete, Commands, Deferred }

		public static IEnumerable<object[]> LinksAndWays()
			=> from link in Enum.GetValues<Link>() from way in Enum.GetValues<Way>() select new object[] { link, way };

		[Theory]
		[MemberData(nameof(LinksAndWays))]
		public void ADeepChainIsDespawnedOnASmallStack(Link link, Way way)
		{
			OnASmallStack(() =>
			{
				var app = new App(ThreadingMode.Single);
				var world = app.GetWorld();
				world.SetCleanupPolicy<Owns>(link == Link.TypedUnlink ? CleanupPolicy.UnlinkDescendants : CleanupPolicy.DeleteDescendants);
				var ids = new ulong[Deep];
				for (var i = 0; i < Deep; i++)
				{
					ids[i] = world.Entity();
					if (i == 0)
						continue;
					if (link == Link.BuiltIn || link == Link.Alternating && i % 2 == 0)
						world.AddChild(ids[i - 1], ids[i]);
					else
						world.AddChild<Owns>(ids[i - 1], ids[i]);
				}
				var despawned = 0;
				app.AddObserver<OnDespawn>(_ => despawned++);

				switch (way)
				{
					case Way.Delete:
						world.Delete(ids[0]);
						break;
					case Way.Commands:
						app.AddSystem((Commands commands) => commands.Entity(ids[0]).Despawn()).InStage(Stage.Update).Build();
						app.Update();
						break;
					case Way.Deferred:
						world.BeginDeferred();
						world.Delete(ids[0]);
						world.EndDeferred();
						break;
				}

				Assert.False(world.Exists(ids[0]));
				Assert.Equal(link == Link.TypedUnlink ? 1 : Deep, despawned);
				for (var i = 1; i < Deep; i++)
				{
					if (link != Link.TypedUnlink)
						Assert.False(world.Exists(ids[i]));
					else
						Assert.False(world.Has<Parent<Owns>>(ids[i]) || world.Has<Children<Owns>>(ids[i]));
				}
			});
		}

		private static void OnASmallStack(Action action)
		{
			ExceptionDispatchInfo? error = null;
			var thread = new Thread(() =>
			{
				try { action(); }
				catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
			}, 256 * 1024);
			thread.Start();
			thread.Join();
			error?.Throw();
		}
	}
}
