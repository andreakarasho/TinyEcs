namespace TinyEcs.Bevy.Input;

/// <summary>
/// How the raw values of a <see cref="Gamepad"/> are read: a component beside it, with Bevy's names and defaults.
/// Write it in place; it holds from the next frame on, also for a stick that does not move. It stays when the pad goes away.
/// </summary>
public struct GamepadSettings
{
	/// <summary>For the buttons without an entry in <see cref="ButtonSettings"/>.</summary>
	public ButtonSettings DefaultButtonSettings = new();
	/// <summary>For the axes without an entry in <see cref="AxisSettings"/>.</summary>
	public AxisSettings DefaultAxisSettings = new();
	/// <summary>For the buttons without an entry in <see cref="ButtonAxisSettings"/>.</summary>
	public ButtonAxisSettings DefaultButtonAxisSettings = new();
	/// <summary>When single buttons count as pressed.</summary>
	public Dictionary<GamepadButton, ButtonSettings>? ButtonSettings;
	/// <summary>The zones of single axes.</summary>
	public Dictionary<GamepadAxis, AxisSettings>? AxisSettings;
	/// <summary>The zones of single buttons, as of a trigger.</summary>
	public Dictionary<GamepadButton, ButtonAxisSettings>? ButtonAxisSettings;

	/// <summary>The defaults of Bevy.</summary>
	public GamepadSettings() { }

	internal readonly ButtonSettings Of(GamepadButton button)
		=> ButtonSettings is not null && ButtonSettings.TryGetValue(button, out var own) ? own : DefaultButtonSettings;

	internal readonly AxisSettings Of(GamepadAxis axis)
		=> AxisSettings is not null && AxisSettings.TryGetValue(axis, out var own) ? own : DefaultAxisSettings;

	internal readonly ButtonAxisSettings ValueOf(GamepadButton button)
		=> ButtonAxisSettings is not null && ButtonAxisSettings.TryGetValue(button, out var own) ? own : DefaultButtonAxisSettings;

	/// <summary>0 up to <paramref name="dead"/>, 1 from <paramref name="live"/> on, a straight line between. Always a number, whatever the zones are.</summary>
	internal static float Rescale(float raw, float dead, float live)
		=> !(raw > dead) ? 0 : !(raw < live) ? 1 : (raw - dead) / (live - dead);
}

/// <summary>When a button counts as pressed. Two bounds, so that a trigger held at one of them does not flicker.</summary>
public struct ButtonSettings
{
	/// <summary>Pressed from this value on.</summary>
	public float PressThreshold = 0.75f;
	/// <summary>Released at this value and below, if that is below <see cref="PressThreshold"/>.</summary>
	public float ReleaseThreshold = 0.65f;

	/// <summary>The defaults of Bevy.</summary>
	public ButtonSettings() { }
}

/// <summary>The zones of an axis of a stick. What lies between the dead and the live zone is stretched from 0 to 1.</summary>
public struct AxisSettings
{
	/// <summary>From here down it is -1.</summary>
	public float LivezoneLowerbound = -1;
	/// <summary>From here up to <see cref="DeadzoneUpperbound"/> it is 0.</summary>
	public float DeadzoneLowerbound = -0.05f;
	/// <summary>From <see cref="DeadzoneLowerbound"/> up to here it is 0.</summary>
	public float DeadzoneUpperbound = 0.05f;
	/// <summary>From here up it is 1.</summary>
	public float LivezoneUpperbound = 1;
	/// <summary>A smaller change is ignored, but not one that ends at 0, 1 or -1.</summary>
	public float Threshold = 0.01f;

	/// <summary>The defaults of Bevy.</summary>
	public AxisSettings() { }

	internal readonly float Apply(float raw) => raw < 0
		? -GamepadSettings.Rescale(-raw, -DeadzoneLowerbound, -LivezoneLowerbound)
		: GamepadSettings.Rescale(raw, DeadzoneUpperbound, LivezoneUpperbound);
}

/// <summary>The zones of the value of a button, as of a trigger. What lies between is stretched from 0 to 1.</summary>
public struct ButtonAxisSettings
{
	/// <summary>From here up it is 1.</summary>
	public float High = 0.95f;
	/// <summary>Up to here it is 0.</summary>
	public float Low = 0.05f;
	/// <summary>A smaller change is ignored, but not one that ends at 0 or 1.</summary>
	public float Threshold = 0.01f;

	/// <summary>The defaults of Bevy.</summary>
	public ButtonAxisSettings() { }

	internal readonly float Apply(float raw) => GamepadSettings.Rescale(raw, Low, High);
}
