using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>As <see cref="LitScene"/>, with bars that joints bend, and pictures to compare.</summary>
public abstract class BentScene : LitScene
{
	protected static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

	/// <summary>Where no edge of a bar goes through the middle of a pixel.</summary>
	protected static Transform Root(float x = 0.13f, float z = 0.07f, float turn = 25) => new() { Translation = new(x, -0.97f, z), Rotation = About(Vector3.UnitY, turn) };

	/// <summary>The bar of <see cref="SkinScene"/> with all that a vertex can have.</summary>
	protected static Mesh Bar()
	{
		var bar = SkinScene.Bar();
		bar.Uvs = [.. bar.Positions.Select(position => new Vector2(position.X * 2 + 0.5f, position.Y / 2))];
		bar.ComputeNormals();
		bar.GenerateTangents();
		return bar;
	}

	protected EntityView Bent<T>(SkinnedMesh skin, Handle<T> material, Handle<Mesh>? mesh = null) where T : struct, IMaterial<T>
		=> World.Entity(Spawn(mesh ?? Meshes.Add(Bar()), material)).Set(skin);

	protected SkinnedMesh Skin(Transform at, float degrees = 0, Vector3? axis = null)
	{
		var skin = SkinScene.Skin(World, at);
		_h.Get<Transform>(skin.Joints[1]).Rotation = About(axis ?? Vector3.UnitZ, degrees);
		return skin;
	}

	protected Matrix4x4[] Worlds(SkinnedMesh skin) => [.. skin.Joints.Select(joint => _h.Get<GlobalTransform>(joint).Value)];

	protected byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	protected static void IsSame(byte[] expected, byte[] got, int steps, string what = "")
	{
		var wrong = Enumerable.Range(0, expected.Length / 4).Where(i => Enumerable.Range(i * 4, 4).Any(at => Math.Abs(expected[at] - got[at]) > steps)).ToArray();
		Assert.True(wrong.Length == 0, $"{what} {wrong.Length} pixels differ: " + string.Join(", ", wrong.Take(9).Select(i =>
			$"({i % 64}, {i / 64}) {string.Join(' ', expected.Skip(i * 4).Take(4))} => {string.Join(' ', got.Skip(i * 4).Take(4))}")));
	}

	protected static int Differing(byte[] a, byte[] b) => Enumerable.Range(0, a.Length / 4).Count(i => !a.AsSpan(i * 4, 4).SequenceEqual(b.AsSpan(i * 4, 4)));

	/// <summary>A plain mesh that has the shape of <see cref="MorphMath"/> and, with a skin, of <see cref="SkinMath"/> after it.</summary>
	protected Mesh Shape(Mesh mesh, ReadOnlySpan<float> weights, SkinnedMesh? skin)
	{
		var moved = MorphMath.Moved(mesh, weights);
		if (skin is not { } bends)
			return moved;
		var shape = SkinMath.Shape(moved, bends, Worlds(bends));
		// The triangles of a mirrored one are turned the other way, which is that of its front.
		if (Worlds(bends)[0].GetDeterminant() < 0)
			shape.Indices = [.. shape.Indices!.Chunk(3).SelectMany(corners => corners.Reverse())];
		return shape;
	}

	protected byte[] PictureOf<T>(Handle<T> material, Transform? at, params Mesh[] shapes) where T : struct, IMaterial<T>
	{
		var plain = shapes.Select(shape => Spawn(Meshes.Add(shape), material, at)).ToArray();
		var picture = Picture();
		foreach (var entity in plain)
			World.Delete(entity);
		return picture;
	}

	/// <summary>Draws a face, then a plain mesh of its shape instead of it, and compares the pictures, which it gives.</summary>
	/// <param name="shown">The weights that it is to show.</param>
	protected byte[] IsDrawnAs<T>(EntityView face, Mesh mesh, float[] shown, Handle<T> material, SkinnedMesh? skin = null, int steps = 2) where T : struct, IMaterial<T>
	{
		var got = Picture();
		face.Set(Visibility.Hidden);
		var nothing = Picture();
		var expected = PictureOf(material, skin is null ? face.Get<Transform>() : null, Shape(mesh, shown, skin));
		face.Set(Visibility.Inherited);
		Assert.InRange(Differing(expected, nothing), 100, 64 * 64);
		IsSame(expected, got, steps, string.Join(' ', shown));
		return got;
	}

	/// <summary>The built-in place, then half a unit higher.</summary>
	internal struct Lifted : IMaterial<Lifted>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var out = mesh3d_vertex(in);
				out.world_position.y += 0.5;
				out.position = view.clip_from_world * out.world_position;
				return out;
			}
			""";

		public const string Fragment = """
			#import tinyecs::mesh3d
			@group(2) @binding(0) var<uniform> color: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return apply_alpha_mode(color * vec4f(in.uv, 1, 1));
			}
			""";
	}

	protected Handle<T> Use<T>(string fragment, string? vertex, T material) where T : struct, IMaterial<T>
	{
		_h.App.AddPlugin(new MaterialPlugin<T>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = $"test::{typeof(T).Name}", Source = fragment }),
			VertexShader = vertex is null ? default : _h.Shaders.Add(new() { ImportName = $"test::{typeof(T).Name}_vertex", Source = vertex }),
		});
		return Materials<T>().Add(material);
	}

	/// <summary>Reads where it was in the last frame, as only a mesh that is not bent can.</summary>
	internal struct Axes : IMaterial<Axes>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var out = mesh3d_vertex(in);
			#ifdef PREPASS
				out.previous_world_position += vec4f(in.previous_origin - in.origin, 0);
			#endif
				return out;
			}
			""";
	}
}
