namespace TinyEcs.Bevy.Input;

/// <summary>
/// Where a backend feeds gamepads, a resource. Games read <see cref="Gamepad"/> instead.
///
/// Contract: in <see cref="InputPlugin.FeedSet"/>, once per frame, call <see cref="Connect"/>,
/// <see cref="Set(int, GamepadButton, float)"/>, <see cref="Set(int, GamepadAxis, float)"/> and
/// <see cref="Disconnect"/> in the order things happened, then <see cref="Update"/>. After
/// <see cref="InputPlugin.GamepadSet"/> hand <see cref="Rumble"/> of each pad to its motors.
/// </summary>
public sealed class GamepadInput
{
	private const int NoInput = -1; // a RawEvent that connects or disconnects

	private readonly record struct RawEvent(int Pad, int Input, float Value);

	private struct RunningRumble
	{
		public double MsLeft;
		public GamepadRumbleIntensity Intensity;
	}

	private sealed class Pad
	{
		public string? Serial;
		/// <summary>As the backend has it; <see cref="Connected"/> follows when its events are applied.</summary>
		public bool PluggedIn;
		public bool Connected;
		/// <summary>The entity has been given the component.</summary>
		public bool Shown;
		public ulong Entity;
		public Gamepad State;
		/// <summary>What the backend said last, and what of it counted (<c>Threshold</c>). By button, then by axis.</summary>
		public readonly float[] Raw = new float[Gamepad.Buttons + Gamepad.Axes], Taken = new float[Gamepad.Buttons + Gamepad.Axes];
		/// <summary>Buttons that count as up until they are let go: they were held when the focus came back.</summary>
		public uint Stale;
		public readonly List<RunningRumble> Rumbles = [];
		public GamepadRumbleIntensity Rumble;
	}

	private readonly List<Pad> _pads = [];
	private readonly List<RawEvent> _events = [];
	private float _now, _lastNow;
	private bool _active = true, _wasActive = true;

	/// <summary>A pad was plugged in. One that was here before, by all that is said here, gets its entity back.</summary>
	/// <param name="name">What the system calls it.</param>
	/// <param name="kind">Whose layout it has.</param>
	/// <param name="vendorId">The USB vendor, 0 when unknown.</param>
	/// <param name="productId">The USB product, 0 when unknown.</param>
	/// <param name="serial">Tells apart two pads of one model, when there is one.</param>
	/// <returns>The number to call it by from now on.</returns>
	public int Connect(string name, GamepadKind kind = GamepadKind.Unknown, ushort vendorId = 0, ushort productId = 0, string? serial = null)
	{
		var index = _pads.FindIndex(p => !p.PluggedIn && (p.State.Name, p.State.Kind, p.State.VendorId, p.State.ProductId, p.Serial) == (name, kind, vendorId, productId, serial));
		if (index < 0)
		{
			index = _pads.Count;
			_pads.Add(new() { State = new() { Name = name, Kind = kind, VendorId = vendorId, ProductId = productId }, Serial = serial });
		}
		_pads[index].PluggedIn = true;
		_events.Add(new(index, NoInput, 1));
		return index;
	}

	/// <summary>A pad went away. What it held is released.</summary>
	public void Disconnect(int pad)
	{
		if (!_pads[pad].PluggedIn)
			return;
		_pads[pad].PluggedIn = false;
		_events.Add(new(pad, NoInput, 0));
	}

	/// <summary>How far a button is pressed now, from 0 to 1. A value that is no number is ignored.</summary>
	public void Set(int pad, GamepadButton button, float value) => Set(pad, (int)button, value);

	/// <summary>Where an axis is now, from -1 to 1; right and up are positive. A value that is no number is ignored.</summary>
	public void Set(int pad, GamepadAxis axis, float value) => Set(pad, Gamepad.Buttons + (int)axis, value);

	private void Set(int pad, int input, float value)
	{
		if (_pads[pad].PluggedIn && !float.IsNaN(value))
			_events.Add(new(pad, input, value));
	}

	/// <summary>Advance one frame.</summary>
	/// <param name="totalTimeMs">A monotonic clock in milliseconds.</param>
	/// <param name="active">Whether the window has the focus: while not, nothing is held and no motor turns.</param>
	public void Update(float totalTimeMs, bool active = true)
	{
		_now = totalTimeMs;
		_active = active;
	}

	/// <summary>How the motors of a pad should turn now.</summary>
	public GamepadRumbleIntensity Rumble(int pad) => _active ? _pads[pad].Rumble : default;

	/// <summary>Turns what was fed since the last frame into components and events.</summary>
	internal void Apply(Commands commands, Query<Data<Gamepad>> gamepads, Query<View<GamepadSettings>> settings,
		EventWriter<GamepadConnectionEvent> connections, EventReader<GamepadRumbleRequest> requests)
	{
		foreach (var pad in _pads)
		{
			if (pad.Shown && !pad.Connected)
			{
				pad.Shown = false;
				if (commands.TryEntity(pad.Entity, out var gone))
					gone.Remove<Gamepad>();
			}
			pad.State.JustDown = pad.State.JustUp = 0;
			if (!_active || !_wasActive)
			{
				pad.State.Down = 0;
				pad.Stale = uint.MaxValue;
			}
		}

		foreach (var e in _events)
		{
			var pad = _pads[e.Pad];
			if (e.Input != NoInput)
			{
				pad.Raw[e.Input] = e.Value;
				if (e.Input < Gamepad.Buttons)
					Step(pad, (GamepadButton)e.Input, SettingsOf(pad, settings));
			}
			else if (e.Value != 0)
			{
				pad.Connected = true;
				pad.Shown = false;
				if (_active && _wasActive)
					pad.Stale = 0; // nothing of it was held while the focus was away
				if (!commands.TryEntity(pad.Entity, out _))
					pad.Entity = commands.Spawn().Id;
				connections.Send(new(pad.Entity, true));
			}
			else
			{
				pad.Connected = false;
				Array.Clear(pad.Raw);
				pad.State.JustUp |= pad.State.Down;
				pad.State.Down = 0;
				pad.Rumbles.Clear();
				connections.Send(new(pad.Entity, false));
			}
		}
		_events.Clear();

		foreach (var pad in _pads)
			if (pad.Connected || pad.Shown)
				Show(pad, commands, gamepads, SettingsOf(pad, settings), settings.Contains(pad.Entity));

		Mix(requests);
		_wasActive = _active;
	}

