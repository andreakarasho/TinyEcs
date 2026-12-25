namespace TinyEcs.Bevy.Pbr;

internal static class PbrShader
{
	/// <summary><c>tinyecs::pbr</c>: what a shader imports to be lit.</summary>
	public const string Import = """
		#import tinyecs::mesh3d
		#import tinyecs::tonemapping
		#import tinyecs::shadows
		#import tinyecs::point_shadows
		#import tinyecs::occlusion
		// The formulas and the names of the functions are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): pbr_lighting.wesl, pbr_ambient.wesl,
		// pbr_functions.wesl, clustered_forward.wesl, fog.wesl and pbr_types.wesl of bevy_pbr/src/render, and environment_map.wesl of bevy_pbr/src/light_probe. Written anew.
		// What differs: nothing is divided by zero where Bevy may, and a cluster is found from the place in the world, not from that in the picture.
		struct DirectionalLight {
			direction_to_light: vec3f,
			shadow_depth_bias: f32,
			color: vec3f,
			// In pixels of the shadow map.
			shadow_normal_bias: f32,
			clip_from_world: array<mat4x4f, 4>,
			// Of each cascade: where it ends, and the width of a pixel.
			far_bounds: vec4f,
			texel_sizes: vec4f,
			// 0: it casts no shadow.
			cascade_count: u32,
			shadow_layer: i32,
			cascade_overlap: f32,
		}

		// A spot light too. A point light has a cone of all directions: scale 0, offset 1.
		struct PointLight {
			position: vec3f,
			radius: f32,
			color: vec3f,
			inverse_square_range: f32,
			direction: vec3f,
			cone_scale: f32,
			cone_offset: f32,
			// -1: it casts no shadow. Of a point light its cube.
			shadow_layer: i32,
			shadow_depth_bias: f32,
			// Per metre of distance.
			shadow_normal_bias: f32,
		}

		struct Lights {
			ambient_color: vec3f,
			directional_count: u32,
			// 0 Gaussian, 1 as the hardware does.
			shadow_filter: u32,
			// Of this camera in tinyecs_clusters.
			first_cluster: u32,
			// For the logarithm of the distance along the axis of the camera, or in an orthographic view the distance: the factor, and what is added, to get the slice.
			cluster_slices: vec2f,
			cluster_dimensions: vec3u,
			cluster_is_orthographic: u32,
			// To clip x, clip y, that distance, and clip w.
			cluster_from_world: mat4x4f,
			// By the layer of the spot light.
			spot_clip_from_world: array<mat4x4f, 8>,
			directional: array<DirectionalLight, 4>,
			// ShadowMapNearZ by the cube of the point light, four in each.
			point_near_z: array<vec4f, 2>,
			// To where the map of the surroundings is looked up: a unit quaternion.
			environment_rotation: vec4f,
			environment_intensity: f32,
			// Of the mirrored light. 0: there is no map.
			environment_levels: u32,
			// For textureSampleBias: -1 with TAA, which smooths what a finer level has too much of, and 0 otherwise.
			mip_bias: f32,
			has_occlusion: u32,
			fog_color: vec4f,
			// What suns add to it: 0 for nothing.
			fog_sun_color: vec3f,
			fog_sun_exponent: f32,
			// Per metre, but in mode 1: where the fog starts, and one over its length.
			fog_extinction: vec3f,
			// 0: there is no fog. 1 linear, 2 exponential, 3 exponential squared.
			fog_mode: u32,
			fog_inscattering: vec3f,
		#ifdef SPECULAR_TRANSMISSION
			// How often the picture behind a surface is looked up, 0 for not at all, and times 256 the number of the frame, 0 without TAA.
			transmission: u32,
		#endif
		#ifdef MORE_LIGHT
			@align(16) more: tinyecs_MoreLight,
		#endif
		}
		#ifdef MORE_LIGHT
		struct tinyecs_MoreLight {
			// Of this camera in tinyecs_probes: first those that mirror something, then the irradiance volumes.
			first_probe: u32,
			probe_count: u32,
			volume_count: u32,
			// With MORE_SURROUNDINGS of the map of the camera, while lights.environment_intensity is 1.
			environment_intensity: f32,
			// In tinyecs_rects.
			first_rect: u32,
			rect_count: u32,
			// In metres, as all that follows: as far as the light between the camera and what it sees is known.
			air_range: f32,
			// In tinyecs_air, the pixels above that light.
			air_row: f32,
			air_up: vec3f,
			// Of the camera from the middle of the planet.
			air_radius: f32,
			air_ends: vec2f,
			// Metres in a unit of the world. 0: this camera sees no air.
			air_scale: f32,
		#ifdef SCREEN_SPACE_REFLECTIONS
			reflections: u32,
		#endif
			sun_sizes: vec4f,
		}
		#endif
		@group(3) @binding(0) var<uniform> lights: Lights;
		@group(3) @binding(4) var tinyecs_tone_table: texture_2d<f32>;
		@group(3) @binding(5) var tinyecs_tone_sampler: sampler;
		@group(3) @binding(6) var tinyecs_diffuse_map: texture_cube<f32>;
		@group(3) @binding(7) var tinyecs_specular_map: texture_cube<f32>;
		@group(3) @binding(8) var tinyecs_map_sampler: sampler;

		#ifdef SPECULAR_TRANSMISSION
		// The picture so far.
		@group(3) @binding(13) var tinyecs_behind: texture_2d<f32>;
		#endif

		#ifdef MORE_SURROUNDINGS
		struct tinyecs_Probe {
			// From the world into its box, whose sides are at -0.5 and 0.5.
			x: vec4f,
			y: vec4f,
			z: vec4f,
			// From a side inwards, how fast it gets to count in full.
			fade: vec3f,
			intensity: f32,
			// From the world to its cube.
			rotation: vec4f,
			// Where the walls are, below 0 for nowhere. Of an irradiance volume how many points there are.
			bounds: vec3f,
			layer: i32,
			// In the world. Of an irradiance volume the pixel at which it begins.
			center: vec3f,
			columns: u32,
		}
		@group(3) @binding(14) var<storage, read> tinyecs_probes: array<tinyecs_Probe>;
		#endif
		#ifdef LIGHT_PROBES
		@group(3) @binding(15) var tinyecs_probe_diffuse: texture_cube_array<f32>;
		@group(3) @binding(16) var tinyecs_probe_specular: texture_cube_array<f32>;
		#endif
		#ifdef IRRADIANCE_VOLUMES
		@group(3) @binding(17) var tinyecs_volumes: texture_2d<f32>;
		#endif

		#ifdef ATMOSPHERE
		#import tinyecs::atmosphere
		// What air lets through, and below it for each camera what it leaves of what is seen, and below that the light it adds: a square for each of 32 distances, beside each other.
		@group(3) @binding(19) var tinyecs_air: texture_2d<f32>;

		// How much of the light of a sun gets to a place.
		fn tinyecs_sun_through_air(i: u32, P: vec3f) -> vec3f {
			if (lights.more.air_scale == 0) {
				return vec3f(1);
			}
			let ends = lights.more.air_ends;
			let place = lights.more.air_up * lights.more.air_radius + (P - view.world_position) * lights.more.air_scale;
			let far = length(place);
			return tinyecs_air_sun(tinyecs_air, tinyecs_map_sampler, ends, clamp(far, ends.x, ends.y), dot(place, lights.directional[i].direction_to_light) / far, lights.more.sun_sizes[i]);
		}

		fn tinyecs_air_slice(at: vec2f, slice: f32, row: f32) -> vec3f {
			let pixel = saturate(at) * 31 + 0.5 + vec2f(slice * 32, lights.more.air_row + row);
			return textureSampleLevel(tinyecs_air, tinyecs_map_sampler, pixel / vec2f(textureDimensions(tinyecs_air)), 0).rgb;
		}

		// Light on its way through the air. The alpha is that of the surface.
		fn tinyecs_through_air(in: PbrInput, light: vec3f, alpha: f32) -> vec3f {
			let way = in.world_position.xyz - view.world_position;
			let t = length(way) * lights.more.air_scale;
			let clip = view.clip_from_world * vec4f(in.world_position.xyz, 1);
			let at = clip.xy / clip.w * vec2f(0.5, -0.5) + 0.5;
			// The first slice is one step away.
			let slice = t / lights.more.air_range * 32 - 1;
			let nearer = clamp(floor(slice), 0, 30);
			let part = saturate(slice - nearer);
			let begun = saturate(slice + 1);
			let lets = exp(mix(tinyecs_air_slice(at, nearer, 0), tinyecs_air_slice(at, nearer + 1, 0), part) * begun);
			let left = light * lets;
		#ifdef SPECULAR_TRANSMISSION
			tinyecs_seen_through *= lets;
		#endif
			// Only as much as there is surface, as in tinyecs_fog.
		#ifdef ADD
			return left;
		#else
			let between = exp(mix(tinyecs_air_slice(at, nearer, 32), tinyecs_air_slice(at, nearer + 1, 32), part)) * begun * view.exposure;
		#ifdef PREMULTIPLIED
			return left + between * saturate(alpha);
		#else
			return left + between;
		#endif
		#endif
		}
		#endif

		#ifdef SCREEN_SPACE_REFLECTIONS
		#import tinyecs::reflections
		#endif
		#ifdef RECT_LIGHTS
		struct tinyecs_RectLight {
			position: vec3f,
			inverse_square_range: f32,
			// From the middle to its sides. It shines to where their cross product does not point.
			right: vec3f,
			up: vec3f,
			color: vec3f,
		}
		struct tinyecs_Rects {
			// 8 by 8, by the perceptual roughness and by the square root of 1 less NdotV: RectLights in RectLight.cs says of what.
			fit: array<vec4f, 64>,
			lights: array<tinyecs_RectLight>,
		}
		@group(3) @binding(18) var<storage, read> tinyecs_rects: tinyecs_Rects;
		#endif

		#ifdef CLUSTERED_DECALS
		#import tinyecs::decals
		#endif
		#ifdef ORDER_INDEPENDENT_TRANSPARENCY
		#import tinyecs::fragments
		#endif
		// The point and spot lights that may reach into a part of the view: the indices of those that cast shadows, and then of the others.
		struct tinyecs_Cluster {
			first: u32,
			casters: u32,
			others: u32,
		}
		// Of all cameras.
		@group(3) @binding(10) var<storage, read> tinyecs_points: array<PointLight>;
		@group(3) @binding(11) var<storage, read> tinyecs_clusters: array<tinyecs_Cluster>;
		@group(3) @binding(12) var<storage, read> tinyecs_light_indices: array<u32>;

		// Where the cluster of a point is in tinyecs_clusters. As ClusterGrid.ClusterOf in C#: both have to find the same one.
		fn tinyecs_cluster_of(world_position: vec4f) -> u32 {
			let size = lights.cluster_dimensions;
			// The last one, with all lights of the camera: for what is outside of the view.
			let all_lights = lights.first_cluster + size.x * size.y * size.z;
			let at = lights.cluster_from_world * vec4f(world_position.xyz, 1);
			// A material may leave its place out.
			if (world_position.w == 0 || !(abs(at.x) <= 1.001 * at.w && abs(at.y) <= 1.001 * at.w && at.w > 0 && abs(at.z) <= 1e15)) {
				return all_lights;
			}
			let is_orthographic = lights.cluster_is_orthographic != 0;
			// In a perspective the distance is w, above 0.
			let slice = select(log(at.z), at.z, is_orthographic) * lights.cluster_slices.x + lights.cluster_slices.y;
			if (is_orthographic && !(slice >= 0)) {
				return all_lights;
			}
			let last = vec3f(size) - 1;
			let column = u32(clamp((0.5 + 0.5 * at.x / at.w) * f32(size.x), 0, last.x));
			let row = u32(clamp((0.5 - 0.5 * at.y / at.w) * f32(size.y), 0, last.y));
			return lights.first_cluster + (u32(clamp(slice, 0, last.z)) * size.y + row) * size.x + column;
		}

		struct StandardMaterial {
			base_color: vec4f,
			// Its alpha says how far the exposure applies to it.
			emissive: vec4f,
			perceptual_roughness: f32,
			metallic: f32,
			reflectance: vec3f,
		#ifdef CLEARCOAT
			clearcoat: f32,
			clearcoat_perceptual_roughness: f32,
		#endif
		#ifdef ANISOTROPY
			anisotropy_strength: f32,
		#endif
		#ifdef TRANSMISSION
			// The shares of the light that is not reflected that go through, spread and straight on.
			diffuse_transmission: f32,
			specular_transmission: f32,
			// In the world.
			thickness: f32,
			ior: f32,
			// Per metre.
			absorption: vec3f,
		#endif
		}

		struct PbrInput {
			material: StandardMaterial,
			diffuse_occlusion: vec3f,
			world_position: vec4f,
			// Of the mesh.
			world_normal: vec3f,
			// What is lit, as a normal map may tilt it.
			N: vec3f,
			// Towards the camera.
			V: vec3f,
			// Whether the fog of the camera hides it. Without a world_position it does not.
			fog: bool,
		#ifdef CLEARCOAT
			// The normal of the clearcoat.
			clearcoat_N: vec3f,
		#endif
		#ifdef ANISOTROPY
			// Along the surface, to where highlights are long. Zero when nobody knows.
			anisotropy_T: vec3f,
		#endif
		#ifdef SPECULAR_TRANSMISSION
			tinyecs_pixel: vec2f,
		#endif
		#ifdef LIGHTMAP
			// What comes to the surface from all around, in place of what the surroundings send.
			lightmap_light: vec3f,
		#endif
		}

		fn pbr_input_new() -> PbrInput {
			let material = StandardMaterial(vec4f(1), vec4f(0, 0, 0, 1), 0.5, 0, vec3f(0.5),
		#ifdef CLEARCOAT
				0, 0.5,
		#endif
		#ifdef ANISOTROPY
				0,
		#endif
		#ifdef TRANSMISSION
				0, 0, 0, 1.5, vec3f(0),
		#endif
			);
			return PbrInput(material, vec3f(1), vec4f(0), vec3f(0, 0, 1), vec3f(0, 0, 1), vec3f(1, 0, 0), true,
		#ifdef CLEARCOAT
				vec3f(0, 0, 1),
		#endif
		#ifdef ANISOTROPY
				vec3f(0),
		#endif
		#ifdef SPECULAR_TRANSMISSION
				vec2f(0),
		#endif
		#ifdef LIGHTMAP
				vec3f(0),
		#endif
			);
		}

		#ifdef LIGHTMAP
		// lightmap.wesl of Bevy 0.20 (MIT or Apache-2.0, bevy.org), written anew.
		@group(1) @binding(1) var tinyecs_lightmap: texture_2d<f32>;
		@group(1) @binding(2) var tinyecs_lightmap_sampler: sampler;

		// The light of the lightmap of a mesh, for the lightmap_light of a PbrInput.
		fn tinyecs_lightmap_light(in: VertexOutput, exposure: f32) -> vec3f {
			let uv = in.tinyecs_lightmap_uv;
			if (in.tinyecs_lightmap_is_bicubic == 0) {
				return textureSampleLevel(tinyecs_lightmap, tinyecs_lightmap_sampler, uv, 0).rgb * exposure;
			}
			// The 16 pixels around, by a cubic B-spline, with four looks at two by two: https://developer.nvidia.com/gpugems/gpugems2/part-iii-high-quality-rendering/chapter-20-fast-third-order-texture-filtering
			let size = vec2f(textureDimensions(tinyecs_lightmap));
			let at = uv * size + 0.5;
			let a = fract(at);
			let left = 1 - a;
			let w0 = left * left * left / 6;
			let w1 = (4 - a * a * (6 - 3 * a)) / 6;
			let w3 = a * a * a / 6;
			let g0 = w0 + w1;
			let g1 = 1 - g0;
			let near = (floor(at) + w1 / g0 - 1.5) / size;
			let far = (floor(at) + w3 / g1 + 0.5) / size;
			return exposure * (g0.y * (g0.x * textureSampleLevel(tinyecs_lightmap, tinyecs_lightmap_sampler, near, 0).rgb
					+ g1.x * textureSampleLevel(tinyecs_lightmap, tinyecs_lightmap_sampler, vec2f(far.x, near.y), 0).rgb)
				+ g1.y * (g0.x * textureSampleLevel(tinyecs_lightmap, tinyecs_lightmap_sampler, vec2f(near.x, far.y), 0).rgb
					+ g1.x * textureSampleLevel(tinyecs_lightmap, tinyecs_lightmap_sampler, far, 0).rgb));
		}
		#endif

		fn calculate_view(world_position: vec4f) -> vec3f {
			return tinyecs_to_camera(world_position.xyz);
		}

		struct LightingInput {
			N: vec3f,
			V: vec3f,
			P: vec3f,
			// Where V is reflected to.
			R: vec3f,
			NdotV: f32,
			roughness: f32,
			diffuse_color: vec3f,
			F0: vec3f,
			F_ab: vec2f,
			// The two that F0 is mixed from, and how much of the second.
			F0_dielectric: vec3f,
			F0_metallic: vec3f,
			metallic: f32,
		#ifdef CLEARCOAT
			clearcoat: f32,
			clearcoat_N: vec3f,
			clearcoat_NdotV: f32,
			clearcoat_roughness: f32,
			// What the clearcoat lets through of light from everywhere.
			below_clearcoat: f32,
		#endif
		#ifdef ANISOTROPY
			anisotropy: f32,
			// With N the axes of the highlight, the first its long one.
			Ta: vec3f,
			Ba: vec3f,
		#endif
		}

		struct DerivedLightingInput {
			NdotL: f32,
			NdotH: f32,
			LdotH: f32,
		#ifdef ANISOTROPY
			H: vec3f,
			L: vec3f,
		#endif
		}

		fn derive_lighting_input(N: vec3f, V: vec3f, L: vec3f) -> DerivedLightingInput {
			// Zero for a light right behind the surface.
			let H = normalize_or_zero(L + V);
			return DerivedLightingInput(saturate(dot(N, L)), saturate(dot(N, H)), saturate(dot(L, H)),
		#ifdef ANISOTROPY
				H, L,
		#endif
			);
		}

		fn getDistanceAttenuation(distance_square: f32, inverse_range_squared: f32) -> f32 {
			let factor = distance_square * inverse_range_squared;
			let smooth_factor = saturate(1 - factor * factor);
			return smooth_factor * smooth_factor / max(distance_square, 0.0001);
		}

		fn D_GGX(roughness: f32, NdotH: f32) -> f32 {
			let a = NdotH * roughness;
			let k = roughness / (1 - NdotH * NdotH + a * a);
			return k * k * 0.31830989;
		}

		fn V_SmithGGXCorrelated(roughness: f32, NdotV: f32, NdotL: f32) -> f32 {
			let a2 = roughness * roughness;
			let lambda_v = NdotL * sqrt((NdotV - a2 * NdotV) * NdotV + a2);
			let lambda_l = NdotV * sqrt((NdotL - a2 * NdotL) * NdotL + a2);
			return 0.5 / (lambda_v + lambda_l);
		}

		fn F_Schlick(f0: f32, f90: f32, VdotH: f32) -> f32 {
			return f0 + (f90 - f0) * pow(1 - VdotH, 5.0);
		}

		// No real material reflects less than 0.02: what does fades out, also at its edges.
		fn F90(F0: vec3f) -> f32 {
			return saturate(dot(F0, vec3f(50 * 0.33)));
		}

		fn fresnel(F0: vec3f, LdotH: f32) -> vec3f {
			return F0 + (F90(F0) - F0) * pow(1 - LdotH, 5.0);
		}

		fn Fd_Burley(input: LightingInput, derived: DerivedLightingInput) -> f32 {
			let f90 = 0.5 + 2 * input.roughness * derived.LdotH * derived.LdotH;
			return F_Schlick(1, f90, derived.NdotL) * F_Schlick(1, f90, input.NdotV) * 0.31830989;
		}

		// How much a surface reflects of light from everywhere: a factor for F0, and what is added.
		fn F_AB(perceptual_roughness: f32, NdotV: f32) -> vec2f {
			let r = perceptual_roughness * vec4f(-1, -0.0275, -0.572, 0.022) + vec4f(1, 0.0425, 1.04, -0.04);
			let a004 = min(r.x * r.x, exp2(-9.28 * NdotV)) * r.x + r.y;
			return max(vec2f(-1.04, 1.04) * a004 + r.zw, vec2f(0.00005));
		}

		fn EnvBRDFApprox(F0: vec3f, F_ab: vec2f) -> vec3f {
			return F0 * F_ab.x + F_ab.y;
		}

		fn perceptualRoughnessToRoughness(perceptual_roughness: f32) -> f32 {
			let clamped = clamp(perceptual_roughness, 0.089, 1.0);
			return clamped * clamped;
		}

		#ifdef ANISOTROPY
		fn D_GGX_anisotropic(at: f32, ab: f32, NdotH: f32, TdotH: f32, BdotH: f32) -> f32 {
			let a2 = at * ab;
			let f = vec3f(ab * TdotH, at * BdotH, a2 * NdotH);
			let w2 = a2 / max(dot(f, f), 1e-10);
			return a2 * w2 * w2 * 0.31830989;
		}

		fn V_GGX_anisotropic(at: f32, ab: f32, NdotL: f32, NdotV: f32, TdotL: f32, BdotL: f32, TdotV: f32, BdotV: f32) -> f32 {
			let lambda_v = NdotL * length(vec3f(at * TdotV, ab * BdotV, NdotV));
			let lambda_l = NdotV * length(vec3f(at * TdotL, ab * BdotL, NdotL));
			return saturate(0.5 / (lambda_v + lambda_l));
		}
		#endif

		fn specular(input: LightingInput, derived: DerivedLightingInput, roughness: f32, intensity: f32) -> vec3f {
		#ifdef ANISOTROPY
			// (own) As KHR_materials_anisotropy has it, so that a strength of 0 is no anisotropy: Bevy squares the roughness once more.
			let at = mix(roughness, 1.0, input.anisotropy * input.anisotropy);
			let D = D_GGX_anisotropic(at, roughness, derived.NdotH, dot(input.Ta, derived.H), dot(input.Ba, derived.H));
			let V = V_GGX_anisotropic(at, roughness, derived.NdotL, input.NdotV, dot(input.Ta, derived.L), dot(input.Ba, derived.L), dot(input.Ta, input.V), dot(input.Ba, input.V));
		#else
			let D = D_GGX(roughness, derived.NdotH);
			let V = V_SmithGGXCorrelated(roughness, input.NdotV, derived.NdotL);
		#endif
			// The last factor is for light that is reflected more than once in the rough of the surface.
			return intensity * D * V * fresnel(input.F0, derived.LdotH) * (1 + input.F0 * (1 / (input.F_ab.x + input.F_ab.y) - 1));
		}

		#ifdef CLEARCOAT
		// Of the light that comes from L, the share that the clearcoat keeps from what is below it, and what it mirrors itself.
		fn specular_clearcoat(input: LightingInput, L: vec3f, roughness: f32, intensity: f32) -> vec2f {
			let derived = derive_lighting_input(input.clearcoat_N, input.V, L);
			// By Kelemen: simpler than that of the surface.
			let V = 0.25 / max(derived.LdotH * derived.LdotH, 1e-8);
			let Fc = F_Schlick(0.04, 1, derived.LdotH) * input.clearcoat;
			return vec2f(Fc, intensity * D_GGX(roughness, derived.NdotH) * V * Fc * derived.NdotL);
		}

		// The same of a light that is a ball, for which point_light finds the highlight as it does here.
		fn tinyecs_point_clearcoat(light: PointLight, input: LightingInput, light_to_frag: vec3f, distance: f32) -> vec2f {
			let R = reflect(-input.V, input.clearcoat_N);
			let center_to_ray = max(dot(light_to_frag, R), 0.0001) * R - light_to_frag;
			let L = normalize_or_zero(light_to_frag + center_to_ray * saturate(light.radius / max(length(center_to_ray), 0.000001)));
			let a = input.clearcoat_roughness;
			let a_prime = saturate(a + light.radius / (2 * distance));
			let remap = (1 - a) * (1 - a);
			var coat = specular_clearcoat(input, L, mix(a, a_prime, 1 - remap * remap), (a / a_prime) * (a / a_prime));
			if (light.radius > 0) {
				let NdotL = saturate(dot(input.clearcoat_N, L));
				coat.y *= saturate(NdotL / max(NdotL + light.radius * light.radius / (distance * distance), 0.0001));
			}
			return coat;
		}
		#endif

		fn point_light(light: PointLight, input: LightingInput) -> vec3f {
			let light_to_frag = light.position - input.P;
			let distance_square = dot(light_to_frag, light_to_frag);
			let distance = max(sqrt(distance_square), 0.0001);
			let L = light_to_frag / distance;

			// The highlight is that of the point of the ball that is nearest to the reflected ray.
			let center_to_ray = max(dot(light_to_frag, input.R), 0.0001) * input.R - light_to_frag;
			let closest = light_to_frag + center_to_ray * saturate(light.radius / max(length(center_to_ray), 0.000001));
			let derived_specular = derive_lighting_input(input.N, input.V, normalize_or_zero(closest));
			let a = input.roughness;
			let a_prime = saturate(a + light.radius / (2 * distance));
			let remap = (1 - a) * (1 - a);
			var specular_light = specular(input, derived_specular, mix(a, a_prime, 1 - remap * remap), (a / a_prime) * (a / a_prime));
			if (light.radius > 0) {
				let solid_angle = light.radius * light.radius / (distance * distance);
				specular_light *= saturate(derived_specular.NdotL / max(derived_specular.NdotL + solid_angle, 0.0001));
			}

			let derived = derive_lighting_input(input.N, input.V, L);
			let diffuse = input.diffuse_color * Fd_Burley(input, derived);
			let cone = saturate(dot(light.direction, -L) * light.cone_scale + light.cone_offset);
		#ifdef CLEARCOAT
			let coat = tinyecs_point_clearcoat(light, input, light_to_frag, distance);
			return ((diffuse * derived.NdotL + specular_light * derived_specular.NdotL * (1 - coat.x)) * (1 - coat.x) + coat.y) * light.color
				* getDistanceAttenuation(distance_square, light.inverse_square_range) * cone * cone;
		#else
			return (diffuse * derived.NdotL + specular_light * derived_specular.NdotL) * light.color
				* getDistanceAttenuation(distance_square, light.inverse_square_range) * cone * cone;
		#endif
		}

		fn directional_light(light_id: u32, input: LightingInput) -> vec3f {
			let light = &lights.directional[light_id];
			let derived = derive_lighting_input(input.N, input.V, (*light).direction_to_light);
			let diffuse = input.diffuse_color * Fd_Burley(input, derived);
		#ifdef CLEARCOAT
			let coat = specular_clearcoat(input, (*light).direction_to_light, input.clearcoat_roughness, 1);
			return ((diffuse + specular(input, derived, input.roughness, 1) * (1 - coat.x)) * (1 - coat.x) * derived.NdotL + coat.y) * (*light).color;
		#else
			return (diffuse + specular(input, derived, input.roughness, 1)) * derived.NdotL * (*light).color;
		#endif
		}

		#ifdef RECT_LIGHTS
		// ltc.wesl and rect_light of pbr_lighting.wesl in bevy_pbr/src/render of Bevy 0.20 (MIT or Apache-2.0, bevy.org), after "Real-Time Polygonal-Light Shading with Linearly Transformed Cosines" by Heitz, Dupuy, Hill and
		// Neubelt. Written anew. (own) The transform is kept as widths and angles, of which 64 do.
		fn tinyecs_rect_fit(perceptual_roughness: f32, NdotV: f32) -> vec4f {
			let at = vec2f(saturate((perceptual_roughness - 0.089) / 0.911), sqrt(1 - saturate(NdotV))) * 7;
			let first = min(vec2u(at), vec2u(6));
			let part = at - vec2f(first);
			let i = first.y * 8 + first.x;
			return mix(mix(tinyecs_rects.fit[i], tinyecs_rects.fit[i + 1], part.x), mix(tinyecs_rects.fit[i + 8], tinyecs_rects.fit[i + 9], part.x), part.y);
		}

		// What an edge of a polygon adds to the light from it, by a cosine around z: both ends on the ball around the surface.
		fn tinyecs_rect_edge(a: vec3f, b: vec3f) -> f32 {
			let x = dot(a, b);
			let y = abs(x);
			// The angle between them over its sine, and over 2 pi.
			let v = (0.8543985 + (0.4965155 + 0.0145206 * y) * y) / (3.4175940 + (4.1616724 + y) * y);
			return cross(a, b).z * select(0.5 * inverseSqrt(max(1 - x * x, 1e-7)) - v, v, x > 0);
		}

		// The share of what a surface sends to V that comes from where the light is, 0 to 1: by a cosine that is bent as `fit` has it.
		fn tinyecs_rect_seen(light: tinyecs_RectLight, input: LightingInput, N: vec3f, fit: vec4f, roughness: f32) -> f32 {
			var T = input.V - N * dot(N, input.V);
			// Straight from above any will do.
			T = select(cross(N, select(vec3f(1, 0, 0), vec3f(0, 1, 0), abs(N.x) > 0.7)), T, dot(T, T) > 1e-6);
			T = normalize(T);
			let B = cross(N, T);
			let lean = vec2f(cos(fit.w), sin(fit.w));
			let center = light.position - input.P;
			var corners = array<vec3f, 4>(center - light.right - light.up, center + light.right - light.up, center + light.right + light.up, center - light.right + light.up);
			for (var i = 0u; i < 4; i++) {
				let L = vec3f(dot(corners[i], T), dot(corners[i], B), dot(corners[i], N));
				let z = lean.y * L.x + lean.x * L.z;
				corners[i] = vec3f((lean.x * L.x - lean.y * L.z - fit.z * z) / max(fit.x * roughness, 1e-6), L.y / max(fit.y * roughness, 1e-6), z);
			}
			// Only what is above the horizon counts: at most one edge goes below it, and one comes up again.
			var sum = 0.0;
			var down = vec3f(0);
			var up = vec3f(0);
			for (var i = 0u; i < 4; i++) {
				var a = corners[i];
				var b = corners[(i + 1) % 4];
				if (a.z <= 0 && b.z <= 0) {
					continue;
				}
				if (a.z <= 0) {
					a = mix(a, b, a.z / (a.z - b.z));
					up = normalize(a);
				} else if (b.z <= 0) {
					b = mix(a, b, a.z / (a.z - b.z));
					down = normalize(b);
				}
				sum += tinyecs_rect_edge(normalize(a), normalize(b));
			}
			if (any(down != vec3f(0)) && any(up != vec3f(0))) {
				sum += tinyecs_rect_edge(down, up);
			}
			return saturate(abs(sum));
		}

		fn tinyecs_rect_lights(input: LightingInput, perceptual_roughness: f32) -> vec3f {
			var light = vec3f(0);
			let fit = tinyecs_rect_fit(perceptual_roughness, input.NdotV);
		#ifdef CLEARCOAT
			let coat_roughness = sqrt(input.clearcoat_roughness);
			let coat_fit = tinyecs_rect_fit(coat_roughness, input.clearcoat_NdotV);
			let coat = input.clearcoat * EnvBRDFApprox(vec3f(0.04), F_AB(coat_roughness, input.clearcoat_NdotV)).x;
		#endif
			// (own) F_AB is what Bevy has in a second table.
			let mirrored = EnvBRDFApprox(input.F0, input.F_ab) * F90(input.F0);
			for (var i = 0u; i < lights.more.rect_count; i++) {
				let rect = tinyecs_rects.lights[lights.more.first_rect + i];
				let way = rect.position - input.P;
				let far = dot(way, way) * rect.inverse_square_range;
				if (far >= 1 || dot(cross(rect.right, rect.up), way) <= 0) {
					continue;
				}
				var seen = input.diffuse_color * tinyecs_rect_seen(rect, input, input.N, vec4f(1, 1, 0, 0), 1);
				let glance = mirrored * tinyecs_rect_seen(rect, input, input.N, fit, input.roughness);
		#ifdef CLEARCOAT
				seen = (seen + glance * input.below_clearcoat) * input.below_clearcoat + coat * tinyecs_rect_seen(rect, input, input.clearcoat_N, coat_fit, input.clearcoat_roughness);
		#else
				seen += glance;
		#endif
				let fade = 1 - far * far;
				light += seen * rect.color * fade * fade;
			}
			return light;
		}
		#endif

		fn ambient_light(input: LightingInput, occlusion: vec3f) -> vec3f {
			let diffuse = EnvBRDFApprox(input.diffuse_color, F_AB(1, input.NdotV));
			return (diffuse + EnvBRDFApprox(input.F0, input.F_ab) * F90(input.F0)) * lights.ambient_color * occlusion;
		}

		// Where the cubes of the surroundings are looked up for a direction in the world. Their space is left-handed.
		fn tinyecs_to_environment(direction: vec3f) -> vec3f {
			let turn = lights.environment_rotation;
			return (direction + 2 * cross(turn.xyz, cross(turn.xyz, direction) + turn.w * direction)) * vec3f(1, 1, -1);
		}

		#ifdef MORE_SURROUNDINGS
		// light_probe.wesl, environment_map.wesl and irradiance_volume.wesl of bevy_pbr/src and bevy_pbr/src/light_probe of Bevy 0.20 (MIT or Apache-2.0, bevy.org). Written anew.
		fn tinyecs_turned(turn: vec4f, direction: vec3f) -> vec3f {
			return direction + 2 * cross(turn.xyz, cross(turn.xyz, direction) + turn.w * direction);
		}

		fn tinyecs_in_probe(probe: tinyecs_Probe, P: vec3f) -> vec3f {
			let at = vec4f(P, 1);
			return vec3f(dot(probe.x, at), dot(probe.y, at), dot(probe.z, at));
		}

		// How much a probe counts at a place in its box: 0 outside.
		fn tinyecs_share_of_probe(probe: tinyecs_Probe, at: vec3f) -> f32 {
			let shares = saturate((0.5 - abs(at)) * probe.fade);
			return min(shares.x, min(shares.y, shares.z));
		}

		#ifdef LIGHT_PROBES
		// Where the cubes of a probe are looked up for what is seen from P in a direction: at the wall there, as seen from the middle of the probe.
		// (own) In the world, but for the rotation. Bevy looks it up in the space of the box, which bends it where that is longer than wide.
		fn tinyecs_to_probe(probe: tinyecs_Probe, P: vec3f, at: vec3f, direction: vec3f) -> vec3f {
			var way = direction;
			if (all(probe.bounds >= vec3f(0))) {
				var along = vec3f(dot(probe.x.xyz, direction), dot(probe.y.xyz, direction), dot(probe.z.xyz, direction));
				along = select(along, vec3f(1e-9), abs(along) < vec3f(1e-9));
				let near = (-probe.bounds - at) / along;
				let far = (probe.bounds - at) / along;
				// What is behind does not count.
				let ahead = min(select(near, vec3f(1e30), near < vec3f(0)), select(far, vec3f(1e30), far < vec3f(0)));
				let distance = min(ahead.x, min(ahead.y, ahead.z));
				if (distance < 1e29) {
					way = P + direction * distance - probe.center;
				}
			}
			return tinyecs_turned(probe.rotation, way) * vec3f(1, 1, -1);
		}
		#endif

		// What comes from a direction, as rough a surface as this mirrors it: by the probes around P, and where those add up to less than one by the map of the camera.
		// (own) Without that map a probe fades to nothing at its edge. In Bevy it ends there at once.
		fn tinyecs_radiance(P: vec3f, towards: vec3f, perceptual_roughness: f32) -> vec3f {
			var light = vec3f(0);
			var weight = 0.0;
		#ifdef LIGHT_PROBES
			let level = saturate(perceptual_roughness) * f32(textureNumLevels(tinyecs_probe_specular) - 1);
			for (var i = 0u; i < lights.more.probe_count; i++) {
				let probe = tinyecs_probes[lights.more.first_probe + i];
				let at = tinyecs_in_probe(probe, P);
				let share = tinyecs_share_of_probe(probe, at);
				if (share > 0) {
					let direction = tinyecs_to_probe(probe, P, at, towards);
					let sharp = textureSampleLevel(tinyecs_probe_specular, tinyecs_map_sampler, direction, probe.layer, floor(level)).rgb;
					let blurred = textureSampleLevel(tinyecs_probe_specular, tinyecs_map_sampler, direction, probe.layer, floor(level) + 1).rgb;
					light += share * probe.intensity * mix(sharp, blurred, fract(level));
					weight += share;
				}
			}
			light /= max(weight, 1);
		#endif
			let camera_level = saturate(perceptual_roughness) * f32(lights.environment_levels - 1);
			let direction = tinyecs_to_environment(towards);
			let sharp = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, direction, floor(camera_level)).rgb;
			let blurred = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, direction, floor(camera_level) + 1).rgb;
			return light + max(1 - weight, 0) * lights.more.environment_intensity * mix(sharp, blurred, fract(camera_level));
		}

		#ifdef IRRADIANCE_VOLUMES
		// Between four points of a layer of a volume.
		fn tinyecs_volume_layer(volume: tinyecs_Probe, at: vec2f, layer: u32) -> vec3f {
			let tile = vec2f(vec2u(layer % volume.columns, layer / volume.columns)) * volume.bounds.xy * vec2f(1, 2);
			return textureSampleLevel(tinyecs_volumes, tinyecs_map_sampler, (volume.center.xy + tile + at) / vec2f(textureDimensions(tinyecs_volumes)), 0).rgb;
		}
		#endif

		// The light that a surface gets which faces N: by the irradiance volumes around P, and as tinyecs_radiance where those add up to less than one.
		// (own) In Bevy one that counts at all takes the place of all the rest.
		fn tinyecs_irradiance(P: vec3f, N: vec3f) -> vec3f {
			var light = vec3f(0);
			var weight = 0.0;
		#ifdef IRRADIANCE_VOLUMES
			for (var i = 0u; i < lights.more.volume_count; i++) {
				let volume = tinyecs_probes[lights.more.first_probe + lights.more.probe_count + i];
				let place = tinyecs_in_probe(volume, P);
				let share = tinyecs_share_of_probe(volume, place);
				if (share > 0) {
					let size = volume.bounds;
					let at = clamp((place + 0.5) * size, vec3f(0.5), size - 0.5);
					let z = at.z - 0.5;
					let normal = tinyecs_turned(volume.rotation, N);
					// Of each axis the side that it faces, by the square of the cosine: together they are 1. The next layer of the last one is of something else, and has no share.
					let rows = at.y + select(vec3f(0), vec3f(size.y), normal < vec3f(0));
					let layers = vec3u(0, 1, 2) * u32(size.z) + u32(z);
					var sum = vec3f(0);
					for (var axis = 0u; axis < 3; axis++) {
						let spot = vec2f(at.x, rows[axis]);
						sum += normal[axis] * normal[axis] * mix(tinyecs_volume_layer(volume, spot, layers[axis]), tinyecs_volume_layer(volume, spot, layers[axis] + 1), fract(z));
					}
					light += share * volume.intensity * sum;
					weight += share;
				}
			}
			light /= max(weight, 1);
			if (weight >= 1) {
				return light;
			}
		#endif
			var around = vec3f(0);
			var share_around = 0.0;
		#ifdef LIGHT_PROBES
			for (var i = 0u; i < lights.more.probe_count; i++) {
				let probe = tinyecs_probes[lights.more.first_probe + i];
				let at = tinyecs_in_probe(probe, P);
				let share = tinyecs_share_of_probe(probe, at);
				if (share > 0) {
					around += share * probe.intensity * textureSampleLevel(tinyecs_probe_diffuse, tinyecs_map_sampler, tinyecs_to_probe(probe, P, at, N), probe.layer, 0).rgb;
					share_around += share;
				}
			}
			around /= max(share_around, 1);
		#endif
			around += max(1 - share_around, 0) * lights.more.environment_intensity * textureSampleLevel(tinyecs_diffuse_map, tinyecs_map_sampler, tinyecs_to_environment(N), 0).rgb;
			return light + (1 - weight) * around;
		}
		#endif

		// The share of light that comes back only after it was reflected more than once in the rough of the surface.
		// FssEss is what comes back at once, and Ems what a white surface would lose then.
		fn tinyecs_multiscatter(F0: vec3f, FssEss: vec3f, Ems: f32) -> vec3f {
			// (own) At most 1: above it, as of a metal brighter than white, what is divided by below gets to 0 and less, and the metal black. Bevy has no limit.
			let Favg = min(F0 + (1 - F0) / 21, vec3f(1));
			return FssEss * Favg / (1 - Ems * Favg) * Ems;
		}

		#ifdef ANISOTROPY
		// What is around is not looked up along the highlight: another normal has to do for all of it.
		fn bend_normal_for_anisotropy(straight: LightingInput) -> LightingInput {
			var input = straight;
			let bent = normalize_or_zero(cross(cross(input.Ba, input.V), input.Ba));
			let factor = 1 - input.anisotropy * (1 - input.roughness);
			// Both are of length 1, but may cancel out.
			let N = mix(bent, input.N, factor * factor * factor * factor);
			input.N = select(input.N, normalize(N), dot(N, N) > 0.0001);
			input.R = normalize_or_zero(mix(reflect(-input.V, input.N), input.N, input.roughness * input.roughness));
			return input;
		}
		#endif

		// https://www.jcgt.org/published/0008/01/03/paper.pdf
		#ifdef ANISOTROPY
		fn tinyecs_environment_map_light(straight: LightingInput, perceptual_roughness: f32, occlusion: vec3f, specular_occlusion: f32) -> vec3f {
			let input = bend_normal_for_anisotropy(straight);
		#else
		fn tinyecs_environment_map_light(input: LightingInput, perceptual_roughness: f32, occlusion: vec3f, specular_occlusion: f32) -> vec3f {
		#endif
			if (lights.environment_levels == 0) {
				return vec3f(0);
			}
			// A rough surface mirrors more of what is ahead of it.
			let smoothness = saturate(1 - input.roughness);
			let towards = mix(input.N, input.R, smoothness * (sqrt(smoothness) + input.roughness));
		#ifdef MORE_SURROUNDINGS
			let radiance = tinyecs_radiance(input.P, towards, perceptual_roughness);
		#else
			let level = saturate(perceptual_roughness) * f32(lights.environment_levels - 1);
			// Not between the levels by the sampler: one that does it is anisotropic, and what that makes of a given level is another thing on each graphics API.
			let sharp = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, tinyecs_to_environment(towards), floor(level)).rgb;
			let blurred = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, tinyecs_to_environment(towards), floor(level) + 1).rgb;
			let radiance = mix(sharp, blurred, fract(level));
		#endif
		#ifdef LIGHTMAP
			// That is in the lightmap already.
			let irradiance = vec3f(0);
		#else
		#ifdef MORE_SURROUNDINGS
			let irradiance = tinyecs_irradiance(input.P, input.N);
		#else
			let irradiance = textureSampleLevel(tinyecs_diffuse_map, tinyecs_map_sampler, tinyecs_to_environment(input.N), 0).rgb;
		#endif
		#endif

			// Of each by itself, as the formula is not linear in F0.
			let Ems = 1 - (input.F_ab.x + input.F_ab.y);
			let FssEss_dielectric = EnvBRDFApprox(input.F0_dielectric, input.F_ab) * F90(input.F0);
			let FssEss_metallic = EnvBRDFApprox(input.F0_metallic, input.F_ab) * F90(input.F0);
			let FmsEms_dielectric = tinyecs_multiscatter(input.F0_dielectric, FssEss_dielectric, Ems);
			let FmsEms = mix(FmsEms_dielectric, tinyecs_multiscatter(input.F0_metallic, FssEss_metallic, Ems), input.metallic);
			let kD = input.diffuse_color * (1 - (FssEss_dielectric + FmsEms_dielectric));
		#ifdef CLEARCOAT
			return ((FmsEms + kD) * irradiance * occlusion + mix(FssEss_dielectric, FssEss_metallic, input.metallic) * radiance * specular_occlusion * input.below_clearcoat)
				* input.below_clearcoat * lights.environment_intensity;
		#else
			return ((FmsEms + kD) * irradiance * occlusion + mix(FssEss_dielectric, FssEss_metallic, input.metallic) * radiance * specular_occlusion) * lights.environment_intensity;
		#endif
		}

		#ifdef CLEARCOAT
		// What the clearcoat mirrors of the surroundings.
		fn tinyecs_clearcoat_environment(input: LightingInput, perceptual_roughness: f32) -> vec3f {
			if (lights.environment_levels == 0) {
				return vec3f(0);
			}
			let smoothness = saturate(1 - input.clearcoat_roughness);
			let R = reflect(-input.V, input.clearcoat_N);
		#ifdef MORE_SURROUNDINGS
			let towards = mix(input.clearcoat_N, R, smoothness * (sqrt(smoothness) + input.clearcoat_roughness));
			return tinyecs_radiance(input.P, towards, perceptual_roughness) * (1 - input.below_clearcoat);
		#else
			let towards = tinyecs_to_environment(mix(input.clearcoat_N, R, smoothness * (sqrt(smoothness) + input.clearcoat_roughness)));
			let level = saturate(perceptual_roughness) * f32(lights.environment_levels - 1);
			let sharp = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, towards, floor(level)).rgb;
			let blurred = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, towards, floor(level) + 1).rgb;
			return mix(sharp, blurred, fract(level)) * (1 - input.below_clearcoat) * lights.environment_intensity;
		#endif
		}
		#endif

		#ifdef DIFFUSE_TRANSMISSION
		// Of white light from L, what comes out on the side of the camera: the surface seen from behind, as rough as can be.
		fn tinyecs_diffuse_through(input: LightingInput, L: vec3f) -> f32 {
			// Without the half vector, which is none when the light is where the eye is: the square of its cosine is (1 - LdotV) / 2.
			let NdotL = saturate(dot(-input.N, L));
			return F_Schlick(1, 1.5 - dot(L, input.V), NdotL) * NdotL * 0.31830989;
		}

		// Shadows are left out, as in Bevy: the surface itself would cast them.
		fn tinyecs_light_through(input: LightingInput, thickness: f32, cluster: tinyecs_Cluster) -> vec3f {
			let P = input.P - input.N * thickness;
			var light = EnvBRDFApprox(vec3f(1), F_AB(1, 1)) * lights.ambient_color;
			for (var index = cluster.first; index < cluster.first + cluster.casters + cluster.others; index++) {
				let point = tinyecs_points[tinyecs_light_indices[index]];
				let light_to_frag = point.position - P;
				let distance_square = dot(light_to_frag, light_to_frag);
				let L = light_to_frag / max(sqrt(distance_square), 0.0001);
				let cone = saturate(dot(point.direction, -L) * point.cone_scale + point.cone_offset);
				light += tinyecs_diffuse_through(input, L) * point.color * getDistanceAttenuation(distance_square, point.inverse_square_range) * cone * cone;
			}
			for (var i = 0u; i < lights.directional_count; i++) {
		#ifdef ATMOSPHERE
				light += tinyecs_diffuse_through(input, lights.directional[i].direction_to_light) * lights.directional[i].color * tinyecs_sun_through_air(i, input.P);
		#else
				light += tinyecs_diffuse_through(input, lights.directional[i].direction_to_light) * lights.directional[i].color;
		#endif
			}
			if (lights.environment_levels != 0) {
				// What tinyecs_environment_map_light gives with the F0 of 1 and the F_ab of 0.1 that Bevy takes here.
		#ifdef MORE_SURROUNDINGS
				light += 0.8 * tinyecs_irradiance(input.P, -input.N);
		#else
				light += 0.8 * textureSampleLevel(tinyecs_diffuse_map, tinyecs_map_sampler, tinyecs_to_environment(-input.N), 0).rgb * lights.environment_intensity;
		#endif
			}
			return light;
		}
		#endif

		#ifdef SPECULAR_TRANSMISSION
		// transmission.wesl of bevy_pbr/src and interleaved_gradient_noise and SPIRAL_OFFSET of its utils.wesl. Written anew.
		// (own) What is in front of the surface is not left out where there is a prepass.
		fn tinyecs_picture_behind(place: vec2f, blur: f32, taps: u32, pixel: vec2f, frame: f32) -> vec4f {
			let size = vec2f(textureDimensions(tinyecs_behind));
			let spirals = ceil(f32(taps) / 8);
			let at = pixel + 5.588238 * frame;
			let noise = fract(52.9829189 * fract(dot(at, vec2f(0.06711056, 0.00583715))));
			// Each second pixel a little less.
			let checkered = blur * (1 - 0.1 * ((floor(pixel.x) + floor(pixel.y) + frame) % 2));
			let brightest = saturate(blur / 2);
			// Those next to each other in the list lie on both sides of the middle, also with 4 of them.
			var offsets = array<vec2f, 8>(vec2f(-0.7071, 0.7071), vec2f(0.5303, 0.5303), vec2f(0.3536, -0.3536), vec2f(-0.1768, -0.1768), vec2f(0, -0.875), vec2f(-0.625, 0), vec2f(0, 0.375), vec2f(0.125, 0));
			var sum = vec4f(0);
			for (var i = 0u; i < taps; i++) {
				let spiral = f32(i / 8);
				let angle = (noise + spiral / spirals) * 6.2831853;
				let turn = vec2f(cos(angle), sin(angle));
				let offset = offsets[i % 8] * (1 - 0.5 * (spiral + 1) / spirals);
				let turned = vec2f(turn.x * offset.x - turn.y * offset.y, turn.y * offset.x + turn.x * offset.y) * vec2f(1, size.x / size.y);
				var found = textureSampleLevel(tinyecs_behind, tinyecs_tone_sampler, place + turned * checkered, 0);
				// Else one very bright pixel shows as a pattern of dots.
				found = vec4f(min(found.rgb, normalize_or_zero(found.rgb) / max(brightest, 0.000001)), found.a);
				sum += found;
			}
			return sum / f32(taps);
		}

		// How much of what lies behind the picture is seen through the surface: of what another camera drew, where this one has drawn nothing.
		var<private> tinyecs_seen_through: vec3f;

		// What is seen through the surface, on the way of a ray that is bent where it goes in. Without a picture there, that of the surroundings.
		fn tinyecs_specular_through(input: LightingInput, perceptual_roughness: f32, ior: f32, thickness: f32, pixel: vec2f) -> vec3f {
			let T = refract(-input.V, input.N, 1 / ior);
			let exit = view.clip_from_world * vec4f(input.P + T * thickness, 1);
			let place = exit.xy / max(exit.w, 0.0001) * vec2f(0.5, -0.5) + 0.5;
			let share = 1 - fresnel(input.F0, saturate(dot(-input.N, T)));
			var light = vec3f(0);
			if (lights.environment_levels != 0) {
				// As tinyecs_environment_map_light with the F0 of 1 and the F_ab of 0.1 that Bevy takes here.
				let smoothness = saturate(1 - input.roughness);
				let R = -normalize(input.V - T * thickness);
		#ifdef MORE_SURROUNDINGS
				light = 0.2 * tinyecs_radiance(input.P, mix(-input.N, R, smoothness * (sqrt(smoothness) + input.roughness)), perceptual_roughness);
		#else
				let towards = tinyecs_to_environment(mix(-input.N, R, smoothness * (sqrt(smoothness) + input.roughness)));
				let level = saturate(perceptual_roughness) * f32(lights.environment_levels - 1);
				let sharp = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, towards, floor(level)).rgb;
				let blurred = textureSampleLevel(tinyecs_specular_map, tinyecs_map_sampler, towards, floor(level) + 1).rgb;
				light = 0.2 * mix(sharp, blurred, fract(level)) * lights.environment_intensity;
		#endif
			}
			let taps = lights.transmission & 255;
			if (taps != 0) {
				// What bends no light does not spread it either.
				let rough = perceptual_roughness * saturate(2 * ior - 2);
				let depth = max(-(view.view_from_world * vec4f(input.P, 1)).z, 0.0001);
				var behind = tinyecs_picture_behind(place, rough * rough / depth, select(taps, 1u, rough == 0), pixel, f32(lights.transmission >> 8));
				if (view.tonemapping != 0) {
					// Back to light, about: the curve comes once more at the end.
					let shown = length(tinyecs_tone_mapping(view.tonemapping, vec4f(behind.rgb, 1), tinyecs_tone_table, tinyecs_tone_sampler).rgb);
					behind = vec4f(behind.rgb * select(1.0, length(behind.rgb) / shown, shown > 0), behind.a);
				}
				// (own) Its colours have the alpha in them. Bevy multiplies by it once more.
				light = light * (1 - behind.a) + behind.rgb / view.exposure;
				if (lights.environment_levels == 0) {
					tinyecs_seen_through = share * (1 - behind.a);
				}
			}
			return light * share;
		}
		#endif

		// How much light of each sun gets to the surface: looked up once, for its light and for the fog.
		var<private> tinyecs_sun_shadows: vec4f;
		var<private> tinyecs_has_sun_shadows: bool = false;

		fn tinyecs_look_up_suns(in: PbrInput, is_lit: bool) {
		#ifdef ADD
			// It gets no glow.
			var is_needed = false;
		#else
			var is_needed = any(lights.fog_sun_color != vec3f(0));
		#endif
		#ifdef NOT_SHADOW_RECEIVER
			// Its light has no shadows, but the fog before it has them, as in Bevy. in.fog may be another by the time that comes.
		#else
			is_needed = is_lit || (in.fog && is_needed);
		#endif
			tinyecs_sun_shadows = vec4f(1);
			tinyecs_has_sun_shadows = true;
			if (is_needed) {
				let P = in.world_position.xyz;
				let world_normal = normalize_or_zero(in.world_normal);
				let depth = -(view.view_from_world * vec4f(P, 1)).z;
				for (var i = 0u; i < lights.directional_count; i++) {
					if (lights.directional[i].cascade_count > 0) {
						// Not written by an index: the compiler of Direct3D may unroll the loop for that.
						tinyecs_sun_shadows = select(tinyecs_sun_shadows, vec4f(fetch_directional_shadow(i, P, world_normal, depth)), vec4u(i) == vec4u(0, 1, 2, 3));
					}
				}
			}
		}

		fn apply_pbr_lighting(in: PbrInput) -> vec4f {
			tinyecs_look_up_suns(in, true);
			return tinyecs_lighting(in);
		}

		// What is hidden from the sky is lit by what hides it, in its own colour: by Jimenez and others.
		fn tinyecs_multibounce(visibility: f32, color: vec3f) -> vec3f {
			let a = 2.0404 * color - 0.3324;
			let b = -4.7951 * color + 0.6417;
			let k = 2.7552 * color + 0.6903;
			return max(vec3f(visibility), ((visibility * a + b) * visibility + k) * visibility);
		}

		// After tinyecs_look_up_suns.
		fn tinyecs_lighting(in: PbrInput) -> vec4f {
			let base_color = in.material.base_color;
			let metallic = in.material.metallic;
			let NdotV = clamp(dot(in.N, in.V), 0.0001, 1.0);
			var input: LightingInput;
			input.N = in.N;
			input.V = in.V;
			input.P = in.world_position.xyz;
			input.R = reflect(-in.V, in.N);
			input.NdotV = NdotV;
			input.roughness = perceptualRoughnessToRoughness(in.material.perceptual_roughness);
			input.diffuse_color = base_color.rgb * (1 - metallic);
			input.F0_dielectric = 0.16 * in.material.reflectance * in.material.reflectance;
			input.F0_metallic = base_color.rgb;
			input.metallic = metallic;
			input.F0 = mix(input.F0_dielectric, input.F0_metallic, metallic);
			input.F_ab = F_AB(in.material.perceptual_roughness, NdotV);
		#ifdef CLEARCOAT
			input.clearcoat = in.material.clearcoat;
			input.clearcoat_N = in.clearcoat_N;
			input.clearcoat_NdotV = clamp(dot(in.clearcoat_N, in.V), 0.0001, 1.0);
			input.clearcoat_roughness = perceptualRoughnessToRoughness(in.material.clearcoat_perceptual_roughness);
			input.below_clearcoat = 1 - F_Schlick(0.04, 1, input.clearcoat_NdotV) * in.material.clearcoat;
		#endif
		#ifdef ANISOTROPY
			// (own) At a right angle to the normal that is lit, also when a normal map tilts that.
			var along = in.anisotropy_T - in.N * dot(in.N, in.anisotropy_T);
			input.anisotropy = in.material.anisotropy_strength;
			if (dot(along, along) < 1e-6) {
				// Of a mesh without tangents: nowhere.
				input.anisotropy = 0;
				along = cross(in.N, select(vec3f(1, 0, 0), vec3f(0, 1, 0), abs(in.N.x) > 0.7));
			}
			input.Ta = normalize(along);
			input.Ba = cross(in.N, input.Ta);
		#endif

		#ifdef TRANSMISSION
			let through = in.material.specular_transmission;
			input.diffuse_color *= (1 - through) * (1 - in.material.diffuse_transmission);
		#endif

			let world_normal = normalize_or_zero(in.world_normal);
			var visibility = 1.0;
		#ifdef SCREEN_SPACE_REFLECTIONS
			var reflected = vec4f(0);
		#endif
			// A material may leave its place out.
			if (in.world_position.w != 0) {
		#ifdef NO_OCCLUSION
		#else
		#ifdef SCREEN_SPACE_REFLECTIONS
		#ifdef OPAQUE
				reflected = tinyecs_reflected(input.P, in.material.perceptual_roughness);
		#endif
		#ifdef MASK
				reflected = tinyecs_reflected(input.P, in.material.perceptual_roughness);
		#endif
		#endif
		#ifdef OPAQUE
				visibility = tinyecs_occlusion(input.P);
		#endif
		#ifdef MASK
				visibility = tinyecs_occlusion(input.P);
		#endif
		#endif
			}
			var diffuse_occlusion = in.diffuse_occlusion;
			var specular_occlusion = 1.0;
			if (visibility < 1) {
				diffuse_occlusion = min(diffuse_occlusion, tinyecs_multibounce(visibility, base_color.rgb));
				// By Lagarde and de Rousiers.
				specular_occlusion = saturate(pow(NdotV + visibility, exp2(-16 * input.roughness - 1)) - 1 + visibility);
			}
		#ifdef SCREEN_SPACE_REFLECTIONS
			// It takes the place of what is around, and of nothing else that this dims.
			let mirrors = specular_occlusion;
			specular_occlusion *= 1 - reflected.a;
		#endif
			var light = ambient_light(input, diffuse_occlusion) + tinyecs_environment_map_light(input, in.material.perceptual_roughness, diffuse_occlusion, specular_occlusion);
		#ifdef SCREEN_SPACE_REFLECTIONS
			specular_occlusion = mirrors;
			var mirrored = reflected.rgb / view.exposure * mirrors * F90(input.F0)
				* mix(EnvBRDFApprox(input.F0_dielectric, input.F_ab), EnvBRDFApprox(input.F0_metallic, input.F_ab), input.metallic);
		#ifdef CLEARCOAT
			mirrored *= input.below_clearcoat * input.below_clearcoat;
		#endif
			light += mirrored;
		#endif
		#ifdef CLEARCOAT
			light += tinyecs_clearcoat_environment(input, in.material.clearcoat_perceptual_roughness) * specular_occlusion;
		#endif
		#ifdef LIGHTMAP
		#ifdef CLEARCOAT
			// (own) As the light of the surroundings, whose place it takes. In Bevy a clearcoat takes nothing from it.
			light += in.lightmap_light * input.diffuse_color * input.below_clearcoat;
		#else
			light += in.lightmap_light * input.diffuse_color;
		#endif
		#endif
			let cluster = tinyecs_clusters[tinyecs_cluster_of(in.world_position)];
		#ifdef TRANSMISSION
			var transmitted = vec3f(0);
		#ifdef DIFFUSE_TRANSMISSION
			transmitted += tinyecs_light_through(input, in.material.thickness, cluster) * base_color.rgb * (1 - metallic) * (1 - through) * in.material.diffuse_transmission;
		#endif
		#ifdef SPECULAR_TRANSMISSION
			transmitted += tinyecs_specular_through(input, in.material.perceptual_roughness, in.material.ior, in.material.thickness, in.tinyecs_pixel) * base_color.rgb * through;
		#endif
			var left = exp(-in.material.absorption * in.material.thickness);
		#ifdef CLEARCOAT
			// (own) As KHR_materials_clearcoat has it. In Bevy a clearcoat takes nothing from what comes through.
			left *= input.below_clearcoat;
		#endif
			light += transmitted * left;
		#ifdef SPECULAR_TRANSMISSION
			tinyecs_seen_through *= base_color.rgb * through * left;
		#endif
		#endif
			let first_other = cluster.first + cluster.casters;
			var index = cluster.first;
		#ifdef NOT_SHADOW_RECEIVER
		#else
			// A loop of their own: with the lookups in the loop of all lights Direct3D is much slower.
			for (; index < first_other; index++) {
				let point = tinyecs_points[tinyecs_light_indices[index]];
				var shone = point_light(point, input);
				if (point.cone_scale == 0) {
					shone *= fetch_point_shadow(point, input.P, world_normal);
				} else {
					shone *= fetch_spot_shadow(point, input.P, world_normal);
				}
				light += shone;
			}
		#endif
			for (; index < first_other + cluster.others; index++) {
				light += point_light(tinyecs_points[tinyecs_light_indices[index]], input);
			}
			for (var i = 0u; i < lights.directional_count; i++) {
				var shone = directional_light(i, input);
		#ifdef NOT_SHADOW_RECEIVER
		#else
				shone *= tinyecs_sun_shadows[i];
		#endif
		#ifdef ATMOSPHERE
				shone *= tinyecs_sun_through_air(i, input.P);
		#endif
				light += shone;
			}
		#ifdef RECT_LIGHTS
			light += tinyecs_rect_lights(input, in.material.perceptual_roughness);
		#endif
		#ifdef CLEARCOAT
			let emissive = in.material.emissive.rgb * base_color.a * mix(1.0, view.exposure, in.material.emissive.a) * input.below_clearcoat;
		#else
			let emissive = in.material.emissive.rgb * base_color.a * mix(1.0, view.exposure, in.material.emissive.a);
		#endif
			return vec4f(view.exposure * light + emissive, base_color.a);
		}

		fn tone_mapping(in: vec4f) -> vec4f {
			return tinyecs_tone_mapping(view.tonemapping, in, tinyecs_tone_table, tinyecs_tone_sampler);
		}

		// The light of the suns that fog sends to the camera, where that looks along a direction. Of a surface in the shadow of a sun there is none of that sun.
		fn tinyecs_fog_scattering(in: PbrInput, direction: vec3f) -> vec3f {
			var light = vec3f(0);
			if (all(lights.fog_sun_color == vec3f(0))) {
				return light;
			}
			if (!tinyecs_has_sun_shadows) {
				// Of a material that does its own lighting. It may not say what its normal is: towards the camera, as Bevy has it for all.
				var facing = in;
				facing.world_normal = -direction;
				tinyecs_look_up_suns(facing, false);
			}
			for (var i = 0u; i < lights.directional_count; i++) {
				let ahead = dot(direction, lights.directional[i].direction_to_light);
				if (ahead > 0) {
		#ifdef ATMOSPHERE
					light += pow(ahead, lights.fog_sun_exponent) * tinyecs_sun_shadows[i] * lights.directional[i].color * tinyecs_sun_through_air(i, in.world_position.xyz);
		#else
					light += pow(ahead, lights.fog_sun_exponent) * tinyecs_sun_shadows[i] * lights.directional[i].color;
		#endif
				}
			}
			// Only for here: the next call may be for another place.
			tinyecs_has_sun_shadows = false;
			// Infinity times a colour without red would be no number.
			return tinyecs_limited(light * view.exposure, view.tonemapping) * lights.fog_sun_color;
		}

		// Light on its way through the fog. The alpha is that of the surface.
		fn tinyecs_fog(in: PbrInput, light: vec3f, alpha: f32) -> vec3f {
			let way = in.world_position.xyz - view.world_position;
			let distance = length(way);
			var lost = vec3f(saturate((distance - lights.fog_extinction.x) * lights.fog_extinction.y));
			var added = lost;
			if (lights.fog_mode == 2) {
				lost = 1 - exp(-distance * lights.fog_extinction);
				added = 1 - exp(-distance * lights.fog_inscattering);
			} else if (lights.fog_mode == 3) {
				let thickness = distance * lights.fog_extinction;
				lost = 1 - exp(-thickness * thickness);
				added = lost;
			}
			let left = light * (1 - lost * lights.fog_color.a);
		#ifdef SPECULAR_TRANSMISSION
			tinyecs_seen_through *= 1 - lost * lights.fog_color.a;
		#endif
			// Only as much fog as there is surface: it would glow where nothing is.
		#ifdef ADD
			return left;
		#else
			let fog = (lights.fog_color.rgb + tinyecs_fog_scattering(in, normalize_or_zero(way))) * added * lights.fog_color.a;
		#ifdef PREMULTIPLIED
			return left + fog * saturate(alpha);
		#else
			return left + fog;
		#endif
		#endif
		}

		fn main_pass_post_lighting_processing(in: PbrInput, color: vec4f) -> vec4f {
			var light = tinyecs_limited(color.rgb, view.tonemapping);
			if (lights.fog_mode != 0 && in.fog && in.world_position.w != 0) {
				light = tinyecs_limited(tinyecs_fog(in, light, color.a), view.tonemapping);
			}
		#ifdef ATMOSPHERE
			if (lights.more.air_scale != 0 && in.fog && in.world_position.w != 0) {
				light = tinyecs_limited(tinyecs_through_air(in, light, color.a), view.tonemapping);
			}
		#endif
		#ifdef SPECULAR_TRANSMISSION
			var shown = apply_alpha_mode(tone_mapping(vec4f(light, color.a)));
			// Of what blends, what is behind it is there already.
		#ifdef OPAQUE
			shown.a -= dot(tinyecs_seen_through, vec3f(1.0 / 3));
		#endif
		#ifdef MASK
			shown.a -= dot(tinyecs_seen_through, vec3f(1.0 / 3));
		#endif
			return shown;
		#else
			return apply_alpha_mode(tone_mapping(vec4f(light, color.a)));
		#endif
		}
		""";

