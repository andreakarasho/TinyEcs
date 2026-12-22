using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Resource of the render app: the shaders for materials that bring none.</summary>
internal sealed class Mesh3dShaders
{
	public Handle<Shader> Vertex;
}

internal static class Mesh3dShader
{
	/// <summary><c>tinyecs::mesh3d</c>: what the shaders of every material import. Of the bind groups it uses 0 and 1 alone.</summary>
	public const string Import = """
		#import tinyecs::view
		struct VertexInput {
			@location(0) position: vec3f,
			@location(1) uv: vec2f,
			@location(2) color: vec4f,
			// Where the mesh is in the world: its axes and its origin.
			@location(3) x_axis: vec3f,
			@location(4) y_axis: vec3f,
			@location(5) z_axis: vec3f,
			@location(6) origin: vec3f,
			@location(7) normal: vec3f,
			@location(8) tangent: vec4f,
		}

		struct VertexOutput {
			@builtin(position) position: vec4f,
			@location(0) world_position: vec4f,
			@location(1) world_normal: vec3f,
			@location(2) uv: vec2f,
			@location(3) world_tangent: vec4f,
			@location(4) color: vec4f,
		}

		// Zero stays zero: not a number would spoil every triangle at the vertex.
		fn normalize_or_zero(v: vec3f) -> vec3f {
			return select(v, normalize(v), dot(v, v) > 0);
		}

		fn mesh3d_vertex(in: VertexInput) -> VertexOutput {
			let axes = mat3x3f(in.x_axis, in.y_axis, in.z_axis);
			let world = vec4f(axes * in.position + in.origin, 1);
			// What the inverse, transposed, would give, times the determinant: also for a flat one, which has no inverse.
			let normals = mat3x3f(cross(in.y_axis, in.z_axis), cross(in.z_axis, in.x_axis), cross(in.x_axis, in.y_axis));
			let side = select(1.0, -1.0, dot(normals[2], in.z_axis) < 0);
			return VertexOutput(view.clip_from_world * world, world, normalize_or_zero(normals * in.normal) * side, in.uv,
				vec4f(normalize_or_zero(axes * in.tangent.xyz), in.tangent.w * side), in.color);
		}

		@group(1) @binding(0) var<uniform> alpha_threshold: f32;

		// Of a linear colour, the result multiplied by its alpha.
		fn apply_alpha_mode(color: vec4f) -> vec4f {
		#ifdef OPAQUE
			return vec4f(color.rgb, 1);
		#else
		#ifdef MASK
			if (color.a < alpha_threshold) {
				discard;
			}
			return vec4f(color.rgb, 1);
		#else
		#ifdef PREMULTIPLIED
			return color;
		#else
		#ifdef ADD
			return vec4f(color.rgb * color.a, 0);
		#else
			return vec4f(color.rgb * color.a, color.a);
		#endif
		#endif
		#endif
		#endif
		}
		""";

	/// <summary>For materials that bring no vertex shader.</summary>
	public const string Vertex = """
		#import tinyecs::mesh3d
		@vertex fn vertex(in: VertexInput) -> VertexOutput {
			return mesh3d_vertex(in);
		}
		""";

	/// <summary>Of <see cref="StandardMaterial"/>.</summary>
	public const string Standard = """
		#import tinyecs::mesh3d
		struct StandardMaterial {
			base_color: vec4f,
			uv_transform: mat3x2f,
		}
		@group(2) @binding(0) var<uniform> material: StandardMaterial;
		@group(2) @binding(1) var base_color_texture: texture_2d<f32>;
		@group(2) @binding(2) var base_color_sampler: sampler;

		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			let uv = material.uv_transform * vec3f(in.uv, 1);
			return apply_alpha_mode(material.base_color * in.color * textureSample(base_color_texture, base_color_sampler, uv));
		}
		""";
}
