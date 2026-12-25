namespace TinyEcs.Bevy.UI;

public enum ValType : byte
{
	Auto = 0,
	Px = 1,
	Percent = 2,
	/// <summary>Fill the space the parent has left after its fixed / fit siblings
	/// Min/Max clamp it; several Grow siblings share equally.</summary>
	Grow = 3,
	/// <summary>Percent of the width of the surface.</summary>
	Vw = 4,
	/// <summary>Percent of the height of the surface.</summary>
	Vh = 5,
	/// <summary>Percent of the smaller side of the surface.</summary>
	VMin = 6,
	/// <summary>Percent of the larger side of the surface.</summary>
	VMax = 7,
}

public struct Val : IEquatable<Val>
{
	public ValType Type;
	public float Value;

	public Val(ValType type, float value)
	{
		Type = type;
		Value = value;
	}

	public static readonly Val Auto = new(ValType.Auto, 0);
	public static Val Px(float v) => new(ValType.Px, v);
	public static Val Percent(float v) => new(ValType.Percent, v);
	public static readonly Val Grow = new(ValType.Grow, 0);
	public static Val Vw(float v) => new(ValType.Vw, v);
	public static Val Vh(float v) => new(ValType.Vh, v);
	public static Val VMin(float v) => new(ValType.VMin, v);
	public static Val VMax(float v) => new(ValType.VMax, v);

	/// <summary>A part of the surface in <see cref="ValType.Px"/>; any other as it is.</summary>
	/// <param name="surface"><see cref="UiSurface.LogicalSize"/>.</param>
	public readonly Val InPx(System.Numerics.Vector2 surface) => Type switch
	{
		ValType.Vw => Px(Value * surface.X / 100),
		ValType.Vh => Px(Value * surface.Y / 100),
		ValType.VMin => Px(Value * MathF.Min(surface.X, surface.Y) / 100),
		ValType.VMax => Px(Value * MathF.Max(surface.X, surface.Y) / 100),
		_ => this,
	};

	public readonly bool IsAuto => Type == ValType.Auto;

	// Exact (bitwise-ish) compare, not epsilon: callers use it to decide whether
	// a layout write is a real change worth marking for the relayout gate, and a
	// sub-epsilon drift that never converges would pin the gate open.
	public readonly bool Equals(Val other) => Type == other.Type && Value == other.Value;
	public readonly override bool Equals(object? obj) => obj is Val v && Equals(v);
	public readonly override int GetHashCode() => HashCode.Combine((byte)Type, Value);
	public static bool operator ==(Val a, Val b) => a.Equals(b);
	public static bool operator !=(Val a, Val b) => !a.Equals(b);
}

public record struct UiRect
{
	public Val Left, Right, Top, Bottom;

	public UiRect(Val l, Val r, Val t, Val b) { Left = l; Right = r; Top = t; Bottom = b; }

	public static readonly UiRect Zero = new(Val.Px(0), Val.Px(0), Val.Px(0), Val.Px(0));
	/// <inheritdoc cref="Val.InPx"/>
	public readonly UiRect InPx(System.Numerics.Vector2 surface) => new(Left.InPx(surface), Right.InPx(surface), Top.InPx(surface), Bottom.InPx(surface));
	public static UiRect All(float px) { var v = Val.Px(px); return new UiRect(v, v, v, v); }
	public static UiRect Symmetric(float h, float v) => new(Val.Px(h), Val.Px(h), Val.Px(v), Val.Px(v));
	public static UiRect Horizontal(float px) => new(Val.Px(px), Val.Px(px), Val.Px(0), Val.Px(0));
	public static UiRect Vertical(float px) => new(Val.Px(0), Val.Px(0), Val.Px(px), Val.Px(px));
}

public enum Display : byte
{
	Flex = 0,
	None = 1,
	/// <summary>CSS block flow: children stack vertically at full width.</summary>
	Block = 2,
	/// <summary>CSS grid: tracks from <see cref="GridTemplate"/>, items placed by <see cref="GridPlacement"/>.</summary>
	Grid = 3,
}

public enum PositionType : byte
{
	Relative = 0,
	Absolute = 1,
}

public enum Overflow : byte
{
	Visible = 0,
	Clip = 1,
	Scroll = 2,
}

public enum FlexDirection : byte
{
	Row = 0,
	Column = 1,
	RowReverse = 2,
	ColumnReverse = 3,
}

/// <summary><c>Start</c> / <c>End</c> here and in the other alignments follow a reverse direction (CSS
/// <c>flex-start</c>), the <c>Logical</c> ones don't (CSS <c>start</c>).</summary>
public enum JustifyContent : byte
{
	Start = 0,
	Center = 1,
	End = 2,
	SpaceBetween = 3,
	SpaceAround = 4,
	SpaceEvenly = 5,
	LogicalStart = 6,
	LogicalEnd = 7,
	/// <summary>Grid: auto tracks share the free space. Flex: as <c>Start</c>.</summary>
	Stretch = 8,
}

/// <summary>How the lines of a wrapping flex container or the tracks of a grid share the cross axis.</summary>
public enum AlignContent : byte
{
	Start = 0,
	Center = 1,
	End = 2,
	Stretch = 3,
	SpaceBetween = 4,
	SpaceAround = 5,
	SpaceEvenly = 6,
	LogicalStart = 7,
	LogicalEnd = 8,
}

public enum AlignItems : byte
{
	Start = 0,
	Center = 1,
	End = 2,
	Stretch = 3,
	Baseline = 4,
	LogicalStart = 5,
	LogicalEnd = 6,
}

/// <summary>A child's own alignment; <c>Auto</c> follows the parent's. The others are
/// <see cref="AlignItems"/>'s, one up.</summary>
public enum AlignSelf : byte
{
	Auto = 0,
	Start = 1,
	Center = 2,
	End = 3,
	Stretch = 4,
	Baseline = 5,
	LogicalStart = 6,
	LogicalEnd = 7,
}

public enum FlexWrap : byte { NoWrap = 0, Wrap = 1, WrapReverse = 2 }

/// <summary>Whether <c>Width</c> / <c>Height</c> include padding and border (CSS <c>box-sizing</c>).</summary>
public enum BoxSizing : byte { BorderBox = 0, ContentBox = 1 }

/// <summary>A child of a <see cref="Display.Block"/> parent taken out of the flow to one side (CSS <c>float</c>).
/// Boxes only: there is no text flowing around it.</summary>
public enum Float : byte { None = 0, Left = 1, Right = 2 }

/// <summary>Moves a <see cref="Display.Block"/> child below the earlier floats (CSS <c>clear</c>).</summary>
public enum Clear : byte { None = 0, Left = 1, Right = 2, Both = 3 }

/// <summary>CSS <c>direction</c>.</summary>
public enum UiDirection : byte { Ltr = 0, Rtl = 1 }
