namespace TinyEcs.Bevy.Render;

/// <summary>Draws a <see cref="TilemapChunk"/> as two triangles: each pixel finds its tile, so there are no edges between tiles that could leave a gap.</summary>
internal static class TilemapShader
{
	/// <summary>For <see cref="AlphaMode2d.Opaque"/>, and for <see cref="AlphaMode2d.Mask"/>.</summary>
	public const string Opaque = "OPAQUE", Mask = "MASK";

	public const string Source = """
		#import tinyecs::view
		struct Varyings {
			@builtin(position) position: vec4f,
			@location(0) place: vec2f, // in tiles, from the bottom left
			@location(1) @interpolate(flat) size: vec2u,
			@location(2) @interpolate(flat) first: u32,
			@location(3) @interpolate(flat) threshold: f32,
			@location(4) @interpolate(flat) layers: u32,
		}

		@vertex fn vertex(
			@builtin(vertex_index) i: u32,
			@location(0) axes: vec4f,
			@location(1) origin_threshold: vec4f,
			@location(2) columns: u32,
			@location(3) rows: u32,
			@location(4) first: u32,
			@location(5) layers: u32, // on DX12 textureNumLayers returns the number of mipmaps
		) -> Varyings {
			var corners = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1));
			let corner = corners[i];
			let position = origin_threshold.xy + axes.xy * corner.x + axes.zw * corner.y;
			let size = vec2u(columns, rows);
			return Varyings(view.clip_from_world * vec4f(position, origin_threshold.z, 1), corner * vec2f(size), size, first, origin_threshold.w, layers);
		}

		// TileData: the index and red and green; blue, alpha, the orientation and whether it is visible.
		@group(1) @binding(0) var<storage, read> tiles: array<vec2u>;
		@group(2) @binding(0) var tileset: texture_2d_array<f32>;
		@group(2) @binding(1) var tileset_sampler: sampler;

		fn linear_from_srgb(c: vec3f) -> vec3f {
			return select(pow((c + 0.055) / 1.055, vec3f(2.4)), c / 12.92, c <= vec3f(0.04045));
		}

		// TileOrientationExtensions.Turned
		fn turned(at: vec2f, orientation: u32) -> vec2f {
			let mirrored = select(at, -at, vec2<bool>((orientation & 4u) != 0, (orientation & 2u) != 0));
			return select(mirrored, mirrored.yx, (orientation & 1u) != 0);
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			// Of the whole chunk: that of the place in a tile jumps from a tile to the next, where a line of the smallest mipmap would show.
			let down = vec2f(in.place.x, -in.place.y);
			let across = dpdx(down);
			let along = dpdy(down);

			// The middle of a pixel that is covered in part may lie outside of the chunk.
			let column_row = min(vec2u(max(in.place, vec2f(0))), in.size - 1);
			let tile = tiles[in.first + column_row.y * in.size.x + column_row.x];
			let index = tile.x & 0xffff;
			if (tile.y >> 24 == 0 || index >= in.layers) {
				discard;
			}
			let orientation = (tile.y >> 16) & 0xff;
			let from_middle = clamp(in.place - vec2f(column_row) - 0.5, vec2f(-0.5), vec2f(0.5));
			let at = 0.5 + turned(vec2f(from_middle.x, -from_middle.y), orientation);
			let shown = textureSampleGrad(tileset, tileset_sampler, at, index, turned(across, orientation), turned(along, orientation));

			let tint = vec4f(vec4u(tile.x >> 16, tile.x >> 24, tile.y, tile.y >> 8) & vec4u(0xff)) / 255;
			let color = vec4f(linear_from_srgb(tint.rgb), tint.a) * shown;
		#ifdef MASK
			if (color.a < in.threshold) {
				discard;
			}
			return vec4f(color.rgb, 1);
		#else
		#ifdef OPAQUE
			if (color.a < 0.001) {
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
