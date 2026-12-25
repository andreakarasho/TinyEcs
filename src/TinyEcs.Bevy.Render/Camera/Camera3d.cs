using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Makes an entity a 3D camera, which looks along its -Z: it gets a <see cref="Camera"/>, a
/// <see cref="Projection.Perspective"/> one, <see cref="Msaa"/>, <see cref="Exposure"/>, <see cref="Tonemapping"/> and
/// <see cref="Transform"/> when it has none. With <see cref="Camera2d"/> as well it is a 3D camera, and that is reported.
/// </summary>
public struct Camera3d;

/// <summary>Component of a 3D camera: how much light it takes for a bright picture.</summary>
public struct Exposure
{
	/// <summary>The exposure value at ISO 100; one more halves the brightness.</summary>
	public float Ev100;

	/// <summary>9.7, as Blender. About 7 suits an interior, 15 sunlight.</summary>
	public Exposure() => Ev100 = 9.7f;

	/// <summary>What light is multiplied by.</summary>
	internal readonly float Factor => MathF.Pow(2, -Ev100) / 1.2f;
}

/// <summary>Component of a 3D camera, or of any camera with <see cref="Hdr"/>: the curve that brings light of any strength into the range of a screen.</summary>
public enum Tonemapping : byte
{
	/// <summary>None: what is brighter than 1 is cut off.</summary>
	None,
	/// <summary>Each of red, green and blue by itself, so bright colours fade.</summary>
	Reinhard,
	/// <summary>By the brightness, which keeps colours.</summary>
	ReinhardLuminance,
	/// <summary>The curve of film: more contrast.</summary>
	AcesFitted,
	/// <summary>A table of colours by Tomasz Stachowiak: neutral, and the brighter a colour is, the nearer it comes to white. What a <see cref="Camera3d"/> gets by default.</summary>
	TonyMcMapface,
	/// <summary>None, as <see cref="None"/>, but <see cref="ColorGrading"/>, <see cref="AutoExposure"/> and <see cref="DebandDither"/> work, as in a camera without this component.</summary>
	Linear,
	/// <summary>By Troy Sobotka: neutral and rather pale. As with the two below, a camera with it is drawn as with <see cref="Hdr"/>.</summary>
	AgX,
	/// <summary>By Tomasz Stachowiak: between <see cref="Reinhard"/> and <see cref="ReinhardLuminance"/>.</summary>
	SomewhatBoringDisplayTransform,
	/// <summary>Of Khronos, for goods in a shop: colours that are not bright stay as they are, but a little darker.</summary>
	KhronosPbrNeutral,
}

/// <summary>A half line in the world.</summary>
public struct Ray3d
{
	/// <summary>Where it starts.</summary>
	public Vector3 Origin;
	/// <summary>Where it goes, of length 1.</summary>
	public Vector3 Direction;

	/// <summary>The point at a distance from the origin.</summary>
	public readonly Vector3 At(float distance) => Origin + Direction * distance;
}
