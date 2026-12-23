using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: dims ambient light, and that of a <see cref="GeneratedEnvironmentMapLight"/>, where things are close to each other, as in corners and under
/// what stands on the ground. Lamps and suns are not dimmed. It needs <see cref="Msaa.Off"/>, and is left out otherwise, which is reported. With a number that is not finite, or
/// 0 or less, it does nothing.
/// </summary>
public struct ScreenSpaceAmbientOcclusion
{
	/// <summary>How much work it is: <see cref="ScreenSpaceAmbientOcclusionQualityLevel.High"/>.</summary>
	public ScreenSpaceAmbientOcclusionQualityLevel QualityLevel;
	/// <summary>How far away something may be to dim a place, in metres: 0.7285.</summary>
	public float Radius;
	/// <summary>How thick things are taken to be, in metres, as only their fronts are known: 0.25. Too much makes dark rims around thin things.</summary>
	public float ConstantObjectThickness;

	/// <summary>The values of Bevy.</summary>
	public ScreenSpaceAmbientOcclusion() => (Radius, ConstantObjectThickness) = (0.5f * 1.457f, 0.25f);

	internal readonly bool IsOn => QualityLevel is { Slices: > 0, Samples: > 0 } && Radius is > 0 and < float.PositiveInfinity && ConstantObjectThickness is > 0 and < float.PositiveInfinity;
}

/// <summary>How many places around a pixel <see cref="ScreenSpaceAmbientOcclusion"/> looks at. The default is <see cref="High"/>.</summary>
public struct ScreenSpaceAmbientOcclusionQualityLevel
{
	private readonly bool _isGiven;
	private readonly int _slices, _samples;

	private ScreenSpaceAmbientOcclusionQualityLevel(int slices, int samples) => (_isGiven, _slices, _samples) = (true, slices, samples);

	/// <summary>1 slice, 2 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Low => new(1, 2);

	/// <summary>2 slices, 2 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Medium => new(2, 2);

	/// <summary>3 slices, 3 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel High => default;

	/// <summary>9 slices, 3 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Ultra => new(9, 3);

	/// <summary>One of your own.</summary>
	/// <param name="sliceCount">Directions through the pixel: 1 to 32. More counts as 32, and with less there is no occlusion.</param>
	/// <param name="samplesPerSliceSide">Places along each, on both sides: 1 to 16, likewise.</param>
	public static ScreenSpaceAmbientOcclusionQualityLevel Custom(int sliceCount, int samplesPerSliceSide) => new(Math.Min(sliceCount, 32), Math.Min(samplesPerSliceSide, 16));

	internal readonly int Slices => _isGiven ? _slices : 3;
	internal readonly int Samples => _isGiven ? _samples : 3;
}

/// <summary>
/// The shaders of <see cref="AmbientOcclusion"/>. They are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org), after XeGTAO of Intel (MIT, github.com/GameTechDev/XeGTAO) and "Screen Space
/// Indirect Lighting with Visibility Bitmask" by Therrien and others. What is done otherwise says why.
/// </summary>
internal static class OcclusionShader
{
	private const string Settings = """
		struct Settings {
			clip_from_view: mat4x4f,
			world_from_view: mat4x4f,
			radius: f32,
			thickness: f32,
			slices: u32,
			samples: u32,
			// Where in the noise this frame is.
			noise: u32,
			// How many smaller levels of the depth hold no pixel of beyond the picture.
			levels: u32,
			// Of an orthographic view, what the distance and the depth are in a perspective one, where tolerances are shares of them. 0 for that.
			flat_distance: f32,
			flat_depth: f32,
		}
		@group(0) @binding(0) var<uniform> settings: Settings;
		@group(0) @binding(1) var depths: texture_depth_2d;

		fn depth_at(pixel: vec2i) -> f32 {
			return textureLoad(depths, clamp(pixel, vec2i(0), vec2i(textureDimensions(depths)) - 1), 0);
		}

		// In metres ahead of the camera. Where nothing is, far beyond all.
		fn distance_of(depth: f32) -> f32 {
			if (depth == 0) {
				return 1e10;
			}
			let m = settings.clip_from_view;
			return (depth * m[3][3] - m[3][2]) / (depth * m[2][3] - m[2][2]);
		}
		""";

