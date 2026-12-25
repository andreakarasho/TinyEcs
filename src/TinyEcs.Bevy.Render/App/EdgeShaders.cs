namespace TinyEcs.Bevy.Render;

/// <summary><c>tinyecs::contrast_adaptive_sharpening</c>: the last step of AMD's FSR 1 (MIT), by way of Bevy 0.20. Its vertex shader is that of <see cref="Blitter"/>.</summary>
internal static class SharpeningShader
{
	public const string Source = """
		struct Sharpening { strength: f32 }
		@group(0) @binding(0) var picture: texture_2d<f32>;
		@group(0) @binding(1) var<uniform> sharpening: Sharpening;

		fn color_at(pixel: vec2i) -> vec3f {
			return textureLoad(picture, clamp(pixel, vec2i(0), vec2i(textureDimensions(picture)) - 1), 0).rgb;
		}

		fn most_of(color: vec3f) -> f32 {
			return max(color.r, max(color.g, color.b));
		}

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let pixel = vec2i(uv * vec2f(textureDimensions(picture)));
			let middle = textureLoad(picture, pixel, 0);
			let up = color_at(pixel + vec2i(0, -1));
			let left = color_at(pixel + vec2i(-1, 0));
			let right = color_at(pixel + vec2i(1, 0));
			let down = color_at(pixel + vec2i(0, 1));
			let least = min(min(up, left), min(right, down));
			let most = max(max(up, left), max(right, down));
			// As much as goes without a colour below 0. Above 1 it is cut off: the limit is 10, as in Bevy.
			let to_black = least / max(4 * most, vec3f(1e-5));
			let to_white = (10 - most) / (4 * least - 40);
			var share = clamp(most_of(max(-to_black, to_white)), -0.1875, 0.0) * sharpening.strength;
		#ifdef DENOISE
			let weights = vec3f(0.5, 1, 0.5);
			let around = vec4f(dot(up, weights), dot(left, weights), dot(right, weights), dot(down, weights));
			let here = dot(middle.rgb, weights);
			let highest = max(max(around.x, around.y), max(max(around.z, around.w), here));
			let lowest = min(min(around.x, around.y), min(min(around.z, around.w), here));
			share *= 1 - 0.5 * saturate(abs(dot(around, vec4f(0.25)) - here) / max(highest - lowest, 1e-5));
		#endif
			return vec4f((share * (up + left + right + down) + middle.rgb) / (4 * share + 1), middle.a);
		}
		""";
}

