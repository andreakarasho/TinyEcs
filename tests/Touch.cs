using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Tests;

// Fed by hand, as a backend does it.
public class TouchTest
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<TouchInput> _events = [];

	public TouchTest()
	{
		_app.AddPlugin(new InputPlugin());
		_app.AddSystem((EventReader<TouchInput> events) => { foreach (var e in events) _events.Add(e); }).InStage(Stage.First).Build();
	}

	private Touches Touches => _app.GetResource<Touches>();

	private static TouchInput Of(TouchPhase phase, ulong id, float x, float? force = null, ulong window = 0)
		=> new() { Phase = phase, Id = id, Position = new(x, 0), Force = force, Window = window };

	private void Frame(params TouchInput[] fed)
	{
		_events.Clear();
		foreach (var input in fed)
			Touches.Feed(input);
		_app.Update();
	}

	private static ulong[] Ids(ReadOnlySpan<Touch> touches) => [.. touches.ToArray().Select(touch => touch.Id)];

	private (ulong[] Down, ulong[] Pressed, ulong[] Released, ulong[] Canceled) State
		=> (Ids(Touches.Iter()), Ids(Touches.IterJustPressed()), Ids(Touches.IterJustReleased()), Ids(Touches.IterJustCanceled()));

	private void Is(ulong[] down, ulong[] pressed, ulong[] released, ulong[] canceled)
	{
		var state = State;
		Assert.Equal(down, state.Down);
		Assert.Equal(pressed, state.Pressed);
		Assert.Equal(released, state.Released);
		Assert.Equal(canceled, state.Canceled);
	}

	[Fact]
	public void AFingerFromDownToUp()
	{
		Frame(Of(TouchPhase.Started, 7, 10, 0.5f, 99));
		Is([7], [7], [], []);
		Assert.True(Touches.AnyJustPressed() && Touches.JustPressed(7) && !Touches.JustPressed(8) && !Touches.AnyJustReleased() && !Touches.AnyJustCanceled());
		Assert.Equal(new Vector2(10, 0), Touches.FirstPressedPosition());
		Assert.Equal(Of(TouchPhase.Started, 7, 10, 0.5f, 99), Assert.Single(_events));

		Frame(Of(TouchPhase.Moved, 7, 12, 0.6f, 99), Of(TouchPhase.Moved, 7, 15, 0.7f, 99));
		Is([7], [], [], []);
		var touch = Touches.GetPressed(7)!.Value;
		Assert.Equal((10, 10, 15, 5, 5), (touch.StartPosition.X, touch.PreviousPosition.X, touch.Position.X, touch.Delta.X, touch.Distance.X));
		Assert.Equal((0.5f, 0.5f, 0.7f, 99ul), (touch.StartForce, touch.PreviousForce, touch.Force, touch.Window));
		Assert.Equal(2, _events.Count);

		// It rests: it did not move since the last frame.
		Frame();
		touch = Touches.GetPressed(7)!.Value;
		Assert.Equal((0, 5, 15), (touch.Delta.X, touch.Distance.X, touch.PreviousPosition.X));

		Frame(Of(TouchPhase.Ended, 7, 16));
		Is([], [], [7], []);
		Assert.True(Touches.JustReleased(7) && Touches.AnyJustReleased());
		Assert.Equal((1, 6), (Touches.GetReleased(7)!.Value.Delta.X, Touches.GetReleased(7)!.Value.Distance.X));
		Assert.Null(Touches.GetPressed(7));
		Assert.Null(Touches.FirstPressedPosition());
		Frame();
		Is([], [], [], []);
	}

	[Fact]
	public void SeveralFingersInTheOrderTheyCame()
	{
		Frame(Of(TouchPhase.Started, 9, 0), Of(TouchPhase.Started, 3, 1));
		Frame(Of(TouchPhase.Started, 5, 2));
		Is([9, 3, 5], [5], [], []);
		Frame(Of(TouchPhase.Canceled, 3, 1), Of(TouchPhase.Ended, 9, 0));
		Is([5], [], [9], [3]);
		Assert.True(Touches.JustCanceled(3) && Touches.AnyJustCanceled() && !Touches.JustReleased(3));
	}

	[Fact]
	public void ATapBetweenTwoFrames()
	{
		Frame(Of(TouchPhase.Started, 1, 4), Of(TouchPhase.Ended, 1, 5));
		Is([], [1], [1], []);
		Assert.Equal(new Vector2(4, 0), Touches.FirstPressedPosition());
		// And one that comes back in the frame in which it was lifted.
		Frame(Of(TouchPhase.Started, 1, 4));
		Frame(Of(TouchPhase.Ended, 1, 5), Of(TouchPhase.Started, 1, 50));
		Is([1], [1], [1], []);
		Assert.Equal((50, 50), (Touches.GetPressed(1)!.Value.Position.X, Touches.GetPressed(1)!.Value.StartPosition.X));
	}

	[Fact]
	public void WhatNobodyPutDown()
	{
		Frame(Of(TouchPhase.Moved, 1, 4));
		Is([], [], [], []);
		Frame(Of(TouchPhase.Ended, 1, 4), Of(TouchPhase.Canceled, 2, 4));
		Is([], [], [1], [2]);
		// Put down twice: it is one finger.
		Frame(Of(TouchPhase.Started, 1, 4), Of(TouchPhase.Started, 1, 6));
		Is([1], [1], [], []);
		Assert.Equal(6, Touches.GetPressed(1)!.Value.StartPosition.X);
	}

	[Fact]
	public void TakenByTheGame()
	{
		Frame(Of(TouchPhase.Started, 1, 4), Of(TouchPhase.Started, 2, 4), Of(TouchPhase.Started, 3, 4));
		Touches.Release(2);
		Touches.Release(8);
		Is([1, 3], [1, 2, 3], [2], []);
		Touches.Clear();
		Is([1, 3], [], [], []);
		// It goes on without the one that was released.
		Frame(Of(TouchPhase.Moved, 2, 9));
		Is([1, 3], [], [], []);
		Touches.ReleaseAll();
		Is([], [], [1, 3], []);
		Frame(Of(TouchPhase.Started, 1, 4));
		Touches.ResetAll();
		Is([], [], [], []);
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		_app.AddSystem((EventReader<TouchInput> events) => { foreach (var _ in events) { } }).InStage(Stage.Update).Build();
		void Step(int i)
		{
			Touches.Feed(Of(TouchPhase.Started, 1, i));
			Touches.Feed(Of(TouchPhase.Moved, 2, i));
			Touches.Feed(Of(i % 2 == 0 ? TouchPhase.Ended : TouchPhase.Started, 2, i));
			_app.Update();
			_events.Clear();
		}
		for (var i = 0; i < 50; i++)
			Step(i);
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 50; i++)
			Step(i);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