	/// <summary><c>tinyecs::ssao_depth</c>: the depth in metres, in four levels of half the size and less, each pixel the mean of four. Bevy has the depth buffer itself as another level: no more than four are written at once here.</summary>
	public const string Depth = Settings + """

		@group(0) @binding(2) var level1: texture_storage_2d<r32float, write>;
		@group(0) @binding(3) var level2: texture_storage_2d<r32float, write>;
		@group(0) @binding(4) var level3: texture_storage_2d<r32float, write>;
		@group(0) @binding(5) var level4: texture_storage_2d<r32float, write>;

		var<workgroup> last: array<array<f32, 8>, 8>;

		// What is far behind the nearest does not count.
		fn mean(d: vec4f) -> f32 {
			let radius = 0.75 * settings.radius;
			let range = 0.615 * radius;
			let nearest = min(min(d.x, d.y), min(d.z, d.w));
			let weights = saturate((nearest - d) / range + (radius - range) / range + 1);
			return dot(weights, d) / dot(weights, vec4f(1));
		}

		fn mean_of_last(at: vec2u, step: u32) -> f32 {
			return mean(vec4f(last[at.x][at.y], last[at.x + step][at.y], last[at.x][at.y + step], last[at.x + step][at.y + step]));
		}

		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u, @builtin(local_invocation_id) local: vec3u) {
			let pixel = vec2i(id.xy) * 2;
			var d = mean(vec4f(distance_of(depth_at(pixel)), distance_of(depth_at(pixel + vec2i(1, 0))), distance_of(depth_at(pixel + vec2i(0, 1))), distance_of(depth_at(pixel + 1))));
			textureStore(level1, id.xy, vec4f(d));
			last[local.x][local.y] = d;
			workgroupBarrier();
			if (all(local.xy % 2 == vec2u(0))) {
				d = mean_of_last(local.xy, 1);
				textureStore(level2, id.xy / 2, vec4f(d));
				last[local.x][local.y] = d;
			}
			workgroupBarrier();
			if (all(local.xy % 4 == vec2u(0))) {
				d = mean_of_last(local.xy, 2);
				textureStore(level3, id.xy / 4, vec4f(d));
				last[local.x][local.y] = d;
			}
			workgroupBarrier();
			if (all(local.xy == vec2u(0))) {
				textureStore(level4, id.xy / 8, vec4f(mean_of_last(local.xy, 4)));
			}
		}
		""";

