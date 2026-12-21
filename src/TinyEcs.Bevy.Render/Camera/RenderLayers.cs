namespace TinyEcs.Bevy.Render;

/// <summary>
/// The layers an entity is on, or a camera draws: a camera sees the entities it shares a layer with.
/// Without this component, both are on layer 0. <c>default(RenderLayers)</c> is on none.
/// </summary>
public struct RenderLayers
{
	/// <summary>One bit per layer, 32 in all.</summary>
	public uint Mask;

	/// <summary>Layer 0.</summary>
	public RenderLayers() => Mask = 1;

	/// <summary>One layer, 0 to 31.</summary>
	/// <exception cref="ArgumentOutOfRangeException">There is no such layer.</exception>
	public static RenderLayers Layer(int n)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(n);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 31);
		return new() { Mask = 1u << n };
	}

	/// <summary>Whether the two share a layer.</summary>
	public readonly bool Intersects(RenderLayers o) => (Mask & o.Mask) != 0;
}
