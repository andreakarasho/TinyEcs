namespace TinyEcs.Bevy.UI.Render;

/// <summary>The WGSL that paints a <see cref="UiQuad"/>.</summary>
internal static class UiQuadShader
{
	public const string CommonName = "tinyecs::ui";

	/// <summary>Imported as <see cref="CommonName"/>: <c>@group(0)</c>, and the shape of a box.</summary>
	public const string Common = """
		struct Quad {
			box: vec4f,
			radii: vec4f,
			color: vec4f,
			right_color: vec4f,
			bottom_color: vec4f,
			left_color: vec4f,
			widths: vec4f,
			gradient: vec4f,
			kind: u32,
			sigma: f32,
			first_stop: u32,
			stop_count: u32,
		}
		struct Stop { color: vec4f, at: f32 }
		@group(0) @binding(0) var<uniform> output_size: vec4f;
		@group(0) @binding(1) var<storage, read> quads: array<Quad>;
		@group(0) @binding(2) var<storage, read> stops: array<Stop>;

		// How far a point is past an elliptic corner, from its distances to the two edges. For a circle it is exact.
		fn past_corner(inward: vec2f, radii: vec2f) -> f32 {
			let q = radii - inward;
			if (min(min(q.x, q.y), min(radii.x, radii.y)) <= 0.0) { return -1e9; }
			let unit = q / radii;
			let l = length(unit);
			return (l - 1.0) * l / length(unit / radii);
		}
		// How much of the pixel around p is in the box. A radius may be larger than half the box.
		fn coverage(p: vec2f, box: vec4f, radii_x: vec4f, radii_y: vec4f) -> f32 {
			let a = p - box.xy;
			let b = box.zw - p;
			var past = -min(min(a.x, a.y), min(b.x, b.y));
			past = max(past, past_corner(a, vec2f(radii_x.x, radii_y.x)));
			past = max(past, past_corner(vec2f(b.x, a.y), vec2f(radii_x.y, radii_y.y)));
			past = max(past, past_corner(b, vec2f(radii_x.z, radii_y.z)));
			past = max(past, past_corner(vec2f(a.x, b.y), vec2f(radii_x.w, radii_y.w)));
			return saturate(0.5 - past);
		}
		""";