	/// <summary><c>tinyecs::ssao</c>: how much of the sky each pixel sees, with noise, and how far its neighbours are of the same surface.</summary>
	public const string Visibility = Settings + """

		@group(0) @binding(2) var levels: texture_2d<f32>;
		@group(0) @binding(3) var normals: texture_2d<f32>;
		@group(0) @binding(4) var written: texture_storage_2d<r32float, write>;
		@group(0) @binding(5) var differences: texture_storage_2d<r32uint, write>;

		const PI = 3.14159265;

		// The place on a curve that fills 64x64 pixels: those near each other get places near each other, and so noise that is well spread.
		fn hilbert_index(pixel: vec2u) -> u32 {
			var at = pixel % 64;
			var index = 0u;
			for (var level = 32u; level > 0; level /= 2) {
				let region = select(vec2u(0), vec2u(1), (at & vec2u(level)) > vec2u(0));
				index += level * level * ((3 * region.x) ^ region.y);
				if (region.y == 0) {
					at = select(at, 63 - at, region.x == 1).yx;
				}
			}
			return index;
		}

		// Of a point of the picture, in pixels.
		fn position_at(at: vec2f, distance: f32) -> vec3f {
			let m = settings.clip_from_view;
			let clip = (at / vec2f(textureDimensions(depths)) * 2 - 1) * vec2f(1, -1) * (m[3][3] - m[2][3] * distance);
			return vec3f((clip + m[2].xy * distance - m[3].xy) / vec2f(m[0][0], m[1][1]), -distance);
		}

		// The middle of the pixel that is read, and not the point asked for: else a slanted floor has steps.
		fn sample_at(at: vec2f, level: u32) -> vec3f {
			let pixel = min(vec2i(at) >> vec2u(level), vec2i(textureDimensions(depths) >> vec2u(level)) - 1);
			let middle = (vec2f(pixel) + 0.5) * f32(1u << level);
			if (level == 0) {
				return position_at(middle, distance_of(depth_at(pixel)));
			}
			return position_at(middle, textureLoad(levels, pixel, level - 1).r);
		}

		// The sectors below a share of the half circle.
		fn sectors_below(share: f32, dither: f32) -> u32 {
			let count = u32(share * 32 + dither);
			return select((1u << (count & 31)) - 1, 0xffffffffu, count >= 32);
		}

		// Those that something covers, up to its back.
		fn sectors_of(at: vec2f, level: u32, P: vec3f, N: vec3f, V: vec3f, side: f32, middle: f32, dither: f32) -> u32 {
			// Nobody knows what is beyond the picture.
			if (any(at < vec2f(0)) || any(at >= vec2f(textureDimensions(depths)))) {
				return 0;
			}
			let way = sample_at(at, level) - P;
			// The surface itself is not in its way. By the whole normal, as what is read lies a little beside the plane of the slice; and with six degrees to spare, as the flat triangles of
			// something round do not lie as its normals say.
			if (dot(way, N) < 0.1 * length(way)) {
				return 0;
			}
			let angles = acos(clamp(vec2f(dot(normalize(way), V), dot(normalize(way - V * settings.thickness), V)), vec2f(-1), vec2f(1)));
			let shares = saturate(middle + side * angles / PI);
			return sectors_below(max(shares.x, shares.y), dither) & ~sectors_below(min(shares.x, shares.y), dither);
		}

		// To the left, the right, above and below: 1 where the neighbour goes on with the surface, slanted as it is, and 0 at an edge.
		fn differences_at(pixel: vec2i, depth: f32) -> vec4f {
			let around = vec4f(depth_at(pixel - vec2i(1, 0)), depth_at(pixel + vec2i(1, 0)), depth_at(pixel - vec2i(0, 1)), depth_at(pixel + vec2i(0, 1))) - depth;
			let slope = (around.yw - around.xz) * 0.5;
			let edges = min(abs(around), abs(around + vec4f(slope.x, -slope.x, slope.y, -slope.y)));
			return saturate(1.25 - edges / (0.011 * select(depth, settings.flat_depth, settings.flat_depth > 0)));
		}

		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let pixel = vec2i(id.xy);
			let depth = depth_at(pixel);
			let normal = textureLoad(normals, pixel, 0).xyz * 2 - 1;
			// The sky, or what has no normals.
			if (depth == 0 || dot(normal, normal) < 0.25) {
				textureStore(written, pixel, vec4f(1));
				textureStore(differences, pixel, vec4u(0));
				return;
			}
			textureStore(differences, pixel, vec4u(pack4x8unorm(differences_at(pixel, depth))));

			let distance = distance_of(depth);
			let m = settings.clip_from_view;
			let on_surface = position_at(vec2f(pixel) + 0.5, distance);
			let V = select(normalize(-on_surface), vec3f(0, 0, 1), settings.flat_distance > 0);
			// A little nearer, or the pixel would be in its own way.
			let P = on_surface + V * 1e-4 * select(distance, settings.flat_distance, settings.flat_distance > 0);
			let N = normalize(normal * mat3x3f(settings.world_from_view[0].xyz, settings.world_from_view[1].xyz, settings.world_from_view[2].xyz));
			// The radius in pixels. Bevy takes the width for both, which only a square picture has.
			let reach = 0.5 * settings.radius * vec2f(m[0][0], -m[1][1]) * vec2f(textureDimensions(depths)) / (m[3][3] - m[2][3] * distance);
			let noise = fract(0.5 + f32(hilbert_index(id.xy) + settings.noise) * vec2f(0.75487766624669276, 0.56984029099805327));

			let slices = min(settings.slices, 32);
			let samples = min(settings.samples, 16);
			var covered = 0u;
			for (var slice = 0u; slice < slices; slice++) {
				let angle = PI / f32(slices) * (f32(slice) + noise.x);
				let direction = vec3f(cos(angle), sin(angle), 0);
				// The plane that the slice lies in, and the normal in it.
				let across = direction - dot(direction, V) * V;
				let axis = normalize(cross(direction, V));
				let projected = N - axis * dot(N, axis);
				let tilt = sign(dot(across, projected)) * acos(saturate(dot(projected, V) / max(length(projected), 1e-6)));
				let middle = 0.5 - tilt / PI;
				// Bevy rounds outwards to twice as many sectors as there are samples. That way even a leaf in front of a wall covers a whole one, and has a dark rim.
				let dither = fract(noise.x + noise.y + f32(slice) * 0.618034);

				var sectors = 0u;
				for (var i = 0u; i < samples; i++) {
					let s = (f32(i) + fract(noise.y + f32(slice + i * samples) * 0.618034)) / f32(samples);
					let offset = s * s * direction.xy * reach;
					let level = u32(clamp(round(log2(max(length(offset), 1)) - 3.3), 0, f32(settings.levels)));
					sectors |= sectors_of(vec2f(pixel) + 0.5 + offset, level, P, N, V, 1, middle, dither);
					sectors |= sectors_of(vec2f(pixel) + 0.5 - offset, level, P, N, V, -1, middle, dither);
				}
				covered += countOneBits(sectors);
			}
			textureStore(written, pixel, vec4f(clamp(1 - f32(covered) / f32(slices * 32), 0.03, 1)));
		}
		""";

