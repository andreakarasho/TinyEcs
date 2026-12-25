using System.Numerics;

namespace TinyEcs.Bevy.UI;

/// <summary>A length for each axis.</summary>
public record struct Val2(Val X, Val Y)
{
	/// <summary>Both the same.</summary>
	public static Val2 All(Val v) => new(v, v);
	/// <summary>Both in pixels.</summary>
	public static Val2 Px(float x, float y) => new(Val.Px(x), Val.Px(y));
	/// <summary>Both in percent.</summary>
	public static Val2 Percent(float x, float y) => new(Val.Percent(x), Val.Percent(y));
}

/// <summary>
/// Moves, turns and scales a <see cref="Node"/> with its children where they are painted, clipped and found by the pointer. The
/// layout does not know of it: the node keeps its room, and nothing else moves.
/// After a write in place, call <c>query.SetChanged</c>, as for a <see cref="Node"/>.
/// </summary>
public record struct UiTransform
{
	/// <summary>What it is moved by, last. <see cref="ValType.Percent"/> is of its own size, and <see cref="Val.Auto"/> is 0.</summary>
	public Val2 Translation;
	/// <summary>Along its own axes, from its middle. A negative one mirrors.</summary>
	public Vector2 Scale;
	/// <summary>Radians around its middle, clockwise.</summary>
	public float Rotation;

	/// <summary>No translation, no rotation, scale 1. <c>default(UiTransform)</c> has scale 0 instead.</summary>
	public UiTransform() => Scale = Vector2.One;

	/// <summary>One that changes nothing.</summary>
	public static readonly UiTransform Identity = new();
	/// <summary>One that only moves.</summary>
	public static UiTransform FromTranslation(Val2 translation) => new() { Translation = translation };
	/// <summary>One that only moves.</summary>
	public static UiTransform FromXY(Val x, Val y) => FromTranslation(new(x, y));
	/// <summary>One that only turns, in radians.</summary>
	public static UiTransform FromRotation(float rotation) => new() { Rotation = rotation };
	/// <summary>One that only scales.</summary>
	public static UiTransform FromScale(Vector2 scale) => new() { Scale = scale };

	/// <summary>In units of the layout, for a surface of this size.</summary>
	internal readonly UiTransform InUnits(Vector2 surface, float scale)
	{
		return this with { Translation = new(Of(Translation.X), Of(Translation.Y)) };

		Val Of(Val v) => v.InPx(surface) is { Type: ValType.Px } px ? Val.Px(px.Value * scale) : v;
	}

	/// <summary>That of a node with this box, from <see cref="InUnits"/>.</summary>
	internal readonly Matrix3x2 Around(in Paint.BoundingBox box)
	{
		var middle = new Vector2(box.X + box.Width / 2, box.Y + box.Height / 2);
		return Matrix3x2.CreateScale(Scale, middle) * Matrix3x2.CreateRotation(Rotation, middle)
			* Matrix3x2.CreateTranslation(Of(Translation.X, box.Width), Of(Translation.Y, box.Height));

		static float Of(Val v, float size) => v.Type switch { ValType.Px => v.Value, ValType.Percent => v.Value * size / 100, _ => 0 };
	}
}
