using System.Numerics;
using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy.Input;

/// <summary>
/// A gamepad that is plugged in: a component on an entity of its own, beside its <see cref="GamepadSettings"/>
/// (Bevy's <c>Gamepad</c>). Spawned by <see cref="InputPlugin"/> when a backend connects one. A pad that goes
/// away has everything released for one more frame, then loses this component; the entity stays, and the same
/// pad gets it back.
/// </summary>
public struct Gamepad
{
	internal const int Buttons = (int)GamepadButton.DPadRight + 1, Axes = (int)GamepadAxis.RightStickY + 1;

	[InlineArray(Buttons + Axes)]
	internal struct Numbers
	{
		private float _first;
	}

	private string? _name;
	internal uint Down, JustDown, JustUp;
	/// <summary>Of the buttons, then of the axes.</summary>
	internal Numbers Values;

	/// <summary>What the system calls it.</summary>
	public string Name { readonly get => _name ?? ""; internal set => _name = value; }
	/// <summary>Whose layout it has: what to show for its buttons.</summary>
	public GamepadKind Kind { get; internal set; }
	/// <summary>The USB vendor, 0 when unknown.</summary>
	public ushort VendorId { get; internal set; }
	/// <summary>The USB product, 0 when unknown.</summary>
	public ushort ProductId { get; internal set; }

	/// <summary>Whether <paramref name="button"/> is down, in the first frame too.</summary>
	public readonly bool Pressed(GamepadButton button) => (Down & Bit(button)) != 0;
	/// <summary>Whether it went down since the last frame. One that was let go again by now has <see cref="JustReleased"/> too, and is not <see cref="Pressed"/>.</summary>
	public readonly bool JustPressed(GamepadButton button) => (JustDown & Bit(button)) != 0;
	/// <summary>Whether it was let go since the last frame.</summary>
	public readonly bool JustReleased(GamepadButton button) => (JustUp & Bit(button)) != 0;

	/// <summary>How far <paramref name="button"/> is pressed, from 0 to 1: a trigger has values between.</summary>
	public readonly float Get(GamepadButton button) => Values[(int)button];
	/// <summary>From -1 to 1; right and up are positive.</summary>
	public readonly float Get(GamepadAxis axis) => Values[Buttons + (int)axis];

	/// <summary>Right and up are positive. Each axis has its own dead zone, so a corner can be longer than 1.</summary>
	public readonly Vector2 LeftStick => new(Get(GamepadAxis.LeftStickX), Get(GamepadAxis.LeftStickY));
	/// <summary>Right and up are positive. Each axis has its own dead zone, so a corner can be longer than 1.</summary>
	public readonly Vector2 RightStick => new(Get(GamepadAxis.RightStickX), Get(GamepadAxis.RightStickY));
	/// <summary>Right and up are positive.</summary>
	public readonly Vector2 DPad => new(Get(GamepadButton.DPadRight) - Get(GamepadButton.DPadLeft), Get(GamepadButton.DPadUp) - Get(GamepadButton.DPadDown));

	internal static uint Bit(GamepadButton button) => 1u << (int)button;
}

/// <summary>A button of a <see cref="Gamepad"/>, by its place: <see cref="South"/> says A on an Xbox pad, a cross on a PlayStation one, B on a Nintendo one.</summary>
public enum GamepadButton
{
	South,
	East,
	North,
	West,
	/// <summary>The left shoulder button, LB or L1.</summary>
	LeftTrigger,
	/// <summary>The left trigger, LT or L2, with values between 0 and 1.</summary>
	LeftTrigger2,
	/// <summary>The right shoulder button, RB or R1.</summary>
	RightTrigger,
	/// <summary>The right trigger, RT or R2, with values between 0 and 1.</summary>
	RightTrigger2,
	/// <summary>Back, View, Share or minus.</summary>
	Select,
	/// <summary>Start, Menu, Options or plus.</summary>
	Start,
	/// <summary>The logo. The system may keep it for itself.</summary>
	Mode,
	/// <summary>The left stick pressed in.</summary>
	LeftThumb,
	/// <summary>The right stick pressed in.</summary>
	RightThumb,
	DPadUp,
	DPadDown,
	DPadLeft,
	DPadRight,
}

/// <summary>An axis of a stick of a <see cref="Gamepad"/>; right and up are positive.</summary>
public enum GamepadAxis
{
	LeftStickX,
	LeftStickY,
	RightStickX,
	RightStickY,
}

/// <summary>Whose layout a <see cref="Gamepad"/> has: what to show for its buttons.</summary>
public enum GamepadKind
{
	Unknown,
	Xbox,
	PlayStation,
	Nintendo,
}

/// <summary>An event: a gamepad was plugged in or went away. Readable from <see cref="Stage.First"/> of that frame on.</summary>
/// <param name="Gamepad">Its entity.</param>
/// <param name="Connected">False when it went away.</param>
public readonly record struct GamepadConnectionEvent(ulong Gamepad, bool Connected);

/// <summary>How strong the motors of a gamepad turn, each from 0 to 1.</summary>
/// <param name="StrongMotor">The heavy, slow one, on the left on most pads.</param>
/// <param name="WeakMotor">The light, fast one.</param>
public readonly record struct GamepadRumbleIntensity(float StrongMotor, float WeakMotor)
{
	/// <summary>Both motors at full strength.</summary>
	public static readonly GamepadRumbleIntensity Max = new(1, 1);
	/// <summary>Only the strong motor, at full strength.</summary>
	public static readonly GamepadRumbleIntensity StrongMax = new(1, 0);
	/// <summary>Only the weak motor, at full strength.</summary>
	public static readonly GamepadRumbleIntensity WeakMax = new(0, 1);
}

/// <summary>An event to send with an <c>EventWriter</c>: lets a gamepad rumble, or stops it. A pad that cannot rumble ignores it.</summary>
public readonly struct GamepadRumbleRequest
{
	internal ulong Gamepad { get; private init; }
	/// <summary>Null stops.</summary>
	internal TimeSpan? Duration { get; private init; }
	internal GamepadRumbleIntensity Intensity { get; private init; }

	/// <summary>Lets the pad of an entity rumble for a time. Rumbles at the same time add up, to 1 at most.</summary>
	public static GamepadRumbleRequest Add(ulong gamepad, TimeSpan duration, GamepadRumbleIntensity intensity)
		=> new() { Gamepad = gamepad, Duration = duration, Intensity = intensity };

	/// <summary>Ends all rumbles of the pad of an entity.</summary>
	public static GamepadRumbleRequest Stop(ulong gamepad) => new() { Gamepad = gamepad };
}
