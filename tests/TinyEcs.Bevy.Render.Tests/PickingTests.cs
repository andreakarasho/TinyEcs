using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What <see cref="PickingPlugin"/> makes of the hits that a backend gives it.</summary>
public class PickingTests
{
	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new PickingPlugin());
	private readonly Dictionary<ulong, string> _names = [];
	private readonly List<string> _log = [];
	private readonly List<(ulong Entity, float Order, float Depth)> _under = [];
	private Vector2 _at;
	private MouseButtons _down;
	private bool _isActive = true;
	private float _now;

	public PickingTests()
	{
		_app.AddSystem((ResMut<PointerHits> hits) =>
		{
			foreach (var (entity, order, depth) in _under)
				hits.Value.Add(entity, new() { Depth = depth, Camera = 77 }, order);
		}).InStage(PickingPlugin.PickingStage).InSet(PickingSystems.Backend).Build();
		Log<PointerOver>(_ => "over");
		Log<PointerOut>(_ => "out");
		Log<PointerEnter>(_ => "enter");
		Log<PointerLeave>(_ => "leave");
		Log<PointerMove>(e => $"move {e.Delta.X}");
		Log<PointerPress>(e => $"press {e.Button} {e.Count}");
		Log<PointerRelease>(e => $"release {e.Button}");
		Log<PointerClick>(e => $"click {e.Button} {e.Count} {e.Duration.TotalMilliseconds}{(e.WasDragged ? " dragged" : "")}");
		Log<PointerCancel>(e => $"cancel {e.Button}");
		Log<PointerDragStart>(_ => "dragstart");
		Log<PointerDrag>(e => $"drag {e.Delta.X} {e.Distance.X}");
		Log<PointerDragEnd>(e => $"dragend {e.Distance.X}");
		Log<PointerDragEnter>(e => $"dragenter {_names[e.Dragged]}");
		Log<PointerDragOver>(e => $"dragover {_names[e.Dragged]}");
		Log<PointerDragLeave>(e => $"dragleave {_names[e.Dragged]}");
		Log<PointerDragDrop>(e => $"drop {_names[e.Dropped]}");
	}

	private World World => _app.GetWorld();

	private void Log<T>(Func<T, string> what) where T : struct => _app.AddObserver<On<T>>(trigger => _log.Add($"{_names[trigger.EntityId]}: {what(trigger.Event)}"));

	private EntityView Spawn(string name, EntityView? parent = null)
	{
		var entity = World.Entity();
		_names[entity.ID] = name;
		if (parent is { } above)
			above.AddChild(entity.ID);
		return entity;
	}

	/// <summary>A frame of 100 ms.</summary>
	private string[] Frame(params EntityView[] under)
	{
		_under.Clear();
		for (var i = 0; i < under.Length; i++)
			_under.Add((under[i].ID, 0, i));
		_now += 100;
		_app.GetResource<Time>().Total = _now;
		var mouse = _app.GetResource<MouseInput>();
		mouse.SetSnapshot(_at, _down, active: _isActive);
		mouse.Update(_now);
		_log.Clear();
		_app.Update();
		return [.. _log];
	}

	[Fact]
	public void ComesOverAndLeaves()
	{
		var (a, b) = (Spawn("a"), Spawn("b"));
		Assert.Empty(Frame());
		Assert.Equal(["a: enter", "a: over"], Frame(a));
		Assert.Empty(Frame(a));
		Assert.Equal(["a: out", "a: leave", "b: enter", "b: over"], Frame(b, a));
		_at.X = 3;
		Assert.Equal(["b: move 3"], Frame(b));
		Assert.Equal(["b: out", "b: leave"], Frame());
		_at.X = 4;
		Assert.Empty(Frame());
	}

	[Fact]
	public void TheFirstFrameIsNoMove()
	{
		_at = new(50, 60);
		Assert.Equal(["a: enter", "a: over"], Frame(Spawn("a")));
	}

	[Fact]
	public void PartsOfAModel()
	{
		var model = Spawn("model");
		var (left, right) = (Spawn("left", model), Spawn("right", model));
		List<string> heard = [];
		foreach (var entity in new[] { model, left })
		{
			var name = _names[entity.ID];
			var id = entity.ID;
			_app.AddSystem((Commands commands) =>
			{
				commands.Entity(id).Observe<On<PointerOver>>(trigger => heard.Add($"{name} over {_names[trigger.EntityId]}"));
				commands.Entity(id).Observe<On<PointerEnter>>(trigger => heard.Add($"{name} enter"));
				commands.Entity(id).Observe<On<PointerLeave>>(trigger => heard.Add($"{name} leave"));
			}).InStage(Stage.Startup).Build();
		}
		Assert.Equal(["model: enter", "left: enter", "left: over"], Frame(left));
		Assert.Equal(["model enter", "left enter", "left over left", "model over left"], heard);
		heard.Clear();
		// Within the model it is all the time.
		Assert.Equal(["left: out", "left: leave", "right: enter", "right: over"], Frame(right));
		Assert.Equal(["left leave", "model over right"], heard);
		// The model itself is hit too.
		Assert.Equal(["right: out", "right: leave", "model: over"], Frame(model));
		Assert.Equal(["model: out", "model: leave"], Frame());
	}

	[Fact]
	public void AnObserverKeepsAnEventFromTheParents()
	{
		var model = Spawn("model");
		var part = Spawn("part", model);
		var clicks = 0;
		_app.AddSystem((Commands commands) =>
		{
			commands.Entity(model.ID).Observe<On<PointerPress>>(_ => clicks++);
			commands.Entity(part.ID).Observe<On<PointerPress>>(trigger => trigger.Propagate(false));
		}).InStage(Stage.Startup).Build();
		Frame(part);
		_down = MouseButtons.Left;
		Frame(part);
		Assert.Equal(0, clicks);
	}

	[Fact]
	public void PressesAndClicks()
	{
		var (a, b) = (Spawn("a"), Spawn("b"));
		Frame(a);
		_down = MouseButtons.Left;
		Assert.Equal(["a: press Primary 1"], Frame(a));
		Assert.Empty(Frame(a));
		_down = default;
		Assert.Equal(["a: click Primary 1 200", "a: release Primary"], Frame(a));
		// 100 ms after the click, and once more.
		_down = MouseButtons.Left;
		Assert.Equal(["a: press Primary 2"], Frame(a));
		_down = default;
		Assert.Equal(["a: click Primary 2 100", "a: release Primary"], Frame(a));
		for (var i = 0; i < 5; i++)
			Frame(a);
		_down = MouseButtons.Left;
		Assert.Equal(["a: press Primary 1"], Frame(a));

		// Let go over another one, which was not pressed.
		_down = default;
		Assert.Equal(["a: out", "a: leave", "b: enter", "b: over", "b: release Primary"], Frame(b));
		_down = MouseButtons.Right | MouseButtons.Middle;
		Assert.Equal(["b: press Secondary 1", "b: press Middle 1"], Frame(b));
		_down = MouseButtons.Middle;
		Assert.Equal(["b: click Secondary 1 100", "b: release Secondary"], Frame(b));
		// On nothing, and let go over something.
		Frame();
		_down = MouseButtons.Middle | MouseButtons.Left;
		Assert.Empty(Frame());
		_down = default;
		Assert.Equal(["a: enter", "a: over", "a: release Primary", "a: release Middle"], Frame(a));
	}

	[Fact]
	public void ClicksCountWhileTheGameIsPaused()
	{
		_app.GetResource<Time.Virtual>().Pause();
		var a = Spawn("a");
		Frame(a);
		_down = MouseButtons.Left;
		Frame(a);
		_down = default;
		Assert.Equal(["a: click Primary 1 100", "a: release Primary"], Frame(a));
		for (var i = 0; i < 6; i++)
			Frame(a);
		_down = MouseButtons.Left;
		Assert.Equal(["a: press Primary 1"], Frame(a));
	}

	[Fact]
	public void DragsFromAThresholdOn()
	{
		_app.GetResource<PickingSettings>().DragThreshold = 5;
		var box = Spawn("box");
		Frame(box);
		_down = MouseButtons.Left;
		Frame(box);
		_at = new(4, -4);
		Assert.Equal(["box: move 4"], Frame(box));
		_at = new(5, -4);
		Assert.Equal(["box: dragstart", "box: drag 5 5", "box: move 1"], Frame(box));
		// Back at the press it goes on.
		_at = new(0, 0);
		Assert.Equal(["box: drag -5 0", "box: move -5"], Frame(box));
		_down = 0;
		Assert.Equal(["box: click Primary 1 400 dragged", "box: release Primary", "box: dragend 0"], Frame(box));

		_down = MouseButtons.Left;
		Frame(box);
		_at = new(0, 4);
		Frame(box);
		_down = 0;
		Assert.Equal(["box: click Primary 2 200", "box: release Primary"], Frame(box));
	}

	[Fact]
	public void DragsAndDrops()
	{
		var (box, zone) = (Spawn("box"), Spawn("zone"));
		Frame(box, zone);
		_down = MouseButtons.Left;
		Frame(box);
		Assert.Empty(Frame(box));
		_at.X = 5;
		Assert.Equal(["box: dragstart", "box: drag 5 5", "box: move 5"], Frame(box));
		// Outside of all.
		_at.X = 15;
		Assert.Equal(["box: out", "box: leave", "box: drag 10 15"], Frame());
		_at.X = 20;
		Assert.Equal(["zone: dragenter box", "zone: enter", "zone: over", "box: drag 5 20", "zone: dragover box", "zone: move 5"], Frame(zone));
		Assert.Empty(Frame(zone));
		_down = default;
		Assert.Equal(["zone: release Primary", "zone: drop box", "box: dragend 20", "zone: dragleave box"], Frame(zone));
		_at.X = 21;
		Assert.Equal(["zone: move 1"], Frame(zone));
	}

	[Fact]
	public void LeavesAZoneAndIsLetGoOverItself()
	{
		var (box, zone) = (Spawn("box"), Spawn("zone"));
		box.Set(new Pickable { ShouldBlockLower = false });
		_down = default;
		Frame(box, zone);
		_down = MouseButtons.Left;
		Assert.Equal(["box: press Primary 1", "zone: press Primary 1"], Frame(box, zone));
		_at.X = 1;
		// Both are dragged, each over the other.
		Assert.Equal(["box: dragstart", "zone: dragstart", "box: dragenter zone", "zone: dragenter box", "box: drag 1 1", "zone: dragover box", "zone: drag 1 1", "box: dragover zone", "box: move 1", "zone: move 1"], Frame(box, zone));
		Assert.Equal(["zone: out", "zone: leave", "zone: dragleave box"], Frame(box));
		_down = default;
		Assert.Equal(["box: click Primary 1 300 dragged", "box: release Primary", "box: dragend 1", "box: drop zone", "zone: dragend 1", "box: dragleave zone"], Frame(box));
	}

	[Fact]
	public void WhatIsInFrontAndWhatLetsThrough()
	{
		var (a, b, c) = (Spawn("a"), Spawn("b"), Spawn("c"));
		var map = _app.GetResource<HoverMap>();
		ulong[] Over((EntityView Entity, float Order, float Depth)[] under)
		{
			Frame();
			_under.AddRange(under.Select(entry => (entry.Entity.ID, entry.Order, entry.Depth)));
			_app.Update();
			_under.Clear();
			return [.. map.Hovered.ToArray().Select(entry => entry.Entity)];
		}
		// By order, then by depth, then the first one.
		Assert.Equal([b.ID], Over([(a, 0, 1), (b, 1, 9)]));
		Assert.Equal([b.ID], Over([(a, 0, 5), (b, 0, 3)]));
		Assert.Equal([a.ID], Over([(a, 0, 3), (b, 0, 3)]));

		a.Set(new Pickable { ShouldBlockLower = false });
		Assert.Equal([a.ID, b.ID], Over([(a, 0, 1), (b, 0, 2), (c, 0, 3)]));
		Assert.True(map.TryGet(b.ID, out var hit));
		Assert.Equal((2, 77ul), (hit.Depth, hit.Camera));
		Assert.False(map.TryGet(c.ID, out _));
		a.Set(Pickable.Ignore);
		Assert.Equal([b.ID], Over([(a, 0, 1), (b, 0, 2), (c, 0, 3)]));
		// Deaf, but there.
		a.Set(new Pickable { IsHoverable = false });
		Assert.Empty(Over([(a, 0, 1), (b, 0, 2)]));
		a.Set(new Pickable());
		Assert.Equal([a.ID], Over([(a, 0, 1), (b, 0, 2)]));
		Assert.Equal((true, true, false, false), (default(Pickable).ShouldBlockLower, default(Pickable).IsHoverable, Pickable.Ignore.ShouldBlockLower, Pickable.Ignore.IsHoverable));
		// Something without an entity.
		Assert.Equal([c.ID], Over([(c, 0, 1), (default(EntityView), 0, 2), (b, 0, 3)]));
		c.Set(new Pickable { ShouldBlockLower = false });
		Assert.Equal([c.ID], Over([(c, 0, 1), (default(EntityView), 0, 2), (b, 0, 3)]));
		// Twice, by two cameras.
		a.Set(new Pickable { ShouldBlockLower = false });
		Assert.Equal([a.ID], Over([(a, 1, 4), (a, 0, 1)]));
	}

	[Fact]
	public void WhatIsGoneHearsNothing()
	{
		var model = Spawn("model");
		var (part, zone) = (Spawn("part", model), Spawn("zone"));
		Frame(part);
		_down = MouseButtons.Left;
		Frame(part);
		_at.X = 1;
		Frame(zone);
		_at.X = 2;
		World.Delete(part);
		// Its drag is over, and the zone hears it.
		Assert.Equal(["zone: dragleave part", "zone: move 1"], Frame(zone));
		_down = default;
		Assert.Equal(["zone: release Primary"], Frame(zone));

		// The parent hears that the pointer left it, though the part that was hit is gone, or still given by a backend.
		part = Spawn("part", model);
		Frame(part);
		World.Delete(part);
		Assert.Equal(["model: leave"], Frame(part));
		// And one that is gone hides nothing.
		Assert.Equal(["zone: enter", "zone: over"], Frame(part, zone));
	}

	[Fact]
	public void AnObserverMayDespawnWhatIsPressed()
	{
		var a = Spawn("a");
		_app.AddObserver<On<PointerPress>, Commands>((trigger, commands) => commands.Entity(trigger.EntityId).Despawn());
		Frame(a);
		_at.X = 1;
		_down = MouseButtons.Left | MouseButtons.Right;
		// The commands of an observer are applied after all events of the frame.
		Assert.Equal(["a: move 1", "a: press Primary 1", "a: press Secondary 1"], Frame(a));
		Assert.False(World.Exists(a));
		_down = default;
		Assert.Empty(Frame(a));
	}

	[Fact]
	public void AButtonThatIsLost()
	{
		var (box, zone) = (Spawn("box"), Spawn("zone"));
		void Drag()
		{
			_isActive = true;
			_down = default;
			Frame(box);
			_down = MouseButtons.Left;
			Frame(box);
			_at.X++;
			Frame(zone);
		}

		Drag();
		_isActive = false;
		string[] lost = ["box: cancel Primary", "box: dragend 1", "zone: dragleave box"];
		Assert.Equal(lost, Frame(zone));
		_isActive = true;
		_down = default;
		Assert.Empty(Frame(zone));

		// Something else took the release.
		Drag();
		_app.AddSystem((ResMut<MouseInput> mouse) =>
		{
			if (_down == default)
				mouse.Value.Consume(MouseButton.Left);
		}).InStage(Stage.Update).Build();
		_down = default;
		Assert.Equal(lost, Frame(zone));

		Drag();
		_app.GetResource<PickingSettings>().IsEnabled = false;
		Assert.Equal(["zone: out", "zone: leave", "zone: dragleave box", "box: cancel Primary", "box: dragend 1"], Frame(zone));
		Assert.Equal(0, _app.GetResource<HoverMap>().Hovered.Length);
		_app.GetResource<PickingSettings>().IsEnabled = true;
		// It is still down, but that is no press.
		Assert.Equal(["zone: enter", "zone: over"], Frame(zone));
		_down = default;
		Assert.Empty(Frame(zone));
	}

	[Fact]
	public void APressThatIsConsumedIsNone()
	{
		_app.AddSystem((ResMut<MouseInput> mouse) => mouse.Value.Consume(MouseButton.Right)).InStage(Stage.Update).Build();
		var a = Spawn("a");
		Frame(a);
		_down = MouseButtons.Right;
		Assert.Empty(Frame(a));
		_down = default;
		Assert.Empty(Frame(a));
	}

	[Fact]
	public void ARestingPointerAllocatesNothing()
	{
		EntityView[] under = [Spawn("a", Spawn("model")).Set(new Pickable { ShouldBlockLower = false }), Spawn("b")];
		Frame(under);
		_down = MouseButtons.Left;
		_at.X = 1;
		Frame(under);
		// The button is held, not pressed anew.
		Frame(under);
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_app));
	}

	/// <summary>Recorded before there was more than one pointer: 3000 frames of a mouse that does all it can.</summary>
	[Fact]
	public void AMouseAloneHearsWhatItAlwaysDid()
	{
		var random = new Random(20261225);
		var model = Spawn("model");
		EntityView[] all = [model, Spawn("left", model), Spawn("right", model), Spawn("box"), Spawn("zone")];
		all[1].Set(new Pickable { ShouldBlockLower = false });
		all[3].Set(new Pickable { ShouldBlockLower = false });
		var heard = new StringBuilder();
		var (events, wasLost) = (0, false);
		for (var frame = 0; frame < 3000; frame++)
		{
			if (random.Next(3) == 0)
				_at += new Vector2(random.Next(-3, 4), random.Next(-3, 4));
			if (random.Next(4) == 0)
				_down ^= (MouseButtons)(1 << random.Next(3));
			_isActive = random.Next(40) != 0;
			_app.GetResource<PickingSettings>().IsEnabled = random.Next(50) != 0;
			random.Shuffle(all);
			var log = Frame(all[..random.Next(4)]);
			events += log.Length;
			wasLost |= log.Any(line => line.Contains("cancel"));
			heard.Append(frame).Append('|').AppendJoin(',', log).Append('\n');
		}
		Assert.True(wasLost);
		// Clicks tell only since then whether they were dragged.
		Assert.Equal((16942, "5839DEDE7CBA701D"), (events, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(heard.ToString().Replace(" dragged", ""))))[..16]));
	}
}