	/// <summary>One pipeline for all kinds, so that neighbours in the paint order are one draw.</summary>
	public const string Source = $$"""
		#import {{CommonName}}
		// UiQuadKind
		const BORDER = 1u;
		const LINEAR_GRADIENT = 2u;
		const RADIAL_GRADIENT = 3u;
		const SHADOW = 4u;
		const IMAGE = 5u;
		const GLYPH = 6u;
		const CONIC_GRADIENT = 7u;
		// UiImageFlags
		const REPEAT = 1u;
		const PREMULTIPLIED = 2u;
		const UI = 4u;

		@group(1) @binding(0) var picture: texture_2d<f32>;
		@group(1) @binding(1) var picture_sampler: sampler;

		struct Varyings { @builtin(position) position: vec4f, @location(0) @interpolate(flat) index: u32 }

		@vertex fn vertex(@builtin(vertex_index) i: u32, @builtin(instance_index) index: u32) -> Varyings {
			let quad = quads[index];
			var box = quad.box;
			if (quad.kind == SHADOW) {
				let reach = ceil(3.0 * quad.sigma);
				box += vec4f(-reach, -reach, reach, reach);
			}
			let turn = quad.right_color;
			if (quad.kind == IMAGE && turn.w != 0.0) {
				// What it covers once turned; the fragments outside of it are empty.
				let half = (box.zw - box.xy) * 0.5;
				let from_pivot = box.xy + half - turn.xy;
				let center = turn.xy + vec2f(turn.z * from_pivot.x - turn.w * from_pivot.y, turn.w * from_pivot.x + turn.z * from_pivot.y);
				let reach = vec2f(dot(abs(turn.zw), half), dot(abs(turn.wz), half));
				box = vec4f(center - reach, center + reach);
			}
			let corner = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1))[i];
			// Only what is on the output: a box may be millions of pixels long.
			let p = clamp(mix(box.xy, box.zw, corner), vec2f(0), output_size.xy) / output_size.xy;
			return Varyings(vec4f(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0.0, 1.0), index);
		}

		fn border(p: vec2f, quad: Quad) -> vec4f {
			let box = quad.box;
			let w = quad.widths; // top, right, bottom, left
			let inner = coverage(p, box + vec4f(w.w, w.x, -w.y, -w.z), max(quad.radii - w.wyyw, vec4f(0)), max(quad.radii - w.xxzz, vec4f(0)));
			let ring = saturate(coverage(p, box, quad.radii, quad.radii) - inner);
			// The nearest side, counted in its widths: they meet on the line from the outer to the inner corner.
			let sides = vec4f(p.y - box.y, box.z - p.x, box.w - p.y, p.x - box.x) / max(w, vec4f(1e-6));
			let nearest = min(min(sides.x, sides.y), min(sides.z, sides.w));
			if (sides.x == nearest) { return quad.color * ring; }
			if (sides.y == nearest) { return quad.right_color * ring; }
			if (sides.z == nearest) { return quad.bottom_color * ring; }
			return quad.left_color * ring;
		}

		// Gradient.ColorAt
		fn gradient(at: f32, quad: Quad) -> vec4f {
			var last = stops[quad.first_stop];
			if (at < last.at) { return last.color; }
			for (var i = 1u; i < quad.stop_count; i++) {
				let next = stops[quad.first_stop + i];
				if (at < next.at) { return mix(last.color, next.color, (at - last.at) / max(next.at - last.at, 1e-7)); }
				last = next;
			}
			return last.color;
		}

		fn erf(x: vec2f) -> vec2f {
			let a = abs(x);
			let r = 1.0 + (0.278393 + (0.230389 + (0.000972 + 0.078108 * a) * a) * a) * a;
			let r2 = r * r;
			return sign(x) * (1.0 - 1.0 / (r2 * r2));
		}
		// How far a corner moves the side of the box in, on the row this far from the corner's edge.
		fn inset(row: f32, radius: f32) -> f32 {
			let y = clamp(radius - row, 0.0, radius);
			return radius - sqrt(radius * radius - y * y);
		}
		// The box blurred: along x in closed form, along y as a sum of rows.
		fn shadow(p: vec2f, quad: Quad) -> f32 {
			let box = quad.box;
			let radii = quad.radii;
			let sigma = quad.sigma;
			if (sigma < 0.3) { return coverage(p, box, radii, radii); }
			let top = max(box.y, p.y - 4.0 * sigma);
			let bottom = min(box.w, p.y + 4.0 * sigma);
			let height = (bottom - top) / 16.0;
			if (height <= 0.0) { return 0.0; }
			var sum = 0.0;
			for (var i = 0; i < 16; i++) {
				let y = top + (f32(i) + 0.5) * height;
				let left = box.x + max(inset(y - box.y, radii.x), inset(box.w - y, radii.w));
				let right = box.z - max(inset(y - box.y, radii.y), inset(box.w - y, radii.z));
				let ends = erf((p.x - vec2f(left, right)) / (1.41421356 * sigma));
				let d = (y - p.y) / sigma;
				sum += max(ends.x - ends.y, 0.0) * exp(-0.5 * d * d);
			}
			return saturate(sum * 0.5 * height / (2.50662827 * sigma));
		}

		fn to_srgb(c: vec3f) -> vec3f {
			let l = saturate(c);
			return select(1.055 * pow(l, vec3f(1.0 / 2.4)) - 0.055, l * 12.92, l <= vec3f(0.0031308));
		}
		// An image is sampled as linear values, whatever its format, and the UI blends sRGB ones. One with UI has those already.
		fn image(at: vec2f, quad: Quad) -> vec4f {
			let turn = quad.right_color; // the pivot, cosine and sine
			let limits = quad.bottom_color;
			let d = at - turn.xy;
			let p = select(turn.xy + vec2f(turn.z * d.x + turn.w * d.y, turn.z * d.y - turn.w * d.x), at, turn.w == 0.0);
			if (any(p < quad.box.xy) || any(p >= quad.box.zw)) { return vec4f(0); }
			let size = vec2f(textureDimensions(picture));
			var texel = quad.gradient.xy + (p - quad.box.xy) * quad.gradient.zw;
			if ((quad.first_stop & REPEAT) != 0u) { texel = fract(texel / size) * size; }
			var color = textureSampleLevel(picture, picture_sampler, max(min(texel, limits.zw), limits.xy) / size, 0.0);
			if ((quad.first_stop & PREMULTIPLIED) != 0u) { color = vec4f(color.rgb / max(color.a, 1e-4), color.a); }
			let shown = min(coverage(p, quad.widths, quad.radii, quad.radii), coverage(p, quad.left_color, vec4f(0), vec4f(0)));
			if ((quad.first_stop & UI) != 0u) { return color * quad.color * shown; }
			return vec4f(to_srgb(color.rgb) * color.a, color.a) * quad.color * shown;
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let quad = quads[in.index];
			let p = in.position.xy;
			let g = quad.gradient;
			let inside = p - quad.box.xy;
			switch quad.kind {
				case BORDER: { return border(p, quad); }
				case LINEAR_GRADIENT: { return gradient(dot(inside, g.xy) + g.z, quad) * coverage(p, quad.box, quad.radii, quad.radii); }
				case RADIAL_GRADIENT: { return gradient(length((inside - g.xy) * g.zw), quad) * coverage(p, quad.box, quad.radii, quad.radii); }
				case CONIC_GRADIENT: { return gradient(fract(atan2(inside.x - g.x, g.y - inside.y) / 6.2831853 - g.z), quad) * coverage(p, quad.box, quad.radii, quad.radii); }
				case SHADOW: { return quad.color * shadow(p, quad); }
				case IMAGE: { return image(p, quad); }
				case GLYPH: { return quad.color * textureSampleLevel(picture, picture_sampler, (g.xy + inside * g.zw) / vec2f(textureDimensions(picture)), 0.0).r; }
				default: { return quad.color * coverage(p, quad.box, quad.radii, quad.radii); }
			}
		}
		""";
}
