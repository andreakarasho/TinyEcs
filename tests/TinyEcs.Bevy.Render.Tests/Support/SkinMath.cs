using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a skin does to a mesh, by the formula of glTF, with none of the code that the renderer has for it.</summary>
internal static class SkinMath
{
	/// <summary>Where each vertex is in the world.</summary>
	/// <param name="mesh">Its weights are not below 0, and one of each vertex is above.</param>
	/// <param name="skin">Its joints are not asked.</param>
	/// <param name="worlds">Where each joint is.</param>
	public static Vector3[] Bend(Mesh mesh, SkinnedMesh skin, ReadOnlySpan<Matrix4x4> worlds)
	{
		var bent = new Vector3[mesh.Positions.Length];
		for (var i = 0; i < bent.Length; i++)
		{
			var (joints, weights) = (mesh.Joints![i], mesh.JointWeights![i]);
			var sum = weights.X + weights.Y + weights.Z + weights.W;
			foreach (var (joint, weight) in new[] { (joints.A, weights.X), (joints.B, weights.Y), (joints.C, weights.Z), (joints.D, weights.W) })
			{
				if (weight > 0)
					bent[i] += Vector3.Transform(mesh.Positions[i], skin.InverseBindposes[joint] * worlds[joint]) * (weight / sum);
			}
		}
		return bent;
	}
}
