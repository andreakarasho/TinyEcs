using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// Where an entity is, relative to its <see cref="Parent"/> when that has a transform too, else to the
/// world. <see cref="TransformPlugin"/> computes the <see cref="GlobalTransform"/> from it, which it
/// also adds. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c> is needed.
/// </summary>
public struct Transform
{
	/// <summary>The position. Y is up, and higher Z is in front in 2D.</summary>
	public Vector3 Translation;
	/// <summary>The rotation, about the entity's own origin.</summary>
	public Quaternion Rotation;
	/// <summary>The scale along the entity's own axes. A negative one mirrors.</summary>
	public Vector3 Scale;

	/// <summary>No translation, no rotation, scale 1. <c>default(Transform)</c> has scale 0 instead.</summary>
	public Transform()
	{
		Rotation = Quaternion.Identity;
		Scale = Vector3.One;
	}

	/// <summary>A translation in the plane Z = 0, without rotation or scaling.</summary>
	public static Transform FromXY(float x, float y) => FromXYZ(x, y, 0);

	/// <summary>A translation, without rotation or scaling.</summary>
	public static Transform FromXYZ(float x, float y, float z) => new() { Translation = new Vector3(x, y, z) };

	/// <summary>The direction of its -Z: where a camera or a light looks.</summary>
	public readonly Vector3 Forward => Vector3.Transform(-Vector3.UnitZ, Rotation);

	/// <summary>The direction of its +X.</summary>
	public readonly Vector3 Right => Vector3.Transform(Vector3.UnitX, Rotation);

	/// <summary>The direction of its +Y.</summary>
	public readonly Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);

	/// <summary>The same place and scale, turned as <see cref="LookAt"/> does.</summary>
	public readonly Transform LookingAt(Vector3 target, Vector3 up)
	{
		var turned = this;
		turned.LookAt(target, up);
		return turned;
	}

	/// <summary>
	/// Turns <see cref="Forward"/> to a point of the space <see cref="Translation"/> is in, with <see cref="Up"/> as
	/// near to <paramref name="up"/> as that allows. Straight along <paramref name="up"/>, any side is up. At the
	/// target itself the rotation stays.
	/// </summary>
	public void LookAt(Vector3 target, Vector3 up)
	{
		var back = Translation - target;
		if (!float.IsNormal(back.LengthSquared()))
			return;
		back = Vector3.Normalize(back);
		up = float.IsNormal(up.LengthSquared()) ? Vector3.Normalize(up) : Vector3.UnitY;

		var right = Vector3.Cross(up, back);
		// Nearly along it, what is left is mostly a rounding error.
		if (right.LengthSquared() < 1e-6f)
			right = AnyPerpendicular(up);
		right = Vector3.Normalize(right - back * Vector3.Dot(right, back));
		up = Vector3.Cross(back, right);
		Rotation = Quaternion.CreateFromRotationMatrix(new(
			right.X, right.Y, right.Z, 0,
			up.X, up.Y, up.Z, 0,
			back.X, back.Y, back.Z, 0,
			0, 0, 0, 1));
	}

	// The one Bevy takes (glam's any_orthonormal_vector), for a vector of length 1.
	private static Vector3 AnyPerpendicular(Vector3 v)
	{
		var sign = MathF.CopySign(1, v.Z);
		var a = -1 / (sign + v.Z);
		return new(v.X * v.Y * a, sign + v.Y * v.Y * a, -v.Y);
	}

	/// <summary>Scales, then rotates, then translates a row vector (<c>Vector3.Transform(v, matrix)</c>).</summary>
	public readonly Matrix4x4 ToMatrix()
	{
		var matrix = Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation);
		matrix.Translation = Translation;
		return matrix;
	}
}

/// <summary>
/// Where an entity is in the world: written for every <see cref="Transform"/>, every frame, by
/// <see cref="TransformPlugin"/>. Read-only for everyone else. <c>Changed&lt;GlobalTransform&gt;</c> does
/// not see those writes.
/// </summary>
public struct GlobalTransform
{
	/// <summary>From the entity's space to the world, for row vectors.</summary>
	public Matrix4x4 Value;

	/// <summary>The identity.</summary>
	public GlobalTransform() => Value = Matrix4x4.Identity;

	/// <summary>The position in the world.</summary>
	public readonly Vector3 Translation => Value.Translation;
}

/// <summary>The sets of <see cref="TransformPlugin"/>.</summary>
public static class TransformSystems
{
	/// <summary>
	/// Computes every <see cref="GlobalTransform"/>, in <see cref="Stage.PostUpdate"/>. Order what moves an
	/// entity in that stage before it, and what reads where it ended up after it.
	/// </summary>
	public static readonly SystemSet Propagate = new("transform:propagate");
}

/// <summary>
/// Computes the <see cref="GlobalTransform"/> of every entity with a <see cref="Transform"/> from its
/// parents', each frame. A child of an entity without a transform is placed in the world, as if it had no
/// parent. Install it before the first entity with a <see cref="Transform"/> is spawned.
/// </summary>
public struct TransformPlugin : IPlugin
{
	public void Build(App app)
	{
		app.RequireComponent<Transform, GlobalTransform>(() => new GlobalTransform());
		app.AddSystem((
			QueryWriting<GlobalTransform, Data<Transform, GlobalTransform, Parent, Children>, Filter<Optional<Parent>, Optional<Children>>> transforms,
			Query<View<Transform, GlobalTransform>> placed,
			Local<Stack<(Children, Matrix4x4)>> pending) => Propagate(transforms.Query, placed, pending.Value))
			.InStage(Stage.PostUpdate).InSet(TransformSystems.Propagate).Build();
	}

	// Every transform every frame: a write through .Ref leaves no tick to skip the others by.
	private static void Propagate(
		Query<Data<Transform, GlobalTransform, Parent, Children>, Filter<Optional<Parent>, Optional<Children>>> transforms,
		Query<View<Transform, GlobalTransform>> placed,
		Stack<(Children Children, Matrix4x4 World)> pending)
	{
		foreach (var (transform, global, parent, children) in transforms)
		{
			if (parent.IsValid() && placed.Contains(parent.Ref.Id))
				continue; // reached from its root

			var world = global.Ref.Value = transform.Ref.ToMatrix();
			if (children.IsValid())
				pending.Push((children.Ref, world));

			while (pending.TryPop(out var node))
			{
				foreach (var child in node.Children)
				{
					// Not TryGet: its row and filter took four fifths of the time. Columns are numbered as in Data.
					var row = transforms.Inner.Iter(child);
					if (!row.Next())
						continue;
					var local = row.GetColumn<Transform>(0).Value.Ref.ToMatrix();
					var childWorld = row.GetColumn<GlobalTransform>(1).Value.Ref.Value = local * node.World;
					var grandchildren = row.GetColumn<Children>(3).Value;
					if (grandchildren.IsValid())
						pending.Push((grandchildren.Ref, childWorld));
				}
			}
		}
	}
}
