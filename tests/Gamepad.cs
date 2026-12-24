using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Tests;

// Fed by hand, as a backend does it: GamepadInput, then App.Update.
public class GamepadTest
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<GamepadConnectionEvent> _events = [];
	private float _ms;

	private GamepadInput Input => _app.GetResource<GamepadInput>();

	public GamepadTest()
	{
		_app.AddPlugin(new InputPlugin());
		_app.AddSystem((EventReader<GamepadConnectionEvent> events) => { foreach (var e in events) _events.Add(e); })
			.InStage(Stage.First).Build();
	}

	private void Frame(bool active = true, float ms = 16)
	{
		Input.Update(_ms += ms, active);
		_app.Update();
	}

	private int Connected(string name = "Pad")
	{
		var pad = Input.Connect(name);
		Frame();
		return pad;
	}

	private List<(ulong Entity, Gamepad Pad)> Pads()
	{
		var pads = new List<(ulong, Gamepad)>();
		foreach (var (entity, pad) in _app.GetWorld().Query<Data<Gamepad>>())
			pads.Add((entity.Ref, pad.Ref));
		return pads;
	}

	private Gamepad Pad => Assert.Single(Pads()).Pad;
	private ref GamepadSettings Settings => ref _app.GetWorld().Get<GamepadSettings>(Assert.Single(Pads()).Entity);

	private static (bool Pressed, bool Just, bool Released) Of(Gamepad pad, GamepadButton button)
		=> (pad.Pressed(button), pad.JustPressed(button), pad.JustReleased(button));

	private void Send(params GamepadRumbleRequest[] requests)
	{
		foreach (var request in requests)
			_app.SendEvent(request);
	}

	[Fact]
	public void APadIsAnEntityWithSettingsAndAnEvent()
	{
		Input.Connect("Pro", GamepadKind.Nintendo, 0x057e, 0x2009);
		Frame();
		var (entity, pad) = Assert.Single(Pads());
		Assert.Equal(("Pro", GamepadKind.Nintendo, 0x057e, 0x2009), (pad.Name, pad.Kind, pad.VendorId, pad.ProductId));
		Assert.Equal((entity, true), (Assert.Single(_events).Gamepad, _events[0].Connected));
		Assert.Equal(0.75f, Settings.DefaultButtonSettings.PressThreshold);
	}

	[Fact]
	public void DefaultsAreThoseOfBevy()
	{
		var settings = new GamepadSettings();
		var (button, axis, value) = (settings.DefaultButtonSettings, settings.DefaultAxisSettings, settings.DefaultButtonAxisSettings);
		Assert.Equal((0.75f, 0.65f), (button.PressThreshold, button.ReleaseThreshold));
		Assert.Equal((-1f, -0.05f, 0.05f, 1f, 0.01f),
			(axis.LivezoneLowerbound, axis.DeadzoneLowerbound, axis.DeadzoneUpperbound, axis.LivezoneUpperbound, axis.Threshold));
		Assert.Equal((0.95f, 0.05f, 0.01f), (value.High, value.Low, value.Threshold));
	}

	[Fact]
	public void EdgesOfAButton()
	{
		var pad = Connected();
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		Assert.Equal((true, true, false), Of(Pad, GamepadButton.South));
		Assert.Equal(1, Pad.Get(GamepadButton.South));
		Assert.Equal(default, Of(Pad, GamepadButton.East));
		Frame();
		Assert.Equal((true, false, false), Of(Pad, GamepadButton.South));
		Input.Set(pad, GamepadButton.South, 0);
		Frame();
		Assert.Equal((false, false, true), Of(Pad, GamepadButton.South));
		Frame();
		Assert.Equal(default, Of(Pad, GamepadButton.South));
	}

	[Fact]
	public void ATapAndALetGoBetweenTwoFramesAreSeen()
	{
		var pad = Connected();
		Input.Set(pad, GamepadButton.South, 1);
		Input.Set(pad, GamepadButton.South, 0);
		Input.Set(pad, GamepadButton.East, 1);
		Frame();
		Assert.Equal((false, true, true), Of(Pad, GamepadButton.South));
		Input.Set(pad, GamepadButton.East, 0);
		Input.Set(pad, GamepadButton.East, 1);
		Frame();
		Assert.Equal((true, true, true), Of(Pad, GamepadButton.East));
		Assert.Equal(default, Of(Pad, GamepadButton.South));
	}

	[Fact]
	public void PressInTheFrameItConnects()
	{
		var pad = Input.Connect("Pad");
		Input.Set(pad, GamepadButton.Start, 1);
		Frame();
		Assert.Equal((true, true, false), Of(Pad, GamepadButton.Start));
	}

	[Fact]
	public void ATriggerIsPressedAndLetGoAtItsThresholds()
	{
		var pad = Connected();
		var expected = new[] { (0.7f, false), (0.76f, true), (0.7f, true), (0.66f, true), (0.64f, false), (0.7f, false) };
		foreach (var (value, pressed) in expected)
		{
			Input.Set(pad, GamepadButton.LeftTrigger2, value);
			Frame();
			Assert.Equal(pressed, Pad.Pressed(GamepadButton.LeftTrigger2));
		}
		Assert.Equal((0.7f - 0.05f) / 0.9f, Pad.Get(GamepadButton.LeftTrigger2), 1e-5f);
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(0.05f, 0)]
	[InlineData(-0.05f, 0)]
	[InlineData(0.0501f, 0.0001f / 0.95f)] // no jump at the edge
	[InlineData(0.525f, 0.5f)]
	[InlineData(-0.525f, -0.5f)]
	[InlineData(1, 1)]
	[InlineData(-1.00003f, -1)] // SDL's -32768 / 32767
	[InlineData(7, 1)]
	[InlineData(float.PositiveInfinity, 1)]
	[InlineData(float.NegativeInfinity, -1)]
	public void AStickIsRescaledBetweenDeadAndLiveZone(float raw, float expected)
	{
		var pad = Connected();
		Input.Set(pad, GamepadAxis.LeftStickX, raw);
		Frame();
		Assert.Equal(expected, Pad.Get(GamepadAxis.LeftStickX), 1e-5f);
		Frame();
		Assert.Equal(expected, Pad.LeftStick.X, 1e-5f);
	}

	[Fact]
	public void SticksAndDPadAreVectors()
	{
		var pad = Connected();
		Input.Set(pad, GamepadAxis.LeftStickX, 1);
		Input.Set(pad, GamepadAxis.LeftStickY, -1);
		Input.Set(pad, GamepadAxis.RightStickX, -1);
		Input.Set(pad, GamepadAxis.RightStickY, 1);
		Input.Set(pad, GamepadButton.DPadUp, 1);
		Input.Set(pad, GamepadButton.DPadLeft, 1);
		Frame();
		Assert.Equal((new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, 1)), (Pad.LeftStick, Pad.RightStick, Pad.DPad));
	}

	[Fact]
	public void SmallChangesAreIgnoredButRestAndFullAreNot()
	{
		var pad = Connected();
		float At(float raw)
		{
			Input.Set(pad, GamepadAxis.LeftStickX, raw);
			Frame();
			return Pad.LeftStick.X;
		}

		var held = At(0.5f);
		Assert.Equal(held, At(0.505f));
		Assert.Equal(held, At(0.495f));
		Assert.NotEqual(held, At(0.52f));
		Assert.NotEqual(0, At(0.055f));
		Assert.Equal(0, At(0.049f));
		Assert.NotEqual(1, At(0.995f));
		Assert.Equal(1, At(1f));
	}

	[Fact]
	public void NoNumberLeavesTheLastValue()
	{
		var pad = Connected();
		Input.Set(pad, GamepadAxis.LeftStickX, 1);
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		Input.Set(pad, GamepadAxis.LeftStickX, float.NaN);
		Input.Set(pad, GamepadButton.South, float.NaN);
		Frame();
		Assert.Equal((1f, true), (Pad.LeftStick.X, Pad.Pressed(GamepadButton.South)));
	}

	[Fact]
	public void ANewDeadZoneWorksOnAStickThatRests()
	{
		var pad = Connected();
		Input.Set(pad, GamepadAxis.LeftStickX, 0.15f);
		Input.Set(pad, GamepadAxis.RightStickX, 0.15f);
		Frame();
		Assert.NotEqual(0, Pad.LeftStick.X);
		Settings.AxisSettings = new() { [GamepadAxis.LeftStickX] = new() { DeadzoneUpperbound = 0.2f, LivezoneUpperbound = 0.8f } };
		Frame();
		Assert.Equal(0, Pad.LeftStick.X);
		Assert.NotEqual(0, Pad.RightStick.X);
		Input.Set(pad, GamepadAxis.LeftStickX, 0.5f);
		Frame();
		Assert.Equal(0.5f, Pad.LeftStick.X, 1e-5f);
	}

	[Fact]
	public void SettingsOfOneButton()
	{
		var pad = Connected();
		Settings.ButtonSettings = new() { [GamepadButton.RightTrigger2] = new() { PressThreshold = 0.2f, ReleaseThreshold = 0.1f } };
		Settings.ButtonAxisSettings = new() { [GamepadButton.RightTrigger2] = new() { Low = 0, High = 0.5f } };
		Input.Set(pad, GamepadButton.RightTrigger2, 0.25f);
		Input.Set(pad, GamepadButton.LeftTrigger2, 0.25f);
		Frame();
		Assert.Equal((true, 0.5f), (Pad.Pressed(GamepadButton.RightTrigger2), Pad.Get(GamepadButton.RightTrigger2)));
		Assert.False(Pad.Pressed(GamepadButton.LeftTrigger2));
	}

	[Theory]
	[InlineData(0.5f, 0.5f)]
	[InlineData(0.9f, 0.1f)]
	[InlineData(float.NaN, float.NaN)]
	public void SenselessZonesStillGiveNumbers(float dead, float live)
	{
		var pad = Connected();
		Settings.DefaultAxisSettings = new() { DeadzoneUpperbound = dead, LivezoneUpperbound = live, DeadzoneLowerbound = -dead, LivezoneLowerbound = -live };
		for (var raw = -1f; raw <= 1; raw += 0.125f)
		{
			Input.Set(pad, GamepadAxis.LeftStickX, raw);
			Frame();
			Assert.InRange(Pad.LeftStick.X, -1, 1);
		}
	}

	[Fact]
	public void APadThatGoesReleasesItsButtonsForOneFrame()
	{
		var pad = Connected();
		var entity = Pads()[0].Entity;
		Input.Set(pad, GamepadButton.South, 1);
		Input.Set(pad, GamepadAxis.LeftStickX, 1);
		Frame();
		_events.Clear();

		Input.Disconnect(pad);
		Input.Set(pad, GamepadButton.East, 1); // too late
		Frame();
		Assert.Equal((entity, false), (Assert.Single(_events).Gamepad, _events[0].Connected));
		Assert.Equal((false, false, true), Of(Pad, GamepadButton.South));
		Assert.Equal((Vector2.Zero, false), (Pad.LeftStick, Pad.Pressed(GamepadButton.East)));

		Frame();
		Assert.Empty(Pads());
		Assert.True(_app.GetWorld().Has<GamepadSettings>(entity));
		Frame();
		Assert.Single(_events);
	}

	[Fact]
	public void ThePadThatComesBackHasItsEntityAndSettings()
	{
		var first = Connected("Pad");
		var entity = Pads()[0].Entity;
		Settings.DefaultAxisSettings.DeadzoneUpperbound = 0.4f;
		Input.Disconnect(first);
		Frame();
		Frame();

		var other = Connected("Other");
		Assert.NotEqual(first, other);
		Assert.NotEqual(entity, Pads()[0].Entity);
		Input.Disconnect(other);
		Frame();
		Frame();

		Assert.Equal(first, Input.Connect("Pad"));
		Input.Set(first, GamepadAxis.LeftStickX, 0.3f);
		Frame();
		Assert.Equal((entity, 0f), (Pads()[0].Entity, Pad.LeftStick.X));
	}

	[Fact]
	public void SerialNumbersTellEqualPadsApart()
	{
		var a = Input.Connect("Pad", serial: "a");
		var b = Input.Connect("Pad", serial: "b");
		Frame();
		Input.Disconnect(a);
		Input.Disconnect(b);
		Frame();
		Assert.Equal((b, a), (Input.Connect("Pad", serial: "b"), Input.Connect("Pad", serial: "a")));
	}

	[Fact]
	public void GoneAndBackBetweenTwoFrames()
	{
		var pad = Connected();
		var entity = Pads()[0].Entity;
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		_events.Clear();
		Input.Disconnect(pad);
		Assert.Equal(pad, Input.Connect("Pad"));
		Input.Set(pad, GamepadButton.East, 1);
		Frame();
		Assert.Equal([false, true], _events.Select(e => e.Connected));
		Assert.Equal((false, true), (Pad.Pressed(GamepadButton.South), Pad.Pressed(GamepadButton.East)));
		Frame();
		Assert.Equal((entity, true), (Pads()[0].Entity, Pad.Pressed(GamepadButton.East)));
	}

	[Fact]
	public void ConnectedAndGoneBetweenTwoFrames()
	{
		Input.Disconnect(Input.Connect("Pad"));
		Frame();
		Frame();
		Assert.Empty(Pads());
		Assert.Equal([true, false], _events.Select(e => e.Connected));
	}

	[Fact]
	public void ADespawnedPadStaysAwayUntilItIsPluggedInAgain()
	{
		var pad = Connected();
		var entity = Pads()[0].Entity;
		_app.GetWorld().Delete(entity);
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		Assert.Empty(Pads());
		Input.Disconnect(pad);
		Frame();
		Frame();
		Assert.Equal(pad, Connected());
		Assert.NotEqual(entity, Assert.Single(Pads()).Entity);
	}

	[Fact]
	public void TwoPlayers()
	{
		var (a, b) = (Input.Connect("Pad"), Input.Connect("Pad"));
		Input.Set(b, GamepadButton.South, 1);
		Frame();
		Assert.NotEqual(a, b);
		Assert.Equal([false, true], Pads().OrderBy(p => p.Entity).Select(p => p.Pad.Pressed(GamepadButton.South)));
	}

	[Fact]
	public void WithoutFocusNothingIsHeld()
	{
		var pad = Connected();
		Input.Set(pad, GamepadButton.South, 1);
		Input.Set(pad, GamepadAxis.LeftStickX, 1);
		Input.Set(pad, GamepadButton.LeftTrigger2, 1);
		Frame();

		Frame(active: false);
		Assert.Equal(default, Of(Pad, GamepadButton.South)); // no edge, as with a key
		Assert.Equal((Vector2.Zero, 0f), (Pad.LeftStick, Pad.Get(GamepadButton.LeftTrigger2)));
		Input.Set(pad, GamepadButton.East, 1);
		Frame(active: false);
		Assert.Equal(default, Of(Pad, GamepadButton.East));

		// What is held as the focus comes back is no press, but a stick and a trigger are where they are.
		Input.Set(pad, GamepadButton.North, 1);
		Frame();
		Assert.Equal((default, default, default),
			(Of(Pad, GamepadButton.South), Of(Pad, GamepadButton.East), Of(Pad, GamepadButton.North)));
		Assert.Equal((1f, 1f), (Pad.LeftStick.X, Pad.Get(GamepadButton.LeftTrigger2)));

		Input.Set(pad, GamepadButton.South, 0);
		Frame();
		Assert.Equal(default, Of(Pad, GamepadButton.South));
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		Assert.Equal((true, true, false), Of(Pad, GamepadButton.South));
	}

	[Fact]
	public void AReturningPadIsPressedInTheFrameItConnects()
	{
		var pad = Connected();
		Input.Disconnect(pad);
		Frame();
		Frame(active: false); // the focus was away while it was unplugged
		Frame();
		Frame();
		Input.Connect("Pad");
		Input.Set(pad, GamepadButton.South, 1);
		Frame();
		Assert.Equal((true, true, false), Of(Pad, GamepadButton.South));
	}

	[Fact]
	public void ATapBetweenTwoFramesHasTheThresholdsOfThePad()
	{
		var pad = Connected();
		Settings.DefaultButtonSettings = new() { PressThreshold = 0.2f, ReleaseThreshold = 0.1f };
		Input.Set(pad, GamepadButton.LeftTrigger2, 0.4f);
		Input.Set(pad, GamepadButton.LeftTrigger2, 0);
		Frame();
		Assert.Equal((false, true, true), Of(Pad, GamepadButton.LeftTrigger2));
	}

	[Theory]
	[InlineData(0.65f)] // the default, which is above
	[InlineData(float.NaN)]
	[InlineData(-1)]
	public void PressThresholdHoldsWhateverTheOtherIs(float release)
	{
		var pad = Connected();
		Settings.DefaultButtonSettings = new() { PressThreshold = 0.3f, ReleaseThreshold = release };
		foreach (var (value, pressed) in new[] { (0.29f, false), (0.3f, true), (0.5f, true), (1f, true), (0f, false) })
		{
			Input.Set(pad, GamepadButton.LeftTrigger2, value);
			Frame();
			Assert.Equal(pressed, Pad.Pressed(GamepadButton.LeftTrigger2));
		}
	}

	[Fact]
	public void AnotherModelOfTheSameNameIsAnotherPad()
	{
		var pad = Input.Connect("Pad", GamepadKind.Xbox, 1, 2);
		Input.Disconnect(pad);
		Assert.NotEqual(pad, Input.Connect("Pad", GamepadKind.Xbox, 1, 3));
		Assert.NotEqual(pad, Input.Connect("Pad", GamepadKind.Xbox, 3, 2));
		Assert.Equal(pad, Input.Connect("Pad", GamepadKind.Xbox, 1, 2));
	}

	[Fact]
	public void AClockThatGoesBackDoesNotProlongARumble()
	{
		_ms = 100_000;
		var pad = Connected();
		Send(GamepadRumbleRequest.Add(Pads()[0].Entity, TimeSpan.FromMilliseconds(100), GamepadRumbleIntensity.Max));
		Frame();
		_ms = 0;
		Frame(ms: 0);
		Frame(ms: 101);
		Assert.Equal(default, Input.Rumble(pad));
	}

	[Fact]
	public void RumbleAddsUpAndEnds()
	{
		var pad = Connected();
		var entity = Pads()[0].Entity;
		Assert.Equal(default, Input.Rumble(pad));
		Send(GamepadRumbleRequest.Add(entity, TimeSpan.FromMilliseconds(100), new(0.75f, 0.25f)),
			GamepadRumbleRequest.Add(entity, TimeSpan.FromMilliseconds(50), GamepadRumbleIntensity.StrongMax));
		Frame(ms: 10);
		Assert.Equal(new(1, 0.25f), Input.Rumble(pad));
		Frame(ms: 49);
		Assert.Equal(new(1, 0.25f), Input.Rumble(pad));
		Frame(ms: 2);
		Assert.Equal(new(0.75f, 0.25f), Input.Rumble(pad));
		Frame(ms: 50);
		Assert.Equal(default, Input.Rumble(pad));
	}

	[Fact]
	public void RumbleStops()
	{
		var pads = new[] { Input.Connect("Pad"), Input.Connect("Pad") };
		Frame();
		foreach (var (entity, _) in Pads())
			Send(GamepadRumbleRequest.Add(entity, TimeSpan.MaxValue, GamepadRumbleIntensity.Max));
		Frame(ms: 1e6f);
		Assert.All(pads, p => Assert.Equal(GamepadRumbleIntensity.Max, Input.Rumble(p)));
		Frame(active: false);
		Assert.All(pads, p => Assert.Equal(default, Input.Rumble(p)));
		Frame();

		var second = Pads().Max(p => p.Entity);
		Send(GamepadRumbleRequest.Stop(second));
		Frame();
		Assert.Equal((GamepadRumbleIntensity.Max, default), (Input.Rumble(pads[0]), Input.Rumble(pads[1])));

		// Gone and back, it is quiet.
		Input.Disconnect(pads[0]);
		Frame();
		Input.Connect("Pad");
		Frame();
		Assert.Equal(default, Input.Rumble(pads[0]));
	}

	[Fact]
	public void SenselessRumblesAreNoRumbles()
	{
		var pad = Connected();
		var entity = Pads()[0].Entity;
		Send(GamepadRumbleRequest.Add(entity, TimeSpan.FromSeconds(-1), GamepadRumbleIntensity.Max),
			GamepadRumbleRequest.Add(entity, TimeSpan.FromSeconds(1), new(float.NaN, -3)),
			GamepadRumbleRequest.Add(entity + 1000, TimeSpan.FromSeconds(1), GamepadRumbleIntensity.Max),
			default);
		Frame();
		Assert.Equal(default, Input.Rumble(pad));
		Send(GamepadRumbleRequest.Add(entity, TimeSpan.FromSeconds(1), new(float.PositiveInfinity, 9)));
		Frame();
		Assert.Equal(GamepadRumbleIntensity.Max, Input.Rumble(pad));
	}

	[Fact]
	public void ChangedIsSeenWhenThePadIsTouchedAndNotWhenItRests()
	{
		var changed = 0;
		_app.AddSystem((Query<Data<Gamepad>, Changed<Gamepad>> pads) => { foreach (var _ in pads) changed++; }).InStage(Stage.Update).Build();
		var pad = Connected();
		Frame();
		changed = 0;
		Frame();
		Assert.Equal(0, changed);
		Input.Set(pad, GamepadButton.South, 1);
		Frame(); // pressed
		Frame(); // no longer just pressed
		Frame();
		Assert.Equal(2, changed);
		Input.Set(pad, GamepadAxis.LeftStickX, 1);
		Frame();
		Frame();
		Assert.Equal(3, changed);
	}

	[Fact]
	public void TheEmptyGamepadReadsAsNothing()
	{
		var pad = default(Gamepad);
		Assert.Equal(("", Vector2.Zero, default), (pad.Name, pad.LeftStick, Of(pad, GamepadButton.South)));
	}

	[Fact]
	public void MovingPadsAllocateNothing()
	{
		long before = 0, allocated = 0;
		_app.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); })
			.InStage(InputPlugin.FeedStage).Before(InputPlugin.GamepadSet).Build();
		_app.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; })
			.InStage(Stage.First).Build();
		var (a, b) = (Connected("a"), Connected("b"));
		var entity = Pads()[0].Entity;

		var least = long.MaxValue;
		for (var run = 0; run < 6; run++)
		{
			allocated = 0;
			for (var i = 0; i < 100; i++)
			{
				Input.Set(a, GamepadAxis.LeftStickX, MathF.Sin(i));
				Input.Set(b, GamepadButton.South, i % 2);
				if (i % 10 == 0)
					Send(GamepadRumbleRequest.Add(entity, TimeSpan.FromMilliseconds(40), GamepadRumbleIntensity.WeakMax));
				Frame();
			}
			least = Math.Min(least, allocated);
		}
		Assert.NotEqual(0, before);
		Assert.Equal(0, least);
	}
}
