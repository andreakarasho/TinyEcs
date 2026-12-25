using System.Numerics;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Fingers as pointers. Each entity is a stripe of 10 units, from its place in <see cref="_stripes"/> on.</summary>
public class PickingTouchTests
{
	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new PickingPlugin());
	private readonly Dictionary<ulong, string> _names = [];
	private readonly List<ulong> _stripes = [];
	private readonly List<string> _log = [];
	private (Vector2 At, MouseButtons Down, bool IsInside) _mouse;
	private float _now;

	public PickingTouchTests()
	{
		_app.AddSystem((ResMut<PointerHits> hits, Res<PointerLocations> pointers) =>
		{
			foreach (ref readonly var pointer in pointers.Value.Iter())
			{
				if (pointer.Position.X >= 0 && pointer.Position.X < _stripes.Count * 10)
					hits.Value.Add(pointer.Pointer, _stripes[(int)pointer.Position.X / 10], default, 0);
			}
		}).InStage(PickingPlugin.PickingStage).InSet(PickingSystems.Backend).Build();
		Log<PointerOver>(e => (e.Pointer, "over"));
		Log<PointerOut>(e => (e.Pointer, "out"));
		Log<PointerEnter>(e => (e.Pointer, "enter"));
		Log<PointerLeave>(e => (e.Pointer, "leave"));
		Log<PointerMove>(e => (e.Pointer, $"move {e.Delta.X}"));
		Log<PointerPress>(e => (e.Pointer, $"press {e.Button} {e.Count}"));
		Log<PointerRelease>(e => (e.Pointer, "release"));
		Log<PointerClick>(e => (e.Pointer, $"click {e.Count}"));
		Log<PointerCancel>(e => (e.Pointer, "cancel"));
		Log<PointerDragStart>(e => (e.Pointer, "dragstart"));
		Log<PointerDrag>(e => (e.Pointer, $"drag {e.Delta.X} {e.Distance.X}"));
		Log<PointerDragEnd>(e => (e.Pointer, "dragend"));
		Log<PointerDragEnter>(e => (e.Pointer, $"dragenter {_names[e.Dragged]}"));
		Log<PointerDragOver>(e => (e.Pointer, $"dragover {_names[e.Dragged]}"));
		Log<PointerDragLeave>(e => (e.Pointer, $"dragleave {_names[e.Dragged]}"));
		Log<PointerDragDrop>(e => (e.Pointer, $"drop {_names[e.Dropped]}"));
	}

	private void Log<T>(Func<T, (PointerId, string)> what) where T : struct => _app.AddObserver<On<T>>(trigger =>
	{
		var (pointer, text) = what(trigger.Event);
		_log.Add($"{(pointer.IsMouse ? "mouse" : pointer.TouchId)} {_names[trigger.EntityId]}: {text}");
	});

	private ulong Stripe(string name)
	{
		var entity = _app.GetWorld().Entity().ID;
		_names[entity] = name;
		_stripes.Add(entity);
		return entity;
	}

	private static TouchInput Down(ulong id, float x) => new() { Phase = TouchPhase.Started, Id = id, Position = new(x, 0) };
	private static TouchInput Move(ulong id, float x) => new() { Phase = TouchPhase.Moved, Id = id, Position = new(x, 0) };
	private static TouchInput Up(ulong id, float x) => new() { Phase = TouchPhase.Ended, Id = id, Position = new(x, 0) };
	private static TouchInput Lost(ulong id, float x) => new() { Phase = TouchPhase.Canceled, Id = id, Position = new(x, 0) };

	private string[] Frame(params TouchInput[] fed)
	{
		_app.GetResource<Time>().Total = _now += 100;
		var mouse = _app.GetResource<MouseInput>();
		mouse.SetSnapshot(_mouse.At, _mouse.Down, inside: _mouse.IsInside);
		mouse.Update(_now);
		foreach (var input in fed)
			_app.GetResource<Touches>().Feed(input);
		_log.Clear();
		_app.Update();
		return [.. _log];
	}

	private ulong[] Under(PointerId pointer) => [.. _app.GetResource<HoverMap>().Of(pointer).ToArray().Select(hit => hit.Entity)];

	[Fact]
	public void AFingerPressesClicksAndLeaves()
	{
		var a = Stripe("a");
		Assert.Equal(["5 a: enter", "5 a: over", "5 a: press Primary 1"], Frame(Down(5, 1)));
		Assert.Equal([a], Under(PointerId.Touch(5)));
		Assert.True(_app.GetResource<HoverMap>().TryGet(PointerId.Touch(5), a, out _));
		// The map of the mouse has none of it.
		Assert.True(_app.GetResource<HoverMap>().Hovered.IsEmpty && !_app.GetResource<HoverMap>().TryGet(a, out _));
		Assert.Empty(Frame());
		Assert.Equal(["5 a: click 1", "5 a: release"], Frame(Up(5, 1)));
		Assert.Equal(["5 a: out", "5 a: leave"], Frame());
		Assert.Empty(Under(PointerId.Touch(5)));
		Assert.Empty(Frame());
		// A second tap soon after, whatever its id.
		Assert.Contains("6 a: press Primary 2", Frame(Down(6, 1)));
		Assert.Contains("6 a: click 2", Frame(Up(6, 1)));
	}

	[Fact]
	public void AFingerDragsAndDrops()
	{
		Stripe("a");
		Stripe("b");
		Frame(Down(5, 5));
		Assert.Equal(["5 a: out", "5 a: leave", "5 b: enter", "5 b: over", "5 a: dragstart", "5 b: dragenter a", "5 a: drag 10 10", "5 b: dragover a", "5 b: move 10"], Frame(Move(5, 15)));
		Assert.Equal(["5 b: release", "5 b: drop a", "5 a: dragend", "5 b: dragleave a"], Frame(Up(5, 15)));
		Assert.Equal(["5 b: out", "5 b: leave"], Frame());
	}

	[Fact]
	public void TwoFingersAndTheMouseAtOnce()
	{
		var (a, b, c) = (Stripe("a"), Stripe("b"), Stripe("c"));
		_mouse = (new(25, 0), MouseButtons.None, true);
		Assert.Equal(["mouse c: enter", "mouse c: over", "8 a: enter", "8 a: over", "8 a: press Primary 1", "3 b: enter", "3 b: over", "3 b: press Primary 1"], Frame(Down(8, 1), Down(3, 11)));
		Assert.Equal((c, a, b), (Assert.Single(Under(PointerId.Mouse)), Assert.Single(Under(PointerId.Touch(8))), Assert.Single(Under(PointerId.Touch(3)))));
		_mouse.Down = MouseButtons.Left;
		Assert.Equal(["mouse c: press Primary 1", "8 a: dragstart", "8 a: drag 1 1", "8 a: move 1"], Frame(Move(8, 2)));
		Assert.Equal(["3 b: click 1", "3 b: release"], Frame(Up(3, 11)));
		Assert.Equal(["3 b: out", "3 b: leave", "8 a: drag 1 2", "8 a: move 1"], Frame(Move(8, 3)));
	}

	[Fact]
	public void ATapBetweenTwoFrames()
	{
		Stripe("a");
		Assert.Equal(["5 a: enter", "5 a: over", "5 a: press Primary 1", "5 a: click 1", "5 a: release"], Frame(Down(5, 1), Up(5, 1)));
		Assert.Equal(["5 a: out", "5 a: leave"], Frame());
		Assert.Empty(Frame());
	}

	[Fact]
	public void ALostFingerClicksNothing()
	{
		Stripe("a");
		Frame(Down(5, 1));
		Assert.Equal(["5 a: cancel"], Frame(Lost(5, 1)));
		Assert.Equal(["5 a: out", "5 a: leave"], Frame());
		// One that the game takes for itself is lost to picking too.
		Frame(Down(5, 1));
		_app.GetResource<Touches>().Release(5);
		Assert.Equal(["5 a: out", "5 a: leave", "5 a: cancel"], Frame());
		Assert.Empty(Frame(Up(5, 1)));
	}

	[Fact]
	public void AnIdThatComesBackInTheSameFrameIsAnotherFinger()
	{
		Stripe("a");
		Stripe("b");
		Frame(Down(5, 1));
		Assert.Equal(["5 a: click 1", "5 a: release", "5 a: out", "5 a: leave", "5 b: enter", "5 b: over", "5 b: press Primary 1"], Frame(Up(5, 1), Down(5, 11)));
		Assert.Equal(["5 b: click 1", "5 b: release"], Frame(Up(5, 11)));
		// And in the frame in which it would leave.
		Assert.Equal(["5 b: out", "5 b: leave", "5 a: enter", "5 a: over", "5 a: press Primary 2"], Frame(Down(5, 1)));
		Assert.Equal(["5 a: cancel", "5 a: out", "5 a: leave", "5 b: enter", "5 b: over", "5 b: press Primary 2", "5 b: click 2", "5 b: release"], Frame(Lost(5, 1), Down(5, 11), Up(5, 11)));
	}

	[Fact]
	public void AnIdThatComesBackAndIsLostClicksOnlyOnce()
	{
		Stripe("a");
		Frame(Down(5, 1));
		Assert.Equal(["5 a: click 1", "5 a: release", "5 a: out", "5 a: leave"], Frame(Up(5, 1), Down(5, 1), Lost(5, 1)));
		Assert.Empty(Frame());
		// The other way round it is the second one that clicks.
		Frame(Down(5, 1));
		Assert.Equal(["5 a: cancel", "5 a: out", "5 a: leave", "5 a: enter", "5 a: over", "5 a: press Primary 3", "5 a: click 3", "5 a: release"], Frame(Lost(5, 1), Down(5, 1), Up(5, 1)));
	}

	[Fact]
	public void ASecondLiftOfAFingerSwallowsNoClick()
	{
		Stripe("a");
		Frame(Down(5, 1));
		Assert.Equal(["5 a: click 1", "5 a: release"], Frame(Up(5, 1), Up(5, 1)));
	}

	[Fact]
	public void TurnedOffWhileAFingerIsDown()
	{
		Stripe("a");
		var settings = _app.GetResource<PickingSettings>();
		Frame(Down(5, 1));
		settings.IsEnabled = false;
		Assert.Equal(["5 a: out", "5 a: leave", "5 a: cancel"], Frame());
		Assert.True(_app.GetResource<PointerLocations>().Iter().IsEmpty);
		settings.IsEnabled = true;
		Assert.Equal(["5 a: enter", "5 a: over"], Frame());
		// Its press was given up, as that of a mouse button.
		Assert.Empty(Frame(Up(5, 1)));
		Assert.Equal(["5 a: out", "5 a: leave"], Frame());
	}

	[Fact]
	public void OfPointers()
	{
		Assert.Equal(PointerId.Mouse, default);
		Assert.True(PointerId.Mouse.IsMouse && PointerId.Mouse.TouchId is null);
		Assert.Equal((0ul, false), (PointerId.Touch(0).TouchId, PointerId.Touch(0).IsMouse));
		Assert.Equal(("Mouse", "Touch(7)"), (PointerId.Mouse.ToString(), PointerId.Touch(7).ToString()));
	}

	[Fact]
	public void AWarmFrameWithFingersAllocatesNothing()
	{
		Stripe("a");
		void Step(int i)
		{
			// One rests, one comes and goes.
			_app.GetResource<Time>().Total = _now += 1000;
			_app.GetResource<Touches>().Feed(i % 2 == 0 ? Down((ulong)i + 10, 100) : Up((ulong)i + 9, 100));
			_app.Update();
		}
		Frame(Down(1, 1));
		for (var i = 0; i < 40; i++)
			Step(i);
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 40; i++)
			Step(i);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
