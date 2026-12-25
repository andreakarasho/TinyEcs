using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Things that follow each other in a <see cref="MeshTable"/> and are one draw.</summary>
internal struct MeshGroup
{
	/// <summary>What they have in common, for who makes the table.</summary>
	public ulong Key;
	/// <summary>Its places.</summary>
	public int First, Count;
}

/// <summary>By place: all things of one material type, in the order they are drawn. The arrays may be longer than <see cref="Count"/>.</summary>
internal sealed class MeshTable
{
	public int Count;
	/// <summary>Where each is.</summary>
	public MeshInstance[] Worlds = [];
	/// <summary>Where each was in the last frame; empty while no camera has a prepass.</summary>
	public MeshInstance[] Before = [];
	public CullBounds[] Bounds = [];
	/// <summary>In order. Each place is in one of them.</summary>
	public readonly List<MeshGroup> Groups = [];
	/// <summary>By group, the <see cref="VisibilityRange"/>: where it appears, from and to, and where it goes. Empty while nothing has one. What has none lacks <see cref="CullBounds.Ranged"/>.</summary>
	public readonly List<Vector4> Ranges = [];
}
