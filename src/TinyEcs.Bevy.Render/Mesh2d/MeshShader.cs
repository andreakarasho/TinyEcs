namespace TinyEcs.Bevy.Render;

internal static class MeshShader
{
	/// <summary>For <see cref="AlphaMode2d.Opaque"/>, and for <see cref="AlphaMode2d.Mask"/>.</summary>
	public const string Opaque = "OPAQUE", Mask = "MASK";

	/// <summary><c>tinyecs::mesh2d</c>: what the shaders of every material import.</summary>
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
		}

		struct VertexOutput {
			@builtin(position) position: vec4f,
			@location(0) world_position: vec4f,
			@location(1) uv: vec2f,
			@location(2) color: vec4f,
		}

		fn mesh2d_vertex(in: VertexInput) -> VertexOutput {
			let world = vec4f(mat3x3f(in.x_axis, in.y_axis, in.z_axis) * in.position + in.origin, 1);
			return VertexOutput(view.clip_from_world * world, world, in.uv, in.color);
		}

		@group(1) @binding(0) var<uniform> alpha_threshold: f32;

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
			// A texture of floats does not cut alpha off at 1.
			return vec4f(color.rgb, saturate(color.a));
		#endif
		#endif
		}
		""";

	/// <summary>For materials that bring no vertex shader.</summary>
	public const string Vertex = """
		#import tinyecs::mesh2d
		@vertex fn vertex(in: VertexInput) -> VertexOutput {
			return mesh2d_vertex(in);
		}
		""";

	/// <summary>Of <see cref="ColorMaterial"/>.</summary>
	public const string Color = """
		#import tinyecs::mesh2d
		@group(2) @binding(0) var<uniform> color: vec4f;
		@group(2) @binding(1) var image: texture_2d<f32>;
		@group(2) @binding(2) var image_sampler: sampler;

		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			return apply_alpha_mode(color * in.color * textureSample(image, image_sampler, in.uv));
		}
		""";
}