	// What both shaders of a StandardMaterial have: the holes and the normals are the same in the prepass. Each has a mip_bias().
	private const string StandardSurface = """

		struct StandardMaterialUniform {
			base_color: vec4f,
			emissive: vec4f,
			reflectance: vec3f,
			perceptual_roughness: f32,
			uv_transform: mat3x2f,
			metallic: f32,
			flags: u32,
		}
		const UNLIT = 1u;
		const DOUBLE_SIDED = 2u;
		const NORMAL_MAP = 4u;
		const FLIP_NORMAL_MAP_Y = 8u;
		const FOG = 16u;

		@group(2) @binding(0) var<uniform> material: StandardMaterialUniform;
		@group(2) @binding(1) var base_color_texture: texture_2d<f32>;
		@group(2) @binding(2) var base_color_sampler: sampler;
		@group(2) @binding(9) var normal_map_texture: texture_2d<f32>;
		@group(2) @binding(10) var normal_map_sampler: sampler;
		#ifdef MORE_OF_IT
		struct MoreOfIt {
			clearcoat: f32,
			clearcoat_perceptual_roughness: f32,
			// The cosine and the sine of its rotation.
			anisotropy_direction: vec2f,
			anisotropy_strength: f32,
			parallax_depth_scale: f32,
			max_parallax_layer_count: f32,
			max_relief_mapping_search_steps: u32,
			diffuse_transmission: f32,
			specular_transmission: f32,
			thickness: f32,
			ior: f32,
			absorption: vec3f,
			lightmap_exposure: f32,
		}
		@group(2) @binding(11) var<uniform> more: MoreOfIt;
		#endif

		fn is_set(flag: u32) -> bool {
			return (material.flags & flag) != 0;
		}

		// Not normalised: normal maps are made for the normals and tangents as they are between the vertices.
		fn surface_normal(in: VertexOutput, uv: vec2f) -> vec3f {
			let normal = in.world_normal;
			if (is_set(NORMAL_MAP)) {
				var tilt = textureSampleBias(normal_map_texture, normal_map_sampler, uv, mip_bias()).xyz * 2 - 1;
				if (is_set(FLIP_NORMAL_MAP_Y)) {
					tilt.y = -tilt.y;
				}
				// The tangents of a mesh without any are zero.
				if (any(in.world_tangent.xyz != vec3f(0))) {
					return tilt.x * in.world_tangent.xyz + tilt.y * in.world_tangent.w * cross(normal, in.world_tangent.xyz) + tilt.z * normal;
				}
			}
			return normal;
		}

		#ifdef DEPTH_MAP
		// parallax_mapping.wesl of Bevy 0.20 (MIT or Apache-2.0, bevy.org), after https://web.archive.org/web/20150419215321/http://sunandblackcat.com/tipFullView.php?l=eng&topicid=28. Written anew.
		@group(2) @binding(20) var depth_map_texture: texture_2d<f32>;
		@group(2) @binding(21) var depth_map_sampler: sampler;

		// 0 is the surface of the mesh, 1 as deep as it gets. Of a loop, so without the levels that need the neighbours of a pixel.
		fn sample_depth_map(uv: vec2f) -> f32 {
			return textureSampleLevel(depth_map_texture, depth_map_sampler, uv, 0).r;
		}

		// Where the ray from the camera through a point of the mesh meets the surface that lies as deep under it as the depth map says.
		fn parallaxed_uv(in: VertexOutput, original_uv: vec2f) -> vec2f {
			let N = normalize_or_zero(in.world_normal);
			let T = normalize_or_zero(in.world_tangent.xyz);
			// From the camera, in the space of the texture.
			let V = -tinyecs_to_camera(in.world_position.xyz);
			let Vt = vec3f(dot(V, T), dot(V, in.world_tangent.w * cross(N, T)), dot(V, N));
			let steepness = max(abs(Vt.z), 0.0001);
			// Without tangents there is no such space.
			if (more.max_parallax_layer_count < 1 || all(T == vec3f(0))) {
				return original_uv;
			}
			// The flatter the ray, the more of them it goes through.
			let layer_count = mix(more.max_parallax_layer_count, 1, steepness);
			let layer_depth = 1 / layer_count;
			// (own) Turned and mirrored as the texture is. Its size does not count, as in Bevy: the depth is in widths of the texture.
			let across = material.uv_transform[0] / max(length(material.uv_transform[0]), 0.000001);
			let down = material.uv_transform[1] / max(length(material.uv_transform[1]), 0.000001);
			var delta_uv = more.parallax_depth_scale * layer_depth * (across * Vt.x - down * Vt.y) / steepness;
			var uv = original_uv;
			var current_layer_depth = 0.0;
			var texture_depth = sample_depth_map(uv);
			for (var i = 0; texture_depth > current_layer_depth && i <= i32(layer_count); i++) {
				current_layer_depth += layer_depth;
				uv += delta_uv;
				texture_depth = sample_depth_map(uv);
			}
		#ifdef RELIEF_MAPPING
			// By halves, from the middle of the last layer.
			delta_uv *= 0.5;
			var delta_depth = 0.5 * layer_depth;
			uv -= delta_uv;
			current_layer_depth -= delta_depth;
			for (var i = 0u; i < more.max_relief_mapping_search_steps; i++) {
				texture_depth = sample_depth_map(uv);
				delta_uv *= 0.5;
				delta_depth *= 0.5;
				let side = select(-1.0, 1.0, texture_depth > current_layer_depth);
				uv += side * delta_uv;
				current_layer_depth += side * delta_depth;
			}
		#else
			// As if the surface were straight between the two last places.
			let previous_uv = uv - delta_uv;
			let next_depth = texture_depth - current_layer_depth;
			let previous_depth = sample_depth_map(previous_uv) - current_layer_depth + layer_depth;
			// 0 only where both are on the surface.
			let between = next_depth - previous_depth;
			if (between != 0) {
				uv = mix(uv, previous_uv, next_depth / between);
			}
		#endif
			return uv;
		}
		#endif

		""";

