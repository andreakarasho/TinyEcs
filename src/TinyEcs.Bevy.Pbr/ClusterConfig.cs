using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: how its view is cut into clusters. For each there is a list of the point and spot lights that may reach into it, and a pixel adds up only those of its
/// own. The default suits most scenes. At most 4096 clusters: with more, with less than one in a direction, or with numbers that make no sense, the default is used.
/// </summary>
public struct ClusterConfig
{
	internal const int MaxClusters = 4096;

	// FixedZ comes first, so that `default` has a total of 0, which makes no sense, and does not turn the lights off.
	internal enum Mode : byte { FixedZ, XYZ, None }

	internal Mode Kind;
	/// <summary>Of <see cref="Mode.FixedZ"/>: how many there are at most.</summary>
	internal int Total;
	/// <summary>How many in each direction; of <see cref="Mode.FixedZ"/> only the slices.</summary>
	internal int X, Y, Z;
	internal ClusterZConfig ZConfig;

	/// <summary><see cref="FixedZ"/> with 4096 clusters in 24 slices.</summary>
	public ClusterConfig() => this = FixedZ();

	/// <summary>No clusters: no point or spot light shines.</summary>
	public static ClusterConfig None => new(Mode.None, 0, 0, 0, 0, new());

	/// <summary>One cluster: each pixel adds up all lights of the camera. For few lights that reach everything.</summary>
	public static ClusterConfig Single => XYZ(1, 1, 1);

	/// <summary>As many as it says: across, from top to bottom, and in slices from near to far.</summary>
	/// <param name="x">Across the view.</param>
	/// <param name="y">From its top to its bottom.</param>
	/// <param name="z">Slices, from near to far.</param>
	/// <param name="zConfig">Where the slices are.</param>
	public static ClusterConfig XYZ(int x, int y, int z, ClusterZConfig? zConfig = null) => new(Mode.XYZ, 0, x, y, z, zConfig ?? new());

	/// <summary>
	/// A number of slices, each cut into parts that are as square on the screen as they can be. For a view from above, where all lights are about as far away, few slices are better: there are more
	/// parts in each then.
	/// </summary>
	/// <param name="total">How many clusters there are at most.</param>
	/// <param name="zSlices">Slices, from near to far.</param>
	/// <param name="zConfig">Where the slices are.</param>
	public static ClusterConfig FixedZ(int total = MaxClusters, int zSlices = 24, ClusterZConfig? zConfig = null) => new(Mode.FixedZ, total, 0, 0, zSlices, zConfig ?? new());

	private ClusterConfig(Mode kind, int total, int x, int y, int z, ClusterZConfig zConfig) => (Kind, Total, X, Y, Z, ZConfig) = (kind, total, x, y, z, zConfig);

	internal readonly bool MakesSense => Kind == Mode.None || ZConfig.MakesSense && Z > 0
		&& (Kind == Mode.FixedZ ? Total is > 0 and <= MaxClusters : X > 0 && Y > 0 && Math.BigMul(X, Y) <= MaxClusters && Math.BigMul(X * Y, Z) <= MaxClusters);
}

/// <summary>Where the slices of a <see cref="ClusterConfig"/> are. Distances are along the axis of the camera and in its space, as <see cref="Projection.Near"/> is.</summary>
public struct ClusterZConfig
{
	/// <summary>Where the first slice ends: 5. The others grow from there on, each by the same factor. In an orthographic view all are equally deep, and this does not count.</summary>
	public float FirstSliceDepth;
	/// <summary>How far the slices go: <see cref="ClusterFarZMode.MaxClusterableObjectRange"/>.</summary>
	public ClusterFarZMode FarZMode;

	/// <summary>The first slice ends at 5, and the slices go as far as the lights do.</summary>
	public ClusterZConfig() => FirstSliceDepth = 5;

	internal readonly bool MakesSense => IsDistance(FirstSliceDepth) && IsDistance(FarZMode.Depth ?? 1);

	private static bool IsDistance(float distance) => distance is > 0 and < float.PositiveInfinity;
}

/// <summary>Up to where the slices of a <see cref="ClusterConfig"/> are cut. What is farther away belongs to the last one.</summary>
public struct ClusterFarZMode
{
	/// <summary>Null: as far as the lights reach.</summary>
	internal float? Depth;

	/// <summary>Up to where the farthest light ends that reaches into the view. The default.</summary>
	public static ClusterFarZMode MaxClusterableObjectRange => default;

	/// <summary>Always up to the same distance.</summary>
	public static ClusterFarZMode Constant(float depth) => new() { Depth = depth };
}