	/// <summary><c>tinyecs::ssao_denoise</c>: the mean of 3x3 pixels, of the same surface alone.</summary>
	public const string Denoise = """
		@group(0) @binding(0) var noisy: texture_2d<f32>;
		@group(0) @binding(1) var differences: texture_2d<u32>;
		@group(0) @binding(2) var written: texture_storage_2d<r32float, write>;

		fn inside(pixel: vec2i) -> vec2i {
			return clamp(pixel, vec2i(0), vec2i(textureDimensions(noisy)) - 1);
		}

		fn visibility_at(pixel: vec2i) -> f32 {
			return textureLoad(noisy, inside(pixel), 0).r;
		}

		fn differences_at(pixel: vec2i) -> vec4f {
			return unpack4x8unorm(textureLoad(differences, inside(pixel), 0).r);
		}

		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let at = vec2i(id.xy);
			let x = vec2i(1, 0);
			let y = vec2i(0, 1);
			let left = differences_at(at - x);
			let right = differences_at(at + x);
			let above = differences_at(at - y);
			let below = differences_at(at + y);
			// As both of the two see it.
			let sides = differences_at(at) * vec4f(left.y, right.x, above.w, below.z);
			let corners = 0.425 * vec4f(sides.z * above.x + sides.x * left.z, sides.z * above.y + sides.y * right.z, sides.w * below.x + sides.x * left.w, sides.w * below.y + sides.y * right.w);
			let sum = 1.2 * visibility_at(at)
				+ dot(sides, vec4f(visibility_at(at - x), visibility_at(at + x), visibility_at(at - y), visibility_at(at + y)))
				+ dot(corners, vec4f(visibility_at(at - x - y), visibility_at(at + x - y), visibility_at(at - x + y), visibility_at(at + x + y)));
			textureStore(written, at, vec4f(sum / (1.2 + dot(sides + corners, vec4f(1)))));
		}
		""";

	/// <summary><c>tinyecs::occlusion</c>, for <c>tinyecs::pbr</c>.</summary>
	public const string Import = """
		// Of the camera: one white pixel without the effect.
		@group(3) @binding(9) var tinyecs_occlusion_map: texture_2d<f32>;

		// How much of its surroundings a point sees that is the nearest at its pixel: 1 for all.
		fn tinyecs_occlusion(world_position: vec3f) -> f32 {
			if (lights.has_occlusion == 0) {
				return 1;
			}
			let clip = view.clip_from_world * vec4f(world_position, 1);
			let size = vec2f(textureDimensions(tinyecs_occlusion_map));
			let at = (clip.xy / clip.w * vec2f(0.5, -0.5) + 0.5) * size;
			return textureLoad(tinyecs_occlusion_map, vec2i(clamp(at, vec2f(0), size - 1)), 0).r;
		}
		""";

	/// <summary>Stands for <see cref="Import"/> where the GPU has no compute shaders.</summary>
	public const string NoImport = """
		fn tinyecs_occlusion(world_position: vec3f) -> f32 {
			return 1;
		}
		""";
}

/// <summary>Resource of the render app: what each camera with <see cref="ScreenSpaceAmbientOcclusion"/> has of it. It is made from the prepass, before the main pass, which reads it.</summary>
internal sealed unsafe class AmbientOcclusion : IDisposable
{
	private const int Levels = 4;