	/// <summary>Of a <see cref="StandardMaterial"/>: its shadow when it is not opaque, and its prepass.</summary>
	public const string StandardPrepass = "#import tinyecs::mesh3d" + StandardSurface + """
		fn mip_bias() -> f32 {
		#ifdef PREPASS
			return tinyecs_prepass.mip_bias;
		#else
			return 0;
		#endif
		}

		@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
		#ifdef DEPTH_MAP
			var uv = material.uv_transform * vec3f(in.uv, 1);
		#ifdef PREPASS
			// The same holes as in the picture. A light looks from elsewhere.
			uv = parallaxed_uv(in, uv);
		#endif
		#else
			let uv = material.uv_transform * vec3f(in.uv, 1);
		#endif
			prepass_alpha_discard(material.base_color * in.color * textureSampleBias(base_color_texture, base_color_sampler, uv, mip_bias()));
		#ifdef PREPASS
			return tinyecs_prepass_output(in, surface_normal(in, uv));
		#else
			return tinyecs_prepass_output(in, in.world_normal);
		#endif
		}
		""";

	/// <summary>Of <see cref="StandardMaterial"/>.</summary>
	public const string Standard = "#import tinyecs::pbr" + StandardSurface + """
		#ifdef FORWARD_DECAL
		#import tinyecs::decal_depth
		@group(2) @binding(32) var<uniform> inverse_depth_fade: f32;

		// forward_decal.wesl of Bevy 0.20 (MIT or Apache-2.0, bevy.org), after a talk of Bart Wronski: moves a point of the square to what lies under it.
		// (own) By the change from pixel to pixel, so that a square of any size and shape fits, and with nothing beyond its edges.
		fn lay_down(on_square: VertexOutput) -> VertexOutput {
			var in = on_square;
			let across = dpdx(in.world_position.xyz);
			let down = dpdy(in.world_position.xyz);
			let uv_across = dpdx(in.uv);
			let uv_down = dpdy(in.uv);
		#ifdef SCENE_DEPTH
			let way = tinyecs_to_scene(in.world_position.xyz, in.position.xy);
			let normal = cross(across, down);
			let squared = max(dot(normal, normal), 1e-30);
			in.uv += (uv_across * dot(cross(way, down), normal) + uv_down * dot(cross(across, way), normal)) / squared;
			in.world_position += vec4f(way, 0);
			let height = abs(dot(way, normal)) / sqrt(squared);
			in.color.a *= select(0.0, saturate(1 - height * inverse_depth_fade), all(in.uv >= vec2f(0)) && all(in.uv <= vec2f(1)));
		#else
			in.color.a = 0;
		#endif
			return in;
		}
		#endif
		@group(2) @binding(3) var metallic_roughness_texture: texture_2d<f32>;
		@group(2) @binding(4) var metallic_roughness_sampler: sampler;
		@group(2) @binding(5) var emissive_texture: texture_2d<f32>;
		@group(2) @binding(6) var emissive_sampler: sampler;
		@group(2) @binding(7) var occlusion_texture: texture_2d<f32>;
		@group(2) @binding(8) var occlusion_sampler: sampler;

		#ifdef CLEARCOAT_TEXTURE
		@group(2) @binding(12) var clearcoat_texture: texture_2d<f32>;
		@group(2) @binding(13) var clearcoat_sampler: sampler;
		#endif
		#ifdef CLEARCOAT_ROUGHNESS_TEXTURE
		@group(2) @binding(14) var clearcoat_roughness_texture: texture_2d<f32>;
		@group(2) @binding(15) var clearcoat_roughness_sampler: sampler;
		#endif
		#ifdef CLEARCOAT_NORMAL_MAP
		@group(2) @binding(16) var clearcoat_normal_texture: texture_2d<f32>;
		@group(2) @binding(17) var clearcoat_normal_sampler: sampler;
		#endif
		#ifdef ANISOTROPY_TEXTURE
		@group(2) @binding(18) var anisotropy_texture: texture_2d<f32>;
		@group(2) @binding(19) var anisotropy_sampler: sampler;
		#endif

		#ifdef DIFFUSE_TRANSMISSION_TEXTURE
		@group(2) @binding(22) var diffuse_transmission_texture: texture_2d<f32>;
		@group(2) @binding(23) var diffuse_transmission_sampler: sampler;
		#endif
		#ifdef SPECULAR_TRANSMISSION_TEXTURE
		@group(2) @binding(24) var specular_transmission_texture: texture_2d<f32>;
		@group(2) @binding(25) var specular_transmission_sampler: sampler;
		#endif
		#ifdef THICKNESS_TEXTURE
		@group(2) @binding(26) var thickness_texture: texture_2d<f32>;
		@group(2) @binding(27) var thickness_sampler: sampler;
		#endif
		#ifdef SPECULAR_TEXTURE
		@group(2) @binding(28) var specular_texture: texture_2d<f32>;
		@group(2) @binding(29) var specular_sampler: sampler;
		#endif
		#ifdef SPECULAR_TINT_TEXTURE
		@group(2) @binding(30) var specular_tint_texture: texture_2d<f32>;
		@group(2) @binding(31) var specular_tint_sampler: sampler;
		#endif

		fn mip_bias() -> f32 {
			return lights.mip_bias;
		}

		#ifdef FORWARD_DECAL
		@fragment fn fragment(on_square: VertexOutput, @builtin(front_facing) is_front: bool) -> @location(0) vec4f {
			let in = lay_down(on_square);
		#else
		@fragment fn fragment(in: VertexOutput, @builtin(front_facing) is_front: bool) -> @location(0) vec4f {
		#endif
		#ifdef VISIBILITY_RANGE_DITHER
			tinyecs_visibility_range_dither(in);
		#endif
		#ifdef DEPTH_MAP
			let uv = parallaxed_uv(in, material.uv_transform * vec3f(in.uv, 1));
		#else
			let uv = material.uv_transform * vec3f(in.uv, 1);
		#endif
			let base_color = material.base_color * in.color * textureSampleBias(base_color_texture, base_color_sampler, uv, mip_bias());
			var pbr_input = pbr_input_new();
			pbr_input.world_position = in.world_position;
			pbr_input.fog = is_set(FOG);
			let side = select(1.0, -1.0, is_set(DOUBLE_SIDED) && !is_front);
			pbr_input.world_normal = in.world_normal * side;
			let is_lit = !is_set(UNLIT);
			var color = base_color;
			if (is_lit) {
				let metallic_roughness = textureSampleBias(metallic_roughness_texture, metallic_roughness_sampler, uv, mip_bias());
				pbr_input.material.perceptual_roughness = material.perceptual_roughness * metallic_roughness.g;
				pbr_input.material.metallic = material.metallic * metallic_roughness.b;
				pbr_input.material.reflectance = material.reflectance;
		#ifdef SPECULAR_TEXTURE
				pbr_input.material.reflectance *= textureSampleBias(specular_texture, specular_sampler, uv, mip_bias()).a;
		#endif
		#ifdef SPECULAR_TINT_TEXTURE
				pbr_input.material.reflectance *= textureSampleBias(specular_tint_texture, specular_tint_sampler, uv, mip_bias()).rgb;
		#endif
				pbr_input.material.emissive = material.emissive * vec4f(textureSampleBias(emissive_texture, emissive_sampler, uv, mip_bias()).rgb, 1);
				pbr_input.diffuse_occlusion = vec3f(textureSampleBias(occlusion_texture, occlusion_sampler, uv, mip_bias()).r);
				pbr_input.V = calculate_view(in.world_position);

				let normal = surface_normal(in, uv);
				// At the tip of a cone there is none: as if it faced the camera.
				pbr_input.N = select(pbr_input.V, normalize(normal) * side, dot(normal, normal) > 0);
		#ifdef CLEARCOAT
				pbr_input.material.clearcoat = more.clearcoat;
				pbr_input.material.clearcoat_perceptual_roughness = more.clearcoat_perceptual_roughness;
		#ifdef CLEARCOAT_TEXTURE
				pbr_input.material.clearcoat *= textureSampleBias(clearcoat_texture, clearcoat_sampler, uv, mip_bias()).r;
		#endif
		#ifdef CLEARCOAT_ROUGHNESS_TEXTURE
				pbr_input.material.clearcoat_perceptual_roughness *= textureSampleBias(clearcoat_roughness_texture, clearcoat_roughness_sampler, uv, mip_bias()).g;
		#endif
				// Of the mesh, not of the normal map: what is under a clearcoat does not show in it.
				var clearcoat_normal = in.world_normal;
		#ifdef CLEARCOAT_NORMAL_MAP
				if (any(in.world_tangent.xyz != vec3f(0))) {
					var tilt = textureSampleBias(clearcoat_normal_texture, clearcoat_normal_sampler, uv, mip_bias()).xyz * 2 - 1;
					tilt.y *= select(1.0, -1.0, is_set(FLIP_NORMAL_MAP_Y));
					clearcoat_normal = tilt.x * in.world_tangent.xyz + tilt.y * in.world_tangent.w * cross(in.world_normal, in.world_tangent.xyz) + tilt.z * in.world_normal;
				}
		#endif
				pbr_input.clearcoat_N = select(pbr_input.V, normalize(clearcoat_normal) * side, dot(clearcoat_normal, clearcoat_normal) > 0);
		#endif
		#ifdef ANISOTROPY
				pbr_input.material.anisotropy_strength = more.anisotropy_strength;
				var direction = more.anisotropy_direction;
		#ifdef ANISOTROPY_TEXTURE
				let anisotropy = textureSampleBias(anisotropy_texture, anisotropy_sampler, uv, mip_bias()).rgb;
				let turned = anisotropy.rg * 2 - 1;
				direction = vec2f(direction.x * turned.x - direction.y * turned.y, direction.y * turned.x + direction.x * turned.y);
				pbr_input.material.anisotropy_strength *= anisotropy.b;
		#endif
				pbr_input.anisotropy_T = direction.x * in.world_tangent.xyz + direction.y * in.world_tangent.w * cross(in.world_normal, in.world_tangent.xyz);
		#endif
		#ifdef TRANSMISSION
				pbr_input.material.diffuse_transmission = more.diffuse_transmission;
				pbr_input.material.specular_transmission = more.specular_transmission;
				pbr_input.material.thickness = more.thickness * in.tinyecs_scale;
				pbr_input.material.ior = more.ior;
				pbr_input.material.absorption = more.absorption;
		#ifdef DIFFUSE_TRANSMISSION_TEXTURE
				pbr_input.material.diffuse_transmission *= textureSampleBias(diffuse_transmission_texture, diffuse_transmission_sampler, uv, mip_bias()).a;
		#endif
		#ifdef SPECULAR_TRANSMISSION_TEXTURE
				pbr_input.material.specular_transmission *= textureSampleBias(specular_transmission_texture, specular_transmission_sampler, uv, mip_bias()).r;
		#endif
		#ifdef THICKNESS_TEXTURE
				pbr_input.material.thickness *= textureSampleBias(thickness_texture, thickness_sampler, uv, mip_bias()).g;
		#endif
		#ifdef SPECULAR_TRANSMISSION
				pbr_input.tinyecs_pixel = in.position.xy;
		#endif
		#endif
		#ifdef LIGHTMAP
		#ifdef LIGHTMAP_EXPOSURE
				pbr_input.lightmap_light = tinyecs_lightmap_light(in, more.lightmap_exposure);
		#else
				pbr_input.lightmap_light = tinyecs_lightmap_light(in, 1);
		#endif
		#endif
				pbr_input.material.base_color = alpha_discard(base_color);
		#ifdef CLUSTERED_DECALS
				tinyecs_apply_decals(&pbr_input);
		#endif
			}
			// Once for lit and unlit, and one way out: Direct3D compiles every place where a function is called anew.
			// (own) The normal is that of the mesh for the fog too. Bevy takes the direction to the camera there, with which open ground shadows itself.
			tinyecs_look_up_suns(pbr_input, is_lit);
			if (is_lit) {
				color = tinyecs_lighting(pbr_input);
			}
		#ifdef ORDER_INDEPENDENT_TRANSPARENCY
			return tinyecs_keep_fragment(in.position, main_pass_post_lighting_processing(pbr_input, color));
		#else
			return main_pass_post_lighting_processing(pbr_input, color);
		#endif
		}
		""";
}
