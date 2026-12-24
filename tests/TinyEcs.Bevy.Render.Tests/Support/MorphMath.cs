using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What morph targets do to a mesh, by the formula of glTF, with none of the code that the renderer has for it.</summary>
internal static class MorphMath
{
	/// <summary>
	/// A mesh without targets that has the shape of one with them: for positions, normals and the XYZ of tangents, value + sum of weight * difference. Normals and tangents are not normalised:
	/// the renderer does that after the joints. A mesh without normals has those that <see cref="Mesh.ComputeNormals()"/> gives at rest, as when it is drawn; one without tangents gets none.
	/// </summary>
	/// <param name="mesh">Stays as it is. All else that it has is shared with the new one.</param>
	/// <param name="weights">Those that are missing count as 0, as do weights and differences that are not finite; those that are too many are ignored.</param>
	public static Mesh Moved(Mesh mesh, ReadOnlySpan<float> weights)
	{
		var resting = new Mesh { Positions = mesh.Positions, Normals = mesh.Normals, Indices = mesh.Indices };
		if (resting.Normals is null)
			resting.ComputeNormals();
		var (positions, normals, tangents) = ((Vector3[])mesh.Positions.Clone(), (Vector3[])resting.Normals!.Clone(), (Vector4[]?)mesh.Tangents?.Clone());
		var targets = mesh.MorphTargets ?? [];
		for (var t = 0; t < Math.Min(targets.Length, weights.Length); t++)
		{
			for (var i = 0; i < positions.Length; i++)
			{
				positions[i] += Difference(targets[t].Positions, i, weights[t]);
				normals[i] += Difference(targets[t].Normals, i, weights[t]);
				if (tangents is not null)
					tangents[i] += new Vector4(Difference(targets[t].Tangents, i, weights[t]), 0);
			}
		}
		return new()
		{
			Positions = positions, Normals = normals, Tangents = tangents, Uvs = mesh.Uvs, Colors = mesh.Colors, Joints = mesh.Joints, JointWeights = mesh.JointWeights, Indices = mesh.Indices,
		};
	}

	private static Vector3 Difference(Vector3[]? all, int vertex, float weight)
	{
		if (all is null)
			return default;
		static float Number(float value) => float.IsFinite(value) ? value : 0;
		return new Vector3(Number(all[vertex].X), Number(all[vertex].Y), Number(all[vertex].Z)) * Number(weight);
	}
}