	// Settings in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Matrix4x4 ClipFromView, WorldFromView;
		public float Radius, Thickness;
		public int Slices, Samples, Noise, Levels;
		public float FlatDistance, FlatDepth;
	}

	private const int UniformSize = 160;

	/// <summary>What the passes write. Cameras of one size share it, as each is done before the next begins.</summary>
	private sealed class Textures : IDisposable
	{
		public readonly (int Width, int Height) Size;
		public readonly TextureViewId Depth, Visibility, Differences, Occlusion;
		public readonly TextureViewId[] DepthLevels = new TextureViewId[Levels];
		public readonly BindGroupId Denoise;
		public bool Used;
		private readonly RenderDevice _device;
		private readonly TextureId _depth, _visibility, _differences, _occlusion;

		/// <summary>False when the GPU refused any of it, which was reported.</summary>
		public bool IsUsable => Denoise.IsNotNull;

		public Textures(RenderDevice device, BindGroupLayoutId denoise, (int Width, int Height) size)
		{
			(_device, Size) = (device, size);
			// Of the least size that has all levels.
			(_depth, Depth) = Make("ssao depth", TextureFormat.R32Float, Math.Max(size.Width / 2, 1 << (Levels - 1)), Math.Max(size.Height / 2, 1 << (Levels - 1)), Levels);
			for (var level = 0; level < Levels && Depth.IsNotNull; level++)
			{
				DepthLevels[level] = device.CreateView("ssao depth level", _depth, new(TextureFormat.R32Float, level));
				if (DepthLevels[level].IsNull)
					return;
			}
			if (Depth.IsNotNull)
				(_visibility, Visibility) = Make("ssao visibility", TextureFormat.R32Float, size.Width, size.Height);
			if (Visibility.IsNotNull)
				(_differences, Differences) = Make("ssao differences", TextureFormat.R32Uint, size.Width, size.Height);
			if (Differences.IsNotNull)
				(_occlusion, Occlusion) = Make("ssao", TextureFormat.R32Float, size.Width, size.Height);
			if (Occlusion.IsNotNull)
				Denoise = device.CreateBindGroup("ssao denoise group", denoise, [new(0, Visibility), new(1, Differences), new(2, Occlusion)]);
		}

		private (TextureId, TextureViewId) Make(string label, TextureFormat format, int width, int height, int levels = 1)
		{
			var texture = _device.CreateTexture(label, new(width, height, format, TextureUsage.Storage | TextureUsage.Sampled, levels));
			return (texture, _device.CreateView($"{label} view", texture, new(format)));
		}

		public void Dispose()
		{
			_device.Release(Denoise);
			foreach (var level in DepthLevels)
				_device.Release(level);
			_device.Release(Depth);
			_device.Release(_depth);
			_device.Release(Visibility);
			_device.Release(_visibility);
			_device.Release(Differences);
			_device.Release(_differences);
			_device.Release(Occlusion);
			_device.Release(_occlusion);
		}
	}

	/// <summary>Of one camera: what its passes read and write. None without the effect, or when the GPU refused any of it.</summary>
	private readonly record struct OfView(Textures? Textures, BindGroupId Depth, BindGroupId Visibility);

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly ComputeKey _depth, _visibility, _denoise;
	private readonly GpuBuffer<Uniform> _uniforms = new("ssao uniforms", BufferUsage.Uniform);
	private readonly List<Textures> _textures = [];
	private readonly List<OfView> _views = [];
	private BindGroupLayoutId _depthLayout, _visibilityLayout, _denoiseLayout;
	private TextureId _white;
	private TextureViewId _whiteView;

	private AmbientOcclusion(RenderApp render, Handle<Shader> depth, Handle<Shader> visibility, Handle<Shader> denoise)
	{
		(_device, _pipelines) = (render.Device, render.App.GetResource<PipelineCache>());
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed || !_device.CanCompute || !_device.CanPrepass)
			return;
		BindingLayout settings = new(0, BindingKind.Uniform, ShaderStages.Compute, UniformSize, HasOffset: true), depths = new(1, BindingKind.DepthTexture, ShaderStages.Compute);
		static BindingLayout Written(uint slot, TextureFormat format = TextureFormat.R32Float) => new(slot, BindingKind.StorageTexture, ShaderStages.Compute, Format: format);
		_depthLayout = _device.CreateLayout("ssao depth", [settings, depths, Written(2), Written(3), Written(4), Written(5)]);
		_visibilityLayout = _device.CreateLayout("ssao", [settings, depths, new(2, BindingKind.UnfilteredTexture, ShaderStages.Compute), new(3, BindingKind.Texture, ShaderStages.Compute),
			Written(4), Written(5, TextureFormat.R32Uint)]);
		_denoiseLayout = _device.CreateLayout("ssao denoise", [new(0, BindingKind.UnfilteredTexture, ShaderStages.Compute), new(1, BindingKind.UintTexture, ShaderStages.Compute), Written(2)]);
		_depth = new(depth, 0, _pipelines.AddLayout([_depthLayout]));
		_visibility = new(visibility, 0, _pipelines.AddLayout([_visibilityLayout]));
		_denoise = new(denoise, 0, _pipelines.AddLayout([_denoiseLayout]));
	}

	/// <summary>Another one when what <see cref="Of"/> gave is no longer of use: a view may be gone, and its number taken by another.</summary>
	public uint Version { get; private set; }

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::occlusion", Source = render.Device.CanCompute ? OcclusionShader.Import : OcclusionShader.NoImport });
		render.Own(new AmbientOcclusion(render,
			shaders.Add(new() { ImportName = "tinyecs::ssao_depth", Source = OcclusionShader.Depth }),
			shaders.Add(new() { ImportName = "tinyecs::ssao", Source = OcclusionShader.Visibility }),
			shaders.Add(new() { ImportName = "tinyecs::ssao_denoise", Source = OcclusionShader.Denoise })));
		render.App.AddSystem((Res<AmbientOcclusion> occlusion, Res<ExtractedViews> views, Res<Prepasses> prepasses) => occlusion.Value.Prepare(views.Value.Views, prepasses.Value))
			.InStage(RenderSteps.PrepareViews).After(ViewSets.Cameras).Before(ViewSets.Upload).Build();
		render.App.AddSystem((Res<AmbientOcclusion> occlusion, Res<CurrentView> current) => occlusion.Value.Draw(current.Value.Index))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Prepass).After(PrepassSets.Drawn).Build();
	}

	/// <summary>Whether a camera has the effect.</summary>
	public bool Has(int view) => _views[view].Textures is not null;

	/// <summary>What the lit shader reads for a camera, by its index in <see cref="ExtractedViews"/>: one white pixel without the effect. None when the GPU refused that, or has no compute shaders.</summary>
	public TextureViewId Of(int view) => _views[view].Textures?.Occlusion ?? _whiteView;

	private void Prepare(List<ExtractedView> views, Prepasses prepasses)
	{
		ReleaseGroups();
		if (_device.CanCompute && _whiteView.IsNull)
			MakeWhite();
		_uniforms.Clear();
		for (var i = 0; i < views.Count; i++)
			_uniforms.Add(prepasses[i] is { Exists: true, Occlusion: { } effect } prepass ? UniformOf(views[i], effect, prepass) : default);
		if (prepasses.IsWanted)
			_uniforms.Upload(_device);
		for (var i = 0; i < views.Count; i++)
			_views.Add(prepasses[i] is { Exists: true, Occlusion: not null } prepass && _uniforms.Buffer.IsNotNull ? Bind(views[i], prepass) : default);
		for (var i = _textures.Count - 1; i >= 0; i--)
		{
			if (!_textures[i].Used)
			{
				_textures[i].Dispose();
				_textures.RemoveAt(i);
				Version++;
				continue;
			}
			_textures[i].Used = false;
		}
	}

	private static Uniform UniformOf(in ExtractedView view, in ScreenSpaceAmbientOcclusion effect, in PrepassView prepass)
	{
		// That of the depth, or each frame would look for its pixels in another place than they are.
		var clip = view.Jittered(view.ClipFromView);
		// The distance from which a perspective of 45 degrees sees as much.
		var flat = clip.M34 == 0 ? 2.41421356f / MathF.Abs(clip.M22) : 0;
		return new()
		{
			ClipFromView = clip,
			WorldFromView = view.WorldFromView,
			Radius = effect.Radius,
			Thickness = effect.ConstantObjectThickness,
			Slices = effect.QualityLevel.Slices,
			Samples = effect.QualityLevel.Samples,
			// Only what puts frames together makes something of other noise in each.
			Noise = prepass.HasTaa ? 288 * (prepass.Record.Frame % 64) : 0,
			Levels = Math.Min(BitOperations.Log2((uint)Math.Min(view.Viewport.Width, view.Viewport.Height)), Levels),
			FlatDistance = flat,
			FlatDepth = flat * MathF.Abs(clip.M33),
		};
	}

	private OfView Bind(in ExtractedView view, in PrepassView prepass)
	{
		var textures = Get((view.Viewport.Width, view.Viewport.Height));
		if (!textures.IsUsable || !_pipelines.TryGet(_depth, out _) || !_pipelines.TryGet(_visibility, out _) || !_pipelines.TryGet(_denoise, out _))
			return default;
		Binding settings = new(0, _uniforms.Buffer, size: UniformSize), depths = new(1, prepass.Depth);
		var levels = textures.DepthLevels;
		var depth = _device.CreateBindGroup("ssao depth group", _depthLayout, [settings, depths, new(2, levels[0]), new(3, levels[1]), new(4, levels[2]), new(5, levels[3])]);
		if (depth.IsNull)
			return default;
		var visibility = _device.CreateBindGroup("ssao group", _visibilityLayout,
			[settings, depths, new(2, textures.Depth), new(3, prepass.Normal), new(4, textures.Visibility), new(5, textures.Differences)]);
		if (visibility.IsNotNull)
			return new(textures, depth, visibility);
		_device.Release(depth);
		return default;
	}

	private Textures Get((int, int) size)
	{
		foreach (var textures in _textures)
		{
			if (textures.Size == size)
			{
				textures.Used = true;
				return textures;
			}
		}
		var added = new Textures(_device, _denoiseLayout, size) { Used = true };
		_textures.Add(added);
		Version++;
		return added;
	}

	// Tried again in the next frame when the GPU refused it, as nothing lit is drawn without.
	private void MakeWhite()
	{
		_white = _device.CreateTexture("no ssao", new(1, 1, TextureFormat.R32Float, TextureUsage.Sampled | TextureUsage.CopyTarget));
		_whiteView = _device.CreateView("no ssao view", _white, new(TextureFormat.R32Float));
		if (_whiteView.IsNull)
		{
			_device.Release(_white);
			_white = default;
			return;
		}
		_device.WriteTexture(_white, 0, 0, 1, 1, MemoryMarshal.AsBytes([1f]), sizeof(float));
		Version++;
	}

	private void Draw(int view)
	{
		if (_views[view] is not ({ } textures, var depth, var visibility)
			|| !_pipelines.TryGet(_depth, out var depthPipeline) || !_pipelines.TryGet(_visibility, out var visibilityPipeline) || !_pipelines.TryGet(_denoise, out var denoisePipeline))
			return;
		var offset = (uint)(view * sizeof(Uniform));
		var (width, height) = textures.Size;
		Pass("ssao depth", depthPipeline, depth, offset, (width + 1) / 2, (height + 1) / 2);
		Pass("ssao", visibilityPipeline, visibility, offset, width, height);
		Pass("ssao denoise", denoisePipeline, textures.Denoise, null, width, height);
	}

	private void Pass(string label, ComputePipelineId pipeline, BindGroupId group, uint? offset, int width, int height)
	{
		var pass = _device.BeginComputePass(label);
		pass.SetPipeline(pipeline);
		if (offset is { } at)
			pass.SetBindGroup(0, group, at);
		else
			pass.SetBindGroup(0, group);
		pass.Dispatch((width + 7) / 8, (height + 7) / 8);
		pass.End();
	}

	public void Dispose()
	{
		ReleaseGroups();
		foreach (var textures in _textures)
			textures.Dispose();
		_textures.Clear();
		_uniforms.Dispose();
		_device.Release(_whiteView);
		_device.Release(_white);
		_device.Release(_depthLayout);
		_device.Release(_visibilityLayout);
		_device.Release(_denoiseLayout);
		(_white, _whiteView, _depthLayout, _visibilityLayout, _denoiseLayout) = (default, default, default, default, default);
	}

	// They bind textures of others, that may be gone in the next frame.
	private void ReleaseGroups()
	{
		foreach (var (_, depth, visibility) in _views)
		{
			_device.Release(depth);
			_device.Release(visibility);
		}
		_views.Clear();
	}
}
