namespace TinyEcs.Bevy.Pbr;

internal static class ShadowShader
{
	/// <summary><c>tinyecs::shadows</c>: a part of <c>tinyecs::pbr</c>, whose <c>lights</c> it reads.</summary>
	public const string Import = """
		// The formulas and the names of the functions are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): shadows.wesl and shadow_sampling.wesl of
		// bevy_pbr/src/render. Written anew.
		@group(3) @binding(1) var shadow_maps: texture_depth_2d_array;
		@group(3) @binding(2) var shadow_sampler: sampler_comparison;

		// How much light gets to a depth of a map: 0 to 1.
		fn sample_shadow_map(uv: vec2f, depth: f32, layer: i32) -> f32 {
			if (lights.shadow_filter == 1) {
				return textureSampleCompareLevel(shadow_maps, shadow_sampler, uv, layer, depth);
			}
			// Nine samples of four pixels each, placed so that they weigh the pixels around as a bell would: by Ignacio Castano.
			let size = vec2f(textureDimensions(shadow_maps));
			let texels = uv * size;
			let corner = floor(texels + 0.5);
			let part = texels + 0.5 - corner;
			let base = corner - 0.5;
			let weight_u = vec3f(4 - 3 * part.x, 7, 1 + 3 * part.x);
			let weight_v = vec3f(4 - 3 * part.y, 7, 1 + 3 * part.y);
			let at_u = vec3f((3 - 2 * part.x) / weight_u.x - 2, (3 + part.x) / 7, part.x / weight_u.z + 2);
			let at_v = vec3f((3 - 2 * part.y) / weight_v.x - 2, (3 + part.y) / 7, part.y / weight_v.z + 2);
			var light = 0.0;
			for (var v = 0; v < 3; v++) {
				for (var u = 0; u < 3; u++) {
					let sample = textureSampleCompareLevel(shadow_maps, shadow_sampler, (base + vec2f(at_u[u], at_v[v])) / size, layer, depth);
					light += weight_u[u] * weight_v[v] * sample;
				}
			}
			return light / 144;
		}

		fn fetch_spot_shadow(light_id: u32, P: vec3f, world_normal: vec3f) -> f32 {
			let light = &lights.points[light_id];
			let to_light = (*light).position - P;
			// Off the surface, and towards the light: else it would shadow itself. A pixel of the map is as much wider as it is farther away.
			let distance = dot(-(*light).direction, to_light);
			let offset = P + (*light).shadow_depth_bias * normalize_or_zero(to_light) + (*light).shadow_normal_bias * distance * world_normal;
			let layer = (*light).shadow_layer;
			let clip = lights.spot_clip_from_world[layer] * vec4f(offset, 1);
			if (clip.w <= 0) {
				return 1;
			}
			return sample_shadow_map(clip.xy / clip.w * vec2f(0.5, -0.5) + 0.5, clip.z / clip.w, layer);
		}

		fn sample_directional_cascade(light_id: u32, cascade: u32, P: vec3f, world_normal: vec3f) -> f32 {
			let light = &lights.directional[light_id];
			let offset = P + (*light).shadow_depth_bias * (*light).direction_to_light + (*light).shadow_normal_bias * (*light).texel_sizes[cascade] * world_normal;
			let clip = ((*light).clip_from_world[cascade] * vec4f(offset, 1)).xyz;
			// Not in the map: lit.
			if (any(abs(clip.xy) > vec2f(1)) || clip.z < 0 || clip.z > 1) {
				return 1;
			}
			return sample_shadow_map(clip.xy * vec2f(0.5, -0.5) + 0.5, clip.z, (*light).shadow_layer + i32(cascade));
		}

		// Of a light with a cascade. `depth` is the distance from the camera, along its direction.
		fn fetch_directional_shadow(light_id: u32, P: vec3f, world_normal: vec3f, depth: f32) -> f32 {
			let light = &lights.directional[light_id];
			let count = (*light).cascade_count;
			var cascade = 0u;
			while (cascade < count && depth >= (*light).far_bounds[cascade]) {
				cascade++;
			}
			if (cascade == count) {
				return 1;
			}
			let shadow = sample_directional_cascade(light_id, cascade, P, world_normal);
			// Where the next one begins it goes over into that.
			let far = (*light).far_bounds[cascade];
			let next_near = (1 - (*light).cascade_overlap) * far;
			if (cascade + 1 == count || depth < next_near) {
				return shadow;
			}
			return mix(shadow, sample_directional_cascade(light_id, cascade + 1, P, world_normal), (depth - next_near) / (far - next_near));
		}
		""";
}
