using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Resource of the render app: the shaders for materials that bring none.</summary>
internal sealed class Mesh3dShaders
{
	public Handle<Shader> Vertex;
	/// <summary>The fragment shader of the prepass, for what has no holes.</summary>
	public Handle<Shader> Prepass;
}

internal static class Mesh3dShader
{
	/// <summary><c>tinyecs::mesh3d</c>: what the shaders of every material import. Of the bind groups it uses 0 and 1 alone.</summary>
	public const string Import = """
		#import tinyecs::view
		#ifdef PREPASS
		#import tinyecs::motion
		@group(3) @binding(0) var<uniform> tinyecs_prepass: tinyecs_Prepass;
		#endif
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
		#ifdef SKINNED
			// Where its matrices begin among those of all skins: of this frame, and of the last.
			@location(9) tinyecs_skin: u32,
			@location(10) tinyecs_skin_before: u32,
			@location(11) joints: vec4u,
			@location(12) weights: vec4f,
			// Where the list of the morph targets that it shows begins, and the number of the vertex in the mesh.
			@location(13) tinyecs_list: u32,
			@location(14) tinyecs_vertex: u32,
		#else
		#ifdef LIGHTMAP
		#ifdef PREPASS
		#else
			// The part of the lightmap that is its own, from and to, and whether it is looked up as bicubic.
			@location(9) tinyecs_lightmap_rect: vec4f,
			@location(10) tinyecs_lightmap_is_bicubic: u32,
			@location(11) uv_b: vec2f,
		#endif
		#else
		#ifdef PREPASS
			// Where it was in the last frame.
			@location(9) previous_x_axis: vec3f,
			@location(10) previous_y_axis: vec3f,
			@location(11) previous_z_axis: vec3f,
			@location(12) previous_origin: vec3f,
		#endif
		#endif
		#endif
		#ifdef VISIBILITY_RANGE_DITHER
			// The distances at which it appears, from and to, and at which it goes.
			@location(15) tinyecs_range: vec4f,
		#endif
		}

		struct VertexOutput {
			// The same in the prepass and in the pass that goes on with its depth, to the last bit.
			@invariant @builtin(position) position: vec4f,
			@location(0) world_position: vec4f,
			// At a point inside the triangle: an edge pixel's middle may lie past the tip of a cone, where the normal turns around.
			@location(1) @interpolate(perspective, centroid) world_normal: vec3f,
			@location(2) uv: vec2f,
			@location(3) @interpolate(perspective, centroid) world_tangent: vec4f,
			@location(4) color: vec4f,
		#ifdef PREPASS
			// Where world_position was in the last frame. Its w is 0 when a vertex shader does not say: then only the camera moved.
			@location(5) previous_world_position: vec4f,
			// Both as mesh3d_vertex gave them, to tell what a vertex shader changed afterwards. It leaves these alone.
			@location(6) tinyecs_given_position: vec3f,
			@location(7) tinyecs_given_previous: vec4f,
		#endif
		#ifdef TRANSMISSION
			// How much the mesh is scaled along its normal.
			@location(8) tinyecs_scale: f32,
		#endif
		#ifdef LIGHTMAP
		#ifdef PREPASS
		#else
			// Where its lightmap is looked up.
			@location(9) tinyecs_lightmap_uv: vec2f,
			@location(10) @interpolate(flat) tinyecs_lightmap_is_bicubic: u32,
		#endif
		#endif
		#ifdef VISIBILITY_RANGE_DITHER
			// Which pixels are left out: see tinyecs_visibility_range_dither.
			@location(11) @interpolate(flat) tinyecs_dither: i32,
		#endif
		}
		#ifdef VISIBILITY_RANGE_DITHER
		// By the distance of the camera from the origin of the entity: from -16, nothing of it, to 0, all of it, where it appears, and on to 16, nothing, where it goes.
		fn tinyecs_dither_level(origin: vec3f, range: vec4f) -> i32 {
			let away = distance(view.world_position, origin);
			let goes = away >= range.z;
			let margin = select(range.xy, range.zw, goes);
			// All at once: that it is drawn at all says that it is there.
			if (margin.y <= margin.x) {
				return 0;
			}
			return select(-16, 0, goes) + i32(round(saturate((away - margin.x) / (margin.y - margin.x)) * 16));
		}

		// Leaves out the pixels that a mesh does not have yet, or no more. Of two meshes, one with the margin in which it goes that the other has where it appears, each pixel is of one.
		fn tinyecs_visibility_range_dither(in: VertexOutput) {
			let at = vec2u(in.position.xy) % 4;
			let rows = vec4u(0x0a020800u, 0x060e040cu, 0x09010b03u, 0x050d070fu);
			let threshold = i32((rows[at.y] >> (at.x * 8)) & 0xffu);
			if (in.tinyecs_dither > 0 && in.tinyecs_dither + threshold >= 16 || in.tinyecs_dither < 0 && in.tinyecs_dither + threshold < 0) {
				discard;
			}
		}
		#endif

		// Zero stays zero: not a number would spoil every triangle at the vertex.
		fn normalize_or_zero(v: vec3f) -> vec3f {
			return select(v, normalize(v), dot(v, v) > 0);
		}

		#ifdef SKINNED
		// MeshInstance: four times three numbers without gaps, which vec3f would have.
		@group(1) @binding(1) var<storage, read> tinyecs_joints: array<array<vec4f, 3>>;

		// Where the joints of a vertex take it, by their weights: three axes and an origin.
		fn tinyecs_bend(first: u32, joints: vec4u, weights: vec4f) -> mat4x3f {
			var sum = mat4x3f();
			for (var i = 0u; i < 4; i++) {
				// One without weight may be no number.
				if (weights[i] > 0) {
					let joint = tinyecs_joints[first + joints[i]];
					sum += weights[i] * mat4x3f(joint[0].xyz, vec3f(joint[0].w, joint[1].xy), vec3f(joint[1].zw, joint[2].x), joint[2].yzw);
				}
			}
			return sum;
		}

		// MorphDifference: three floats, and six half floats in pairs.
		@group(1) @binding(2) var<storage, read> tinyecs_differences: array<array<u32, 6>>;
		// See MorphLists. For each mesh: where its differences begin and its vertices; how many targets are on and where its list of the last frame begins; and each of those targets with its weight.
		@group(1) @binding(3) var<storage, read> tinyecs_lists: array<vec2u>;

		// The place in the differences, by the number of what is on.
		fn tinyecs_difference(list: u32, i: u32, vertex: u32) -> u32 {
			let mesh = tinyecs_lists[list];
			return mesh.x + tinyecs_lists[list + 2 + i].x * mesh.y + vertex;
		}

		fn mesh3d_vertex(unbent: VertexInput) -> VertexOutput {
			var in = unbent;
			let state = tinyecs_lists[in.tinyecs_list + 1];
			for (var i = 0u; i < state.x; i++) {
				let weight = bitcast<f32>(tinyecs_lists[in.tinyecs_list + 2 + i].y);
				let moved = tinyecs_differences[tinyecs_difference(in.tinyecs_list, i, in.tinyecs_vertex)];
				let last = unpack2x16float(moved[4]);
				in.position += weight * bitcast<vec3f>(vec3u(moved[0], moved[1], moved[2]));
				in.normal += weight * vec3f(unpack2x16float(moved[3]), last.x);
				in.tangent += weight * vec4f(last.y, unpack2x16float(moved[5]), 0);
			}
			// Not of its entity: the joints alone say where a mesh is that they bend.
			let bent = tinyecs_bend(in.tinyecs_skin, in.joints, in.weights);
			in.x_axis = bent[0];
			in.y_axis = bent[1];
			in.z_axis = bent[2];
			in.origin = bent[3];
		#else
		fn mesh3d_vertex(in: VertexInput) -> VertexOutput {
		#endif
			let axes = mat3x3f(in.x_axis, in.y_axis, in.z_axis);
			let world = vec4f(axes * in.position + in.origin, 1);
			// What the inverse, transposed, would give, times the determinant: also for a flat one, which has no inverse.
			let normals = mat3x3f(cross(in.y_axis, in.z_axis), cross(in.z_axis, in.x_axis), cross(in.x_axis, in.y_axis));
			let side = select(1.0, -1.0, dot(normals[2], in.z_axis) < 0);
		#ifdef PREPASS
		#ifdef SKINNED
			var before = unbent.position;
			for (var i = 0u; i < tinyecs_lists[state.y + 1].x; i++) {
				let moved = tinyecs_differences[tinyecs_difference(state.y, i, in.tinyecs_vertex)];
				before += bitcast<f32>(tinyecs_lists[state.y + 2 + i].y) * bitcast<vec3f>(vec3u(moved[0], moved[1], moved[2]));
			}
			let last = tinyecs_bend(in.tinyecs_skin_before, in.joints, in.weights);
			let previous = vec4f(mat3x3f(last[0], last[1], last[2]) * before + last[3], 1);
		#else
		#ifdef LIGHTMAP
			// Its light is made for where it is: only the camera moves.
			let previous = world;
		#else
			let previous = vec4f(mat3x3f(in.previous_x_axis, in.previous_y_axis, in.previous_z_axis) * in.position + in.previous_origin, 1);
		#endif
		#endif
		#endif
		#ifdef TRANSMISSION
			let across = normalize_or_zero(normals * in.normal);
		#endif
		#ifdef FORWARD_DECAL
			// In front of everything: it is to be seen also where it lies below the ground, and its shader finds out what is there.
			let nearest = view.clip_from_world * world;
			return VertexOutput(nearest.xyww, world, normalize_or_zero(normals * in.normal) * side, in.uv,
		#else
			return VertexOutput(view.clip_from_world * world, world, normalize_or_zero(normals * in.normal) * side, in.uv,
		#endif
				vec4f(normalize_or_zero(axes * in.tangent.xyz), in.tangent.w * side), in.color,
		#ifdef PREPASS
				previous, world.xyz, previous,
		#endif
		#ifdef TRANSMISSION
				length(across * axes),
		#endif
		#ifdef LIGHTMAP
		#ifdef PREPASS
		#else
				mix(in.tinyecs_lightmap_rect.xy, in.tinyecs_lightmap_rect.zw, in.uv_b), in.tinyecs_lightmap_is_bicubic,
		#endif
		#endif
		#ifdef VISIBILITY_RANGE_DITHER
		#ifdef SKINNED
				tinyecs_dither_level(unbent.origin, in.tinyecs_range),
		#else
				tinyecs_dither_level(in.origin, in.tinyecs_range),
		#endif
		#endif
			);
		}

		@group(1) @binding(0) var<uniform> alpha_threshold: f32;

		// The alpha that shows: 1, but for what is blended. Leaves out the holes of a mask.
		fn alpha_discard(color: vec4f) -> vec4f {
		#ifdef OPAQUE
			return vec4f(color.rgb, 1);
		#else
		#ifdef MASK
			if (color.a < alpha_threshold) {
				discard;
			}
			return vec4f(color.rgb, 1);
		#else
			return color;
		#endif
		#endif
		}

		// The holes of what casts a shadow or is drawn in the prepass, when it is not opaque.
		fn prepass_alpha_discard(color: vec4f) {
		#ifdef OPAQUE
		#else
		#ifdef MASK
			if (color.a < alpha_threshold) {
				discard;
			}
		#else
			if (color.a < 0.05) {
				discard;
			}
		#endif
		#endif
		}

		// From a point to the camera, of length 1.
		fn tinyecs_to_camera(world_position: vec3f) -> vec3f {
			let m = view.clip_from_world;
			if (all(vec3f(m[0].w, m[1].w, m[2].w) == vec3f(0))) {
				// Orthographic: the same everywhere, to where depth grows.
				return normalize(vec3f(m[0].z, m[1].z, m[2].z));
			}
			return normalize(view.world_position - world_position);
		}

		// What a prepass fragment shader returns. A shadow map has no colours: there it is all samples.
		#ifdef PREPASS
		struct tinyecs_PrepassOutput {
			@location(0) normal: vec4f,
			@location(1) motion: vec2f,
		}

		fn tinyecs_prepass_output(in: VertexOutput, world_normal: vec3f) -> tinyecs_PrepassOutput {
		#ifdef VISIBILITY_RANGE_DITHER
			tinyecs_visibility_range_dither(in);
		#endif
			let to_camera = tinyecs_to_camera(in.world_position.xyz);
			// A surface with two sides may be seen from behind. The mesh tells, as a normal map may well tilt the normal of its front away from the camera.
			// Its flat triangle too: just before the edge of a ball the normal between those of its corners is turned away already.
			let flat_normal = cross(dpdx(in.world_position.xyz), dpdy(in.world_position.xyz));
			let side = select(1.0, -1.0, dot(in.world_normal, to_camera) < 0 && dot(in.world_normal, flat_normal) * dot(to_camera, flat_normal) < 0);
			// At the tip of a cone there is none: as if it faced the camera.
			let normal = select(to_camera, normalize(world_normal) * side, dot(world_normal, world_normal) > 0);
			var before = in.previous_world_position.xyz;
			if (in.previous_world_position.w == 0) {
				before = in.world_position.xyz;
			} else if (all(in.previous_world_position == in.tinyecs_given_previous)) {
				// A vertex shader that moved only world_position moved it as far in the last frame, for all that is known.
				before += in.world_position.xyz - in.tinyecs_given_position;
			}
			return tinyecs_PrepassOutput(vec4f(normal * 0.5 + 0.5, 1),
				tinyecs_motion(tinyecs_prepass.clip_from_world * in.world_position, tinyecs_prepass.previous_clip_from_world * vec4f(before, in.world_position.w)));
		}
		#else
		struct tinyecs_PrepassOutput {
			@builtin(sample_mask) mask: u32,
		}

		fn tinyecs_prepass_output(in: VertexOutput, world_normal: vec3f) -> tinyecs_PrepassOutput {
			return tinyecs_PrepassOutput(0xffffffffu);
		}
		#endif

		// Of a linear colour, the result multiplied by its alpha. A texture of floats does not cut that off at 1.
		fn apply_alpha_mode(color: vec4f) -> vec4f {
			let shown = alpha_discard(color);
		#ifdef PREMULTIPLIED
			return vec4f(shown.rgb, saturate(shown.a));
		#else
		#ifdef ADD
			return vec4f(shown.rgb * shown.a, 0);
		#else
			return vec4f(shown.rgb * shown.a, saturate(shown.a));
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

	/// <summary>For opaque materials that bring no prepass shader.</summary>
	public const string Prepass = """
		#import tinyecs::mesh3d
		@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
			return tinyecs_prepass_output(in, in.world_normal);
		}
		""";
}
