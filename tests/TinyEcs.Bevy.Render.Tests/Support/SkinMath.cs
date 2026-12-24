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

	/// <summary>A mesh without joints that has the shape of a bent one where it is, with its normals and tangents if it has them.</summary>
	/// <param name="mesh">As for <see cref="Bend"/>.</param>
	/// <param name="skin">As for <see cref="Bend"/>. What moves a vertex has an inverse.</param>
	/// <param name="worlds">Where each joint is.</param>
	public static Mesh Shape(Mesh mesh, SkinnedMesh skin, ReadOnlySpan<Matrix4x4> worlds)
	{
		var (normals, tangents) = ((Vector3[]?)mesh.Normals?.Clone(), (Vector4[]?)mesh.Tangents?.Clone());
		for (var i = 0; i < mesh.Positions.Length; i++)
		{
			var (joints, weights) = (mesh.Joints![i], mesh.JointWeights![i]);
			Matrix4x4 sum = default;
			foreach (var (joint, weight) in new[] { (joints.A, weights.X), (joints.B, weights.Y), (joints.C, weights.Z), (joints.D, weights.W) })
			{
				if (weight > 0)
					sum += skin.InverseBindposes[joint] * worlds[joint] * weight;
			}
			sum *= 1 / (weights.X + weights.Y + weights.Z + weights.W);
			Assert.True(Matrix4x4.Invert(sum, out var inverse));
			if (normals is not null)
				normals[i] = Vector3.Normalize(Vector3.TransformNormal(normals[i], Matrix4x4.Transpose(inverse)));
			if (tangents is not null)
				tangents[i] = new(Vector3.Normalize(Vector3.TransformNormal(tangents[i].AsVector3(), sum)), tangents[i].W * MathF.Sign(sum.GetDeterminant()));
		}
		return new() { Positions = Bend(mesh, skin, worlds), Normals = normals, Tangents = tangents, Uvs = mesh.Uvs, Colors = mesh.Colors, Indices = mesh.Indices };
	}
}
