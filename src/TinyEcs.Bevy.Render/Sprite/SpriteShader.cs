namespace TinyEcs.Bevy.Render;

/// <summary>Draws one <see cref="SpriteInstance"/> as two triangles.</summary>
internal static class SpriteShader
{
	/// <summary>For <see cref="SpriteAlphaMode.Opaque"/>, and for <see cref="SpriteAlphaMode.Mask"/>.</summary>
	public const string Opaque = "OPAQUE", Mask = "MASK";

	// The uv is taken inside the sprite where it covers a pixel in part (centroid): the middle of the pixel may lie
	// over the next tile of an atlas.
	public const string Source = """
		#import tinyecs::view
		struct Varyings {
			@builtin(position) position: vec4f,
			@location(0) @interpolate(perspective, centroid) uv: vec2f,
			@location(1) @interpolate(flat) color: vec4f,
			@location(2) @interpolate(flat) threshold: f32,
		}

		fn linear_from_srgb(c: vec3f) -> vec3f {
			return select(pow((max(c, vec3f(0)) + 0.055) / 1.055, vec3f(2.4)), c / 12.92, c <= vec3f(0.04045));
		}

		@vertex fn vertex(
			@builtin(vertex_index) i: u32,
			@location(0) axes: vec4f,
			@location(1) origin_threshold: vec4f,
			@location(2) uv: vec4f,
			@location(3) color: vec4f,
		) -> Varyings {
			var corners = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1));
			let corner = corners[i];
			let position = origin_threshold.xy + axes.xy * corner.x + axes.zw * corner.y;
			return Varyings(
				view.clip_from_world * vec4f(position, origin_threshold.z, 1),
				mix(uv.xy, uv.zw, vec2f(corner.x, 1 - corner.y)),
				vec4f(linear_from_srgb(color.rgb), color.a),
				origin_threshold.w,
			);
		}

		@group(1) @binding(0) var image: texture_2d<f32>;
		@group(1) @binding(1) var image_sampler: sampler;

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let color = in.color * textureSample(image, image_sampler, in.uv);
		#ifdef OPAQUE
			return vec4f(color.rgb, 1);
		#else
		#ifdef MASK
			if (color.a < in.threshold) {
				discard;
			}
			return vec4f(color.rgb, 1);
		#else
			return vec4f(color.rgb * color.a, color.a);
		#endif
		#endif
		}
		""";
}