/// <summary>
/// <c>tinyecs::smaa</c>: SMAA 1x by Jorge Jimenez and others (MIT), by way of Bevy 0.20, in three passes: <c>EDGES</c>, <c>WEIGHTS</c>, and one that blends. What those look up in two images is computed here
/// for the pixels at edges. Its vertex shader is that of <see cref="Blitter"/>.
/// </summary>
internal static class SmaaShader
{
	public const string Source = """
		#ifdef LOW
		const threshold = 0.15;
		const steps = 8;
		#endif
		#ifdef MEDIUM
		const threshold = 0.1;
		const steps = 16;
		#endif
		#ifdef HIGH
		const threshold = 0.1;
		const steps = 32;
		const diagonal_steps = 8;
		#endif
		#ifdef ULTRA
		const threshold = 0.05;
		const steps = 64;
		const diagonal_steps = 16;
		#endif

		@group(0) @binding(0) var picture: texture_2d<f32>;
		@group(0) @binding(1) var bilinear: sampler;

		#ifdef EDGES
		// Brightness about as the eye sees it, and the alpha: black in front of nothing has an edge too.
		fn look_at(pixel: vec2i) -> vec2f {
			let color = textureLoad(picture, clamp(pixel, vec2i(0), vec2i(textureDimensions(picture)) - 1), 0);
			return vec2f(sqrt(dot(color.rgb, vec3f(0.2126, 0.7152, 0.0722))), color.a);
		}

		fn step_between(a: vec2f, b: vec2f) -> f32 {
			let difference = abs(a - b);
			return max(difference.x, difference.y);
		}

		// Whether there is an edge to the left of a pixel, and above it.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let pixel = vec2i(uv * vec2f(textureDimensions(picture)));
			let here = look_at(pixel);
			let left = look_at(pixel + vec2i(-1, 0));
			let up = look_at(pixel + vec2i(0, -1));
			let steps = vec2f(step_between(here, left), step_between(here, up));
			if (all(steps < vec2f(threshold))) {
				return vec4f(0);
			}
			// Not where one beside it is more than twice as strong.
			let after = max(step_between(here, look_at(pixel + vec2i(1, 0))), step_between(here, look_at(pixel + vec2i(0, 1))));
			let before = max(step_between(left, look_at(pixel + vec2i(-2, 0))), step_between(up, look_at(pixel + vec2i(0, -2))));
			let most = max(max(steps.x, steps.y), max(after, before));
			return vec4f(select(vec2f(0), vec2f(1), (steps >= vec2f(threshold)) & (2 * steps >= vec2f(most))), 0, 0);
		}
		#else
		#ifdef WEIGHTS
		// Here the picture is that of the edges. There are none beyond it.
		fn edges_at(pixel: vec2i) -> vec2f {
			if (any(pixel < vec2i(0)) || any(pixel >= vec2i(textureDimensions(picture)))) {
				return vec2f(0);
			}
			return textureLoad(picture, pixel, 0).rg;
		}

		// Of a line from half a pixel beside an edge at its one end, to the edge in its middle: the area between the two within one pixel.
		fn area_of(distance: f32, length: f32) -> f32 {
			let begin = min(distance, length / 2);
			let end = min(distance + 1, length / 2);
			return 0.5 * (end - begin) * (1 - (end + begin) / length);
		}

		// Which way the line leaves an edge at its end: 1 to the side before it, which is up or left, -1 to that of the pixel, and 0 for neither.
		fn way_of(before: f32, own: f32) -> f32 {
			return before - own;
		}

		// How much a pixel takes from the one before an edge, and that one from it. The edge is at the left of the pixel, or above it; the line goes along it, and across is the way from the one before.
		fn weights_along(pixel: vec2i, along: vec2i, across: vec2i, is_edge: vec2f, is_crossing: vec2f) -> vec2f {
			var ends = vec2i(0);
			// At each end, the one before and the pixel's own.
			var first = vec2f(0);
			var last = vec2f(0);
			for (; ends.x <= steps; ends.x++) {
				let at = pixel - along * ends.x;
				first = vec2f(dot(edges_at(at - across), is_crossing), dot(edges_at(at), is_crossing));
				if (any(first > vec2f(0)) || dot(edges_at(at - along), is_edge) == 0) {
					break;
				}
			}
			for (; ends.y <= steps; ends.y++) {
				let next = pixel + along * (ends.y + 1);
				last = vec2f(dot(edges_at(next - across), is_crossing), dot(edges_at(next), is_crossing));
				if (any(last > vec2f(0)) || dot(edges_at(next), is_edge) == 0) {
					break;
				}
			}
			var ways = vec2f(way_of(first.x, first.y), way_of(last.x, last.y));
			// An end that goes both ways goes on as the other one came.
			if (first.x * first.y > 0) {
				ways.x = -ways.y;
			}
			if (last.x * last.y > 0) {
				ways.y = -ways.x;
			}
			let distances = vec2f(ends);
			let length = distances.x + distances.y + 1;
			var areas = vec2f(area_of(distances.x, length), area_of(distances.y, length));
			if (ways.x * ways.y > 0) {
				// Both ends at one side, as of a small box: rounder while it is short.
				areas = mix(sqrt(2 * areas) * 0.5, areas, saturate(length / 32));
			}
			let signed = areas * ways;
			var weights = vec2f(dot(max(-signed, vec2f(0)), vec2f(1)), dot(max(signed, vec2f(0)), vec2f(1)));
		#ifdef HIGH_OR_MORE
			// Where the crossing goes on it is a corner, which stays.
			let is_near = select(vec2f(0), vec2f(1), distances <= distances.yx);
			let rounding = 0.75 * is_near / (is_near.x + is_near.y);
			let start = pixel - along * ends.x;
			let end = pixel + along * (ends.y + 1);
			weights.x *= saturate(1 - rounding.x * dot(edges_at(start + across), is_crossing) - rounding.y * dot(edges_at(end + across), is_crossing));
			weights.y *= saturate(1 - rounding.x * dot(edges_at(start - 2 * across), is_crossing) - rounding.y * dot(edges_at(end - 2 * across), is_crossing));
		#endif
			return weights;
		}

		#ifdef HIGH_OR_MORE
		// How much of a pixel is below a line. Up is up here.
		fn below(from_point: vec2f, to_point: vec2f, corner: vec2f) -> f32 {
			var sum = 0.0;
			for (var i = 0.125; i < 1; i += 0.25) {
				let height = from_point.y + (to_point.y - from_point.y) * (corner.x + i - from_point.x) / (to_point.x - from_point.x);
				sum += saturate(height - corner.y);
			}
			return sum / 4;
		}

		// Of a stair of steps of one pixel: the two pixels at each edge get the mean of the lines that go with its ends. An end has 2 for the crossing that goes on along the edges, and 1 for the other.
		fn diagonal_area(distances: vec2f, ends: vec2f) -> vec2f {
			let flat = ends >= vec2f(2);
			let steep = (ends % 2) > vec2f(0);
			var starts = array<vec2f, 2>(vec2f(1, 1), vec2f(1, 0));
			var stops = array<vec2f, 2>(vec2f(1, 1), vec2f(1, 0));
			if (flat.x != steep.x) {
				starts[0] = select(vec2f(1, 0), vec2f(1, 1), flat.x);
				starts[1] = starts[0];
			}
			if (flat.y != steep.y) {
				stops[0] = select(vec2f(1, 1), vec2f(1, 0), flat.y);
				stops[1] = stops[0];
			}
			let length = distances.x + distances.y + 1;
			var area = vec2f(0);
			for (var i = 0; i < 2; i++) {
				let end = stops[i] + length;
				area += vec2f(1 - below(starts[i], end, vec2f(1, 0) + distances.x), below(starts[i], end, vec2f(1, 1) + distances.x));
			}
			return area / 2;
		}

		// How far a stair goes, and whether it ended there.
		fn diagonal_search(pixel: vec2i, way: vec2i, shift: vec2i) -> vec3f {
			var at = pixel;
			var distance = -1;
			var edges = vec2f(1);
			for (; distance < diagonal_steps - 1 && all(edges > vec2f(0)); distance++) {
				at += way;
				edges = vec2f(edges_at(at + shift).r, edges_at(at).g);
			}
			return vec3f(f32(distance), edges);
		}

		// As weights_along, for an edge above the pixel that belongs to a stair.
		fn weights_of_diagonal(pixel: vec2i, edges: vec2f) -> vec2f {
			var weights = vec2f(0);
			// From the lower left to the upper right.
			var first = vec3f(0);
			if (edges.r > 0) {
				first = diagonal_search(pixel, vec2i(-1, 1), vec2i(0));
				first.x += first.z;
			}
			var last = diagonal_search(pixel, vec2i(1, -1), vec2i(0));
			if (first.x + last.x > 2) {
				let low = pixel + vec2i(-i32(first.x) - 1, i32(first.x));
				let high = pixel + vec2i(i32(last.x) + 1, -i32(last.x));
				var ends = vec2f(2 * edges_at(low).g + edges_at(low + vec2i(1, 0)).r, 2 * edges_at(high).g + edges_at(high + vec2i(0, -1)).r);
				// One that was not reached is none.
				ends = select(ends, vec2f(0), vec2<bool>(all(first.yz > vec2f(0)), all(last.yz > vec2f(0))));
				weights += diagonal_area(vec2f(first.x, last.x), ends);
			}
			// From the upper left to the lower right.
			first = diagonal_search(pixel, vec2i(-1, -1), vec2i(1, 0));
			last = vec3f(0);
			if (edges_at(pixel + vec2i(1, 0)).r > 0) {
				last = diagonal_search(pixel, vec2i(1, 1), vec2i(1, 0));
				last.x += last.z;
			}
			if (first.x + last.x > 2) {
				let high = pixel - i32(first.x);
				let low = pixel + i32(last.x);
				var ends = vec2f(2 * edges_at(high + vec2i(-1, 0)).g + edges_at(high + vec2i(0, -1)).r, 2 * edges_at(low + vec2i(1, 0)).g + edges_at(low + vec2i(1, 0)).r);
				ends = select(ends, vec2f(0), vec2<bool>(all(first.yz > vec2f(0)), all(last.yz > vec2f(0))));
				weights += diagonal_area(vec2f(first.x, last.x), ends).yx;
			}
			return weights;
		}
		#endif

		// What a pixel takes from above, what the one above takes from it, and the same for the left.
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let pixel = vec2i(uv * vec2f(textureDimensions(picture)));
			let edges = edges_at(pixel);
			var weights = vec4f(0);
			if (edges.g > 0) {
		#ifdef HIGH_OR_MORE
				let of_diagonal = weights_of_diagonal(pixel, edges);
				if (any(of_diagonal > vec2f(0))) {
					return vec4f(of_diagonal, 0, 0);
				}
		#endif
				weights = vec4f(weights_along(pixel, vec2i(1, 0), vec2i(0, 1), vec2f(0, 1), vec2f(1, 0)), 0, 0);
			}
			if (edges.r > 0) {
				weights = vec4f(weights.xy, weights_along(pixel, vec2i(0, 1), vec2i(1, 0), vec2f(1, 0), vec2f(0, 1)));
			}
			return weights;
		}
		#else
		@group(0) @binding(2) var weights: texture_2d<f32>;

		fn weights_at(pixel: vec2i) -> vec4f {
			if (any(pixel >= vec2i(textureDimensions(weights)))) {
				return vec4f(0);
			}
			return textureLoad(weights, pixel, 0);
		}

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let size = vec2f(textureDimensions(picture));
			let pixel = vec2i(uv * size);
			let own = weights_at(pixel);
			// From the right and the left, and from below and above.
			let sideways = vec2f(weights_at(pixel + vec2i(1, 0)).a, own.b);
			let upright = vec2f(weights_at(pixel + vec2i(0, 1)).g, own.r);
			if (all(sideways + upright < vec2f(1e-5))) {
				return textureLoad(picture, pixel, 0);
			}
			let is_sideways = max(sideways.x, sideways.y) > max(upright.x, upright.y);
			let by = select(upright, sideways, is_sideways);
			let way = select(vec2f(0, 1), vec2f(1, 0), is_sideways) / size;
			return (textureSampleLevel(picture, bilinear, uv + way * by.x, 0) * by.x + textureSampleLevel(picture, bilinear, uv - way * by.y, 0) * by.y) / (by.x + by.y);
		}
		#endif
		#endif
		""";
}
