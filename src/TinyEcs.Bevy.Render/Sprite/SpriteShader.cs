namespace TinyEcs.Bevy.Render;

/// <summary>Draws one <see cref="SpriteInstance"/> as two triangles.</summary>
internal static class SpriteShader
{
	/// <summary>For <see cref="SpriteAlphaMode.Opaque"/>, and for <see cref="SpriteAlphaMode.Mask"/>.</summary>
	public const string Opaque = "OPAQUE", Mask = "MASK";

	// `place` counts tiles from the corner the picture starts at: 0 to 1 on an axis that does not repeat. It is taken
	// inside the sprite where that covers a pixel in part (centroid): the middle of the pixel may lie over the next
	// tile of an atlas.
	public const string Source = """
		#import tinyecs::view
		// SpriteFlags
		const SMOOTH = 1u;
		const PREMULTIPLIED = 2u;
		const GOES_ON = vec4u(4, 8, 16, 32); // left, top, right, bottom
		const UI = 64u;
		struct Varyings {
			@builtin(position) position: vec4f,
			@location(0) @interpolate(perspective, centroid) place: vec2f,
			@location(1) @interpolate(flat) color: vec4f,
			@location(2) @interpolate(flat) threshold: f32,
			@location(3) @interpolate(flat) source: vec4f, // where it starts in the image, and its size
			@location(4) @interpolate(flat) tiles: vec2f,
			@location(5) @interpolate(flat) flags: u32,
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
			@location(4) tiles: vec2f,
			@location(5) flags: u32,
		) -> Varyings {
			var corners = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1));
			let corner = corners[i];
			let across = vec2f(corner.x, 1 - corner.y);
			let start = min(uv.xy, uv.zw);
			let position = origin_threshold.xy + axes.xy * corner.x + axes.zw * corner.y;
			return Varyings(
				view.clip_from_world * vec4f(position, origin_threshold.z, 1),
				select(across, 1 - across, uv.zw < uv.xy) * select(tiles, vec2f(1), tiles == vec2f(0)),
				vec4f(linear_from_srgb(color.rgb), color.a),
				origin_threshold.w,
				vec4f(start, max(uv.xy, uv.zw) - start),
				tiles,
				flags,
			);
		}

		@group(1) @binding(0) var image: texture_2d<f32>;
		@group(1) @binding(1) var image_sampler: sampler;

		fn texel(at: vec2f) -> vec4f {
			return textureSampleLevel(image, image_sampler, at, 0);
		}

		fn sample_sprite(in: Varyings) -> vec4f {
			let start = in.source.xy;
			let tiles = in.tiles;
			if (all(tiles == vec2f(0))) {
				return texel(start + in.place * in.source.zw);
			}

			let repeats = tiles != vec2f(0);
			let last = max(ceil(tiles) - 1, vec2f(0));
			let tile = clamp(floor(in.place), vec2f(0), last);

			// In texels of a tile. The sampler must not reach over its edge: a smooth one reaches half a texel, and
			// the other must not be rounded over it.
			let pixels = vec2f(textureDimensions(image));
			let size = in.source.zw * pixels;
			let smooth_tiles = (in.flags & SMOOTH) != 0;
			let edge = min(vec2f(select(1.0 / 256.0, 0.5, smooth_tiles)), size / 2);
			let at = (in.place - tile) * size;
			// But for the ends where another part of a sliced sprite goes on with the picture.
			let goes_on = (vec4u(in.flags) & GOES_ON) != vec4u(0);
			let from_edge = select(edge, vec2f(0), goes_on.xy & (tile == vec2f(0)));
			let to_edge = size - select(edge, vec2f(0), goes_on.zw & (tile == last));
			let near = select(at, clamp(at, from_edge, to_edge), repeats);
			if (!smooth_tiles) {
				return texel(start + near / pixels);
			}

			// What it would have reached is the other end of the tile, where another one follows.
			let before = repeats & (at < edge) & (tile > vec2f(0));
			let after = repeats & (at > size - edge) & (tile < last);
			let far = select(select(near, edge, after), size - edge, before);
			let reach = select(vec2f(0), edge - at, before) + select(vec2f(0), at - (size - edge), after);
			let blend = clamp(reach / (2 * edge), vec2f(0), vec2f(0.5));
			if (all(blend == vec2f(0))) {
				return texel(start + near / pixels);
			}
			return mix(
				mix(texel(start + near / pixels), texel(start + vec2f(far.x, near.y) / pixels), blend.x),
				mix(texel(start + vec2f(near.x, far.y) / pixels), texel(start + far / pixels), blend.x),
				blend.y);
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			var shown = sample_sprite(in);
			if ((in.flags & PREMULTIPLIED) != 0) {
				shown = vec4f(shown.rgb / max(shown.a, 1e-4), shown.a);
				if ((in.flags & UI) != 0) {
					shown = vec4f(linear_from_srgb(shown.rgb), shown.a);
				}
			}
			let color = in.color * shown;
		#ifdef OPAQUE
			return vec4f(color.rgb, 1);
		#else
		#ifdef MASK
			if (color.a < in.threshold) {
				discard;
			}
			return vec4f(color.rgb, 1);
		#else
			// A texture of floats does not cut alpha off at 1.
			return vec4f(color.rgb * color.a, saturate(color.a));
		#endif
		#endif
		}
		""";
}