	private static GamepadSettings SettingsOf(Pad pad, Query<View<GamepadSettings>> settings)
	{
		if (!settings.TryGet(pad.Entity, out var row))
			return new();
		row.Deconstruct(out var own);
		return own.Ref;
	}

	private static void Step(Pad pad, GamepadButton button, in GamepadSettings settings)
	{
		var (raw, bit, bounds) = (pad.Raw[(int)button], Gamepad.Bit(button), settings.Of(button));
		// Never between the two when they are the wrong way round, and at 0 it is up whatever they are.
		if (raw <= 0 || (raw < bounds.PressThreshold && !(raw > bounds.ReleaseThreshold)))
		{
			pad.Stale &= ~bit;
			pad.State.JustUp |= pad.State.Down & bit;
			pad.State.Down &= ~bit;
		}
		else if (raw >= bounds.PressThreshold && ((pad.Stale | pad.State.Down) & bit) == 0)
		{
			pad.State.Down |= bit;
			pad.State.JustDown |= bit;
		}
	}

	// All of it each frame, so that new settings hold for what does not move.
	private void Show(Pad pad, Commands commands, Query<Data<Gamepad>> gamepads, in GamepadSettings settings, bool hasSettings)
	{
		ref var state = ref pad.State;
		for (var i = 0; i < Gamepad.Buttons; i++)
		{
			Step(pad, (GamepadButton)i, settings);
			var zones = settings.ValueOf((GamepadButton)i);
			state.Values[i] = zones.Apply(Take(pad, i, zones.Apply(pad.Raw[i]), zones.Threshold));
		}
		for (var i = 0; i < Gamepad.Axes; i++)
		{
			var (zones, input) = (settings.Of((GamepadAxis)i), Gamepad.Buttons + i);
			state.Values[input] = zones.Apply(Take(pad, input, zones.Apply(pad.Raw[input]), zones.Threshold));
		}
		if (!_active)
		{
			state.Down = state.JustDown = state.JustUp = 0;
			state.Values = default;
		}

		if (!pad.Shown)
		{
			pad.Shown = true;
			var entity = commands.Entity(pad.Entity).Insert(state);
			if (!hasSettings)
				entity.Insert(new GamepadSettings());
		}
		else if (gamepads.TryGet(pad.Entity, out var row))
		{
			row.Deconstruct(out var shown);
			ref var old = ref shown.Ref;
			if ((old.Down, old.JustDown, old.JustUp) == (state.Down, state.JustDown, state.JustUp)
				&& ((ReadOnlySpan<float>)old.Values).SequenceEqual(state.Values))
				return;
			old = state;
			gamepads.SetChanged<Gamepad>(pad.Entity);
		}
	}

	// Rest and full always count: a stick let go must not keep a little of its way.
	private static float Take(Pad pad, int input, float value, float threshold)
	{
		ref var taken = ref pad.Taken[input];
		if (value is 0 or 1 or -1 || Math.Abs(pad.Raw[input] - taken) > threshold)
			taken = pad.Raw[input];
		return taken;
	}

	private void Mix(EventReader<GamepadRumbleRequest> requests)
	{
		var passed = Math.Max(_now - _lastNow, 0);
		_lastNow = _now;
		foreach (var pad in _pads)
			for (var i = pad.Rumbles.Count - 1; i >= 0; i--)
			{
				var rumble = pad.Rumbles[i];
				if ((rumble.MsLeft -= passed) > 0)
					pad.Rumbles[i] = rumble;
				else
					pad.Rumbles.RemoveAt(i);
			}

		foreach (var request in requests)
			foreach (var pad in _pads)
			{
				if (!pad.Connected || pad.Entity != request.Gamepad)
					continue;
				if (request.Duration is not { } duration)
					pad.Rumbles.Clear();
				else if (duration > TimeSpan.Zero)
					pad.Rumbles.Add(new()
					{
						MsLeft = duration.TotalMilliseconds,
						Intensity = new(Strength(request.Intensity.StrongMotor), Strength(request.Intensity.WeakMotor)),
					});
			}

		foreach (var pad in _pads)
		{
			var (strong, weak) = (0f, 0f);
			foreach (var rumble in pad.Rumbles)
				(strong, weak) = (strong + rumble.Intensity.StrongMotor, weak + rumble.Intensity.WeakMotor);
			pad.Rumble = new(Math.Min(strong, 1), Math.Min(weak, 1));
		}

		static float Strength(float value) => value > 0 ? Math.Min(value, 1) : 0; // no number is 0 too
	}
}
