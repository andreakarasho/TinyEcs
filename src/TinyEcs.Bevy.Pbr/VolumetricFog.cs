using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: shows it the <see cref="FogVolume"/>s, with the light of what has a <see cref="VolumetricLight"/> in them. Without one a camera sees no volume.
/// It costs a prepass, as the other effects that have to know how far away things are.
/// </summary>
public struct VolumetricFog
{
	/// <summary>Of the light that is in the fog everywhere: white.</summary>
	public Color AmbientColor;
	/// <summary>How bright that is, on the screen: 0.1. No <see cref="Exposure"/> changes it.</summary>
	public float AmbientIntensity;
	/// <summary>How far the steps begin at another place in each pixel, 0 to 1: 0. It makes noise of the stripes that few steps have; best with <see cref="TemporalAntiAliasing"/>, which smooths it.</summary>
	public float Jitter;
	/// <summary>How often the light is looked up on the way through a volume: 64, at most 256. More is finer and slower.</summary>
	public int StepCount;

	/// <summary>The values of Bevy.</summary>
	public VolumetricFog() => (AmbientColor, AmbientIntensity, StepCount) = (Color.White, 0.1f, 64);

	internal readonly bool IsOn => StepCount > 0 && float.IsFinite(Jitter) && ExtractedLight.IsFinite(AmbientColor.ToLinear().AsVector3() * AmbientIntensity);
}

/// <summary>
/// Component of a <see cref="DirectionalLight"/>, a <see cref="SpotLight"/> or a <see cref="PointLight"/>: it shines in <see cref="FogVolume"/>s. With <c>ShadowMapsEnabled</c> what stands in the light leaves shafts of it.
/// </summary>
public struct VolumetricLight;

/// <summary>
/// Component: a box with fog in it, the unit cube of its <see cref="Transform"/>, for cameras with <see cref="VolumetricFog"/>. It gets a <see cref="Transform"/> and a <see cref="Visibility"/> when it has none.
/// Red, green and blue of the light are lost alike on their way through.
/// </summary>
public struct FogVolume
{
	/// <summary>White.</summary>
	public Color FogColor;
	/// <summary>How thick it is: 0.1. Of a <see cref="DensityTexture"/> what it is multiplied by.</summary>
	public float DensityFactor;
	/// <summary>How thick it is where, in red: an image with a layer for each step from -Z to +Z. None, the same everywhere. 3D textures there are not here.</summary>
	public Handle<Image> DensityTexture;
	/// <summary>How far that is moved, 1 for all of the volume. Changed in each frame it is wind. What leaves on one side comes in on the other, along X and Y with an image that repeats.</summary>
	public Vector3 DensityTextureOffset;
	/// <summary>How much light it swallows, per metre and density: 0.3.</summary>
	public float Absorption;
	/// <summary>How much light it sends elsewhere, per metre and density, and so to the camera: 0.3.</summary>
	public float Scattering;
	/// <summary>Whether it sends light of the sun on ahead, up to 1, or back, down to -1: 0.5. At 0 to all sides alike.</summary>
	public float ScatteringAsymmetry;
	/// <summary>What the light in it is multiplied by: white. For looks, as nature has nothing like it.</summary>
	public Color LightTint;
	/// <summary>The same as a number: 1.</summary>
	public float LightIntensity;

	/// <summary>The values of Bevy.</summary>
	public FogVolume() => (FogColor, DensityFactor, Absorption, Scattering, ScatteringAsymmetry, LightTint, LightIntensity) = (Color.White, 0.1f, 0.3f, 0.3f, 0.5f, Color.White, 1);
}

/// <summary>Resource of the render app: draws the fog in <see cref="FogVolume"/>s over the picture of the cameras with <see cref="VolumetricFog"/>.</summary>
internal sealed unsafe class VolumetricFogRender : IDisposable
{
	/// <summary>How many point and spot lights shine in a volume.</summary>
	// shortcut: each step asks all of them; take the clusters of the camera when scenes need more.
	public const int MaxLamps = 16;

	private const int MaxSteps = 256;

	/// <summary>Its vertex shader is that of the <see cref="Blitter"/>.</summary>
	public const string ShaderSource = """
		#import tinyecs::pbr
		// volumetric_fog.wgsl in bevy_pbr/src/volumetric_fog of Bevy 0.20 (MIT or Apache-2.0, bevy.org). Written anew. (own) A step is weighed by the light that is lost in it, so that few steps are as bright as many, and
		// the light around by how much fog there is: Bevy adds all of it also where a ray only touches the volume. Shadows are looked up once for each step.
		struct FogVolume {
			// From the world, seen from the camera, to the box: its three rows.
			x: vec4f,
			y: vec4f,
			z: vec4f,
			// To the world, seen from the camera.
			relative_from_clip: mat4x4f,
			// What light in it is multiplied by.
			color: vec3f,
			density: f32,
			ambient: vec3f,
			absorption: f32,
			texture_offset: vec3f,
			scattering: f32,
			asymmetry: f32,
			jitter: f32,
			steps: u32,
			frame: f32,
			// One bit for each sun that shines in it.
			suns: u32,
			lamp_count: u32,
			layers: u32,
			// In tinyecs_points.
			lamps: array<vec4u, 4>,
		}
		@group(1) @binding(0) var<uniform> volume: FogVolume;
		#ifdef DENSITY
		@group(1) @binding(1) var densities: texture_2d_array<f32>;
		@group(1) @binding(2) var density_sampler: sampler;
		#endif
		#ifdef MULTISAMPLED
		@group(2) @binding(0) var depths: texture_depth_multisampled_2d;
		#else
		@group(2) @binding(0) var depths: texture_depth_2d;
		#endif

		fn density_at(relative: vec3f) -> f32 {
		#ifdef DENSITY
			let at = vec3f(dot(volume.x, vec4f(relative, 1)), dot(volume.y, vec4f(relative, 1)), dot(volume.z, vec4f(relative, 1))) + 0.5 + volume.texture_offset;
			let count = f32(volume.layers);
			let layer = fract(at.z) * count - 0.5;
			let first = i32(floor(layer) + count) % i32(count);
			let second = (first + 1) % i32(count);
			let there = mix(textureSampleLevel(densities, density_sampler, at.xy, first, 0).r, textureSampleLevel(densities, density_sampler, at.xy, second, 0).r, fract(layer));
			return volume.density * there;
		#else
			return volume.density;
		#endif
		}

		fn sun_reaches(i: u32, P: vec3f) -> f32 {
			let light = &lights.directional[i];
			let count = (*light).cascade_count;
			let depth = -(view.view_from_world * vec4f(P, 1)).z;
			let ends = select(vec4u(0), vec4u(1), (vec4f(depth) >= (*light).far_bounds) & (vec4u(0, 1, 2, 3) < vec4u(count)));
			let cascade = ends.x + ends.y + ends.z + ends.w;
			if (cascade == count) {
				return 1;
			}
			let clip = ((*light).clip_from_world[cascade] * vec4f(P + (*light).shadow_depth_bias * (*light).direction_to_light, 1)).xyz;
			if (any(abs(clip.xy) > vec2f(1)) || clip.z < 0 || clip.z > 1) {
				return 1;
			}
			return textureSampleCompareLevel(shadow_maps, shadow_sampler, clip.xy * vec2f(0.5, -0.5) + 0.5, (*light).shadow_layer + i32(cascade), clip.z);
		}

		// How much light of a point or spot light gets to a place.
		fn lamp_reaches(light: PointLight, P: vec3f) -> f32 {
			let to_light = light.position - P;
			let distance_square = dot(to_light, to_light);
			let direction = normalize_or_zero(to_light);
			let cone = saturate(dot(light.direction, -direction) * light.cone_scale + light.cone_offset);
			let reaches = getDistanceAttenuation(distance_square, light.inverse_square_range) * cone * cone;
			if (reaches <= 0 || light.shadow_layer < 0) {
				return reaches;
			}
			let there = P + light.shadow_depth_bias * direction;
			if (light.cone_scale != 0) {
				let clip = lights.spot_clip_from_world[light.shadow_layer] * vec4f(there, 1);
				if (clip.w <= 0) {
					return reaches;
				}
				return reaches * textureSampleCompareLevel(shadow_maps, shadow_sampler, clip.xy / clip.w * vec2f(0.5, -0.5) + 0.5, light.shadow_layer, clip.z / clip.w);
			}
		#ifdef POINT_SHADOWS
			let cube = light.shadow_layer;
			let from_light = there - light.position;
			let far = abs(from_light);
			let depth = lights.point_near_z[cube / 4][cube % 4] / max(far.x, max(far.y, far.z));
			return reaches * sample_shadow_cubemap_hardware(from_light * vec3f(1, 1, -1), depth, cube);
		#else
			return reaches;
		#endif
		}

		// How much of the light that comes from L goes on along a ray, by Henyey and Greenstein.
		fn phase(asymmetry: f32, cosine: f32) -> f32 {
			let square = asymmetry * asymmetry;
			let base = max(1 + square - 2 * asymmetry * cosine, 1e-4);
			return (1 - square) / (4 * 3.14159265 * base * sqrt(base));
		}

		fn relative_at(ndc: vec2f, depth: f32) -> vec4f {
			return volume.relative_from_clip * vec4f(ndc, depth, 1);
		}

		@fragment fn fragment(@builtin(position) position: vec4f, @location(0) uv: vec2f) -> @location(0) vec4f {
			let ndc = vec2f(uv.x * 2 - 1, 1 - uv.y * 2);
			let begin = relative_at(ndc, 1);
			let further = relative_at(ndc, 0.5);
			let origin = begin.xyz / begin.w;
			let direction = normalize(further.xyz / further.w - origin);
			// Up to what is seen. Where that is nothing, w is 0.
			let end = relative_at(ndc, textureLoad(depths, vec2i(position.xy), 0));
			let seen = select(1e30, dot(end.xyz / end.w - origin, direction), end.w > 1e-20);

			let from_box = vec3f(dot(volume.x, vec4f(origin, 1)), dot(volume.y, vec4f(origin, 1)), dot(volume.z, vec4f(origin, 1)));
			var along = vec3f(dot(volume.x.xyz, direction), dot(volume.y.xyz, direction), dot(volume.z.xyz, direction));
			along = select(along, vec3f(1e-9), abs(along) < vec3f(1e-9));
			let a = (-0.5 - from_box) / along;
			let b = (0.5 - from_box) / along;
			let enters = min(a, b);
			let leaves = max(a, b);
			let near = max(max(enters.x, max(enters.y, enters.z)), 0);
			let far = min(min(leaves.x, min(leaves.y, leaves.z)), seen);
			if (far <= near) {
				discard;
			}

			var suns = array<f32, 4>();
			for (var i = 0u; i < lights.directional_count; i++) {
				if ((volume.suns >> i & 1) == 1) {
					suns[i] = phase(volume.asymmetry, dot(lights.directional[i].direction_to_light, direction));
				}
			}
			let extinction = volume.absorption + volume.scattering;
			let albedo = volume.scattering / max(extinction, 1e-20);
			let step = (far - near) / f32(volume.steps);
			// Interleaved gradient noise, by Jimenez.
			let noise = fract(52.9829189 * fract(dot(position.xy + 5.588238 * volume.frame, vec2f(0.06711056, 0.00583715))));
			let start = near + step * (0.5 + (noise - 0.5) * volume.jitter);
			var left = 1.0;
			var light = vec3f(0);
			for (var i = 0u; i < volume.steps; i++) {
				let relative = origin + direction * (start + f32(i) * step);
				let density = density_at(relative);
				if (density <= 0) {
					continue;
				}
				let P = relative + view.world_position;
				var here = vec3f(0);
				for (var sun = 0u; sun < lights.directional_count; sun++) {
					if ((volume.suns >> sun & 1) == 1) {
		#ifdef ATMOSPHERE
						here += lights.directional[sun].color * suns[sun] * sun_reaches(sun, P) * tinyecs_sun_through_air(sun, P);
		#else
						here += lights.directional[sun].color * suns[sun] * sun_reaches(sun, P);
		#endif
					}
				}
				for (var lamp = 0u; lamp < volume.lamp_count; lamp++) {
					let it = tinyecs_points[volume.lamps[lamp / 4][lamp % 4]];
					here += it.color * lamp_reaches(it, P);
				}
				let through = exp(-step * density * extinction);
				light += (here * volume.color * albedo + volume.ambient) * left * (1 - through);
				left *= through;
				if (left < 0.001) {
					break;
				}
			}
			return vec4f(tone_mapping(vec4f(tinyecs_limited(light, view.tonemapping), 1)).rgb, 1 - left);
		}
		""";

	[InlineArray(MaxLamps)]
	private struct Lamps
	{
		private int _first;
	}

	// FogVolume in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 512)]
	private struct Uniform
	{
		public Vector4 X, Y, Z;
		public Matrix4x4 RelativeFromClip;
		public Vector3 Color;
		public float Density;
		public Vector3 Ambient;
		public float Absorption;
		public Vector3 TextureOffset;
		public float Scattering;
		public float Asymmetry, Jitter;
		public int Steps;
		public float Frame;
		public uint Suns;
		public int LampCount, Layers;
		private readonly int _gap;
		public Lamps Lamps;
	}

	// Of FogVolume in the shader.
	private const int UniformSize = 256;

	private struct Volume
	{
		public ulong Entity;
		public FogVolume Fog;
		public Matrix4x4 World, FromWorld;
		/// <summary>Of the ball around it.</summary>
		public float Radius;
		public RenderLayers Layers;
	}

	/// <summary>A volume in a view: what it binds, and the part of the picture that it is in.</summary>
	private readonly record struct Shown(int View, bool HasTexture, BindGroupId Group, int Uniform, int X, int Y, int Width, int Height);

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly LightUniforms _lights;
	private readonly BindGroupLayoutId _viewLayout;
	private readonly Handle<Shader> _vertex, _shader;
	private readonly GpuBuffer<Uniform> _uniforms = new("fog volumes", BufferUsage.Uniform);
	private readonly List<Volume> _volumes = [];
	private readonly List<(float Distance, int Index)> _order = [];
	private readonly List<Shown> _shown = [];
	// Of each that is shown.
	private readonly List<Handle<Image>> _textures = [];
	// Of the frame.
	private readonly List<BindGroupId> _groups = [];
	// Of each view, null where there is none.
	private readonly List<BindGroupId> _depths = [];
	private readonly HashSet<ulong> _tooMany = [];
	// By the layout of the lights, and by what the pipeline is defined with.
	private readonly Dictionary<BindGroupLayoutId, int[]> _pipelineLayouts = [];
	private readonly int[] _defines = new int[8];
	private BindGroupLayoutId _plain, _textured, _depth, _multisampledDepth;

	private VolumetricFogRender(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_lights = render.App.GetResource<LightUniforms>();
		_viewLayout = render.App.GetResource<ViewUniforms>().Layout;
		(_vertex, _shader) = (render.App.GetResource<Blitter>().Shader, shader);
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has the effect.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		BindingLayout uniform = new(0, BindingKind.Uniform, ShaderStages.Fragment, UniformSize, HasOffset: true);
		_plain = _device.CreateLayout("fog volume", [uniform]);
		_textured = _device.CreateLayout("fog volume with a texture", [uniform, new(1, BindingKind.TextureArray, ShaderStages.Fragment), new(2, BindingKind.Sampler, ShaderStages.Fragment)]);
		_depth = _device.CreateLayout("depth behind fog", [new(0, BindingKind.DepthTexture, ShaderStages.Fragment)]);
		_multisampledDepth = _device.CreateLayout("depth behind fog", [new(0, BindingKind.MultisampledDepthTexture, ShaderStages.Fragment)]);
		for (var i = 0; i < _defines.Length; i++)
		{
			string[] names = [.. (string[])(_device.CanReadCubeArrays ? ["POINT_SHADOWS"] : []), .. (string[])((i & 1) > 0 ? ["DENSITY"] : []), .. (string[])((i & 2) > 0 ? ["MULTISAMPLED"] : []),
				.. (string[])((i & 4) > 0 ? LightUniforms.DefinesOf(LightParts.Air) : [])];
			_defines[i] = _pipelines.AddDefines(names);
		}
	}

	/// <summary>Brings the <see cref="FogVolume"/>s of the game to the renderer, and draws them.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<FogVolume, Transform>(() => new Transform());
		app.RequireComponent<FogVolume, Visibility>();
		var render = RenderApp.Of(app);
		render.Own(new VolumetricFogRender(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::volumetric_fog", Source = ShaderSource })));
		app.AddSystem((Query<View<FogVolume, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> volumes, RenderRes<VolumetricFogRender> fog) => fog.Value.Extract(volumes))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<VolumetricFogRender> fog, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<ExtractedLights> lights, Res<LightChoices> choices)
				=> fog.Value.Prepare(views.Value.Views, prepasses.Value, lights.Value, choices.Value))
			.InStage(RenderSteps.Prepare).Build();
		render.App.AddSystem((Res<VolumetricFogRender> fog, Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures, Res<ViewUniforms> uniforms, Res<PassState> state)
				=> fog.Value.Draw(current.Value.Index, views.Value.Views, prepasses.Value, textures.Value, uniforms.Value, state.Value))
			.InStage(RenderSteps.Core3d).InSet(EffectSets.Fog).Build();
	}

	private void Extract(Query<View<FogVolume, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> volumes)
	{
		_volumes.Clear();
		foreach (var (entity, fog, at, shown, layers) in volumes)
		{
			ref readonly var it = ref fog.Ref;
			var world = at.Ref.Value;
			if (!shown.Ref.Value || !(it.DensityFactor > 0) || !(it.Absorption >= 0) || !(it.Scattering >= 0) || !(it.Absorption + it.Scattering > 0) || !(MathF.Abs(it.ScatteringAsymmetry) <= 1)
				|| !ExtractedLight.IsFinite(it.DensityTextureOffset + ColorOf(it) + new Vector3(it.DensityFactor + it.Absorption + it.Scattering))
				|| !Matrix4x4.Invert(world, out var fromWorld) || !float.IsFinite(fromWorld.GetDeterminant()))
				continue;
			var radius = 0.5f * (new Vector3(world.M11, world.M12, world.M13).Length() + new Vector3(world.M21, world.M22, world.M23).Length() + new Vector3(world.M31, world.M32, world.M33).Length());
			_volumes.Add(new() { Entity = entity.Ref, Fog = it, World = world, FromWorld = fromWorld, Radius = radius, Layers = layers.IsValid() ? layers.Ref : new() });
		}
	}

	private static Vector3 ColorOf(in FogVolume fog) => fog.FogColor.ToLinear().AsVector3() * fog.LightTint.ToLinear().AsVector3() * fog.LightIntensity;

	private void Prepare(List<ExtractedView> views, Prepasses prepasses, ExtractedLights lights, LightChoices choices)
	{
		_uniforms.Clear();
		_shown.Clear();
		ReleaseGroups();
		if (!prepasses.IsWanted || _volumes.Count == 0)
			return;
		for (var i = 0; i < views.Count; i++)
		{
			ref readonly var view = ref CollectionsMarshal.AsSpan(views)[i];
			ref readonly var prepass = ref prepasses[i];
			_depths.Add(default);
			if (prepass.Fog is not { } fog || !_lights.CanBind(i) || !TryGetRelative(view, out var relativeFromClip))
				continue;
			var first = _shown.Count;
			Order(view);
			foreach (var (_, index) in _order)
				Add(i, view, prepass, fog, CollectionsMarshal.AsSpan(_volumes)[index], relativeFromClip, lights, choices);
			if (_shown.Count > first)
				_depths[i] = _device.CreateBindGroup("depth behind fog", prepass.Samples > 1 ? _multisampledDepth : _depth, [new(0, prepass.Depth)]);
		}
		_uniforms.Upload(_device);
		for (var i = 0; i < _shown.Count && _uniforms.Buffer.IsNotNull; i++)
		{
			var shown = _shown[i];
			var density = default(GpuImage);
			var binding = new Binding(0, _uniforms.Buffer, size: UniformSize);
			if (shown.HasTexture)
				_images.TryGet(_textures[i], ViewKind.Array, out density);
			var group = shown.HasTexture ? _device.CreateBindGroup("fog volume", _textured, [binding, new(1, density.View), new(2, density.Sampler)]) : _device.CreateBindGroup("fog volume", _plain, [binding]);
			_groups.Add(group);
			_shown[i] = shown with { Group = group };
		}
	}

	// From clip space with its jitter to the world, seen from the camera: far from the origin that is exact where the world is not.
	private static bool TryGetRelative(in ExtractedView view, out Matrix4x4 relativeFromClip)
	{
		var fromWorld = view.ViewFromWorld;
		fromWorld.Translation = default;
		return Matrix4x4.Invert(fromWorld * view.Jittered(view.ClipFromView), out relativeFromClip);
	}

	// The farthest first, as each lies over those behind it.
	private void Order(in ExtractedView view)
	{
		_order.Clear();
		for (var i = 0; i < _volumes.Count; i++)
		{
			ref readonly var volume = ref CollectionsMarshal.AsSpan(_volumes)[i];
			if (volume.Layers.Intersects(view.Layers) && view.Frustum.Intersects(volume.World.Translation, volume.Radius))
				_order.Add((-Vector3.DistanceSquared(volume.World.Translation, view.WorldPosition), i));
		}
		_order.Sort();
	}

	private void Add(int index, in ExtractedView view, in PrepassView prepass, in VolumetricFog settings, in Volume volume, in Matrix4x4 relativeFromClip, ExtractedLights lights, LightChoices choices)
	{
		ref readonly var fog = ref volume.Fog;
		GpuImage density = default;
		// Not there yet, or no array, which was reported: no fog.
		var hasTexture = fog.DensityTexture != default;
		if (hasTexture && !_images.TryGet(fog.DensityTexture, ViewKind.Array, out density) || !TryGetPart(view, volume.World, out var x, out var y, out var width, out var height))
			return;
		var m = volume.FromWorld;
		var camera = Vector3.Transform(view.WorldPosition, m);
		Uniform uniform = new()
		{
			X = new(m.M11, m.M21, m.M31, camera.X),
			Y = new(m.M12, m.M22, m.M32, camera.Y),
			Z = new(m.M13, m.M23, m.M33, camera.Z),
			RelativeFromClip = relativeFromClip,
			Color = ColorOf(fog) * view.Exposure,
			Density = fog.DensityFactor,
			Ambient = fog.FogColor.ToLinear().AsVector3() * settings.AmbientColor.ToLinear().AsVector3() * settings.AmbientIntensity,
			Absorption = fog.Absorption,
			TextureOffset = fog.DensityTextureOffset,
			Scattering = fog.Scattering,
			Asymmetry = fog.ScatteringAsymmetry,
			Jitter = Math.Clamp(settings.Jitter, 0, 1),
			Steps = Math.Min(settings.StepCount, MaxSteps),
			Frame = prepass.HasTaa ? prepass.Record.Frame % 64 : 0,
			Layers = density.Layers,
		};
		var suns = choices.DirectionalOf(index);
		for (var i = 0; i < suns.Count; i++)
			uniform.Suns |= lights.Directional[suns[i]].IsVolumetric ? 1u << i : 0;
		var (first, count) = _lights.PointsOf(index);
		var points = choices.PointsOf(index);
		for (var i = 0; i < count; i++)
		{
			ref readonly var light = ref CollectionsMarshal.AsSpan(lights.Lights)[points[i]];
			if (!light.IsVolumetric || Vector3.Distance(light.ReachCenter, volume.World.Translation) > light.Reach + volume.Radius)
				continue;
			if (uniform.LampCount < MaxLamps)
				uniform.Lamps[uniform.LampCount++] = first + i;
			else if (_tooMany.Add(volume.Entity))
				_device.Errors.Add("lights", $"The {nameof(FogVolume)} of entity {volume.Entity} is reached by more than {MaxLamps} point and spot lights: the nearest {MaxLamps} to the camera shine in it.");
		}
		_shown.Add(new(index, hasTexture, default, _uniforms.Add(uniform), x, y, width, height));
		_textures.Add(fog.DensityTexture);
	}

	// The rectangle around the box in the picture; all of it when a corner is behind the camera.
	private static bool TryGetPart(in ExtractedView view, in Matrix4x4 world, out int x, out int y, out int width, out int height)
	{
		var clip = world * view.Jittered(view.ClipFromWorld);
		var (low, high) = (new Vector2(float.PositiveInfinity), new Vector2(float.NegativeInfinity));
		for (var i = 0; i < 8; i++)
		{
			var corner = Vector4.Transform(new Vector3((i & 1) - 0.5f, (i >> 1 & 1) - 0.5f, (i >> 2) - 0.5f), clip);
			var at = corner.W > 1e-4f ? new Vector2(corner.X, -corner.Y) / corner.W : new(float.NaN);
			(low, high) = (Vector2.Min(low, at), Vector2.Max(high, at));
			if (corner.W <= 1e-4f)
			{
				(low, high) = (-Vector2.One, Vector2.One);
				break;
			}
		}
		var size = new Vector2(view.Viewport.Width, view.Viewport.Height);
		low = Vector2.Clamp((low * 0.5f + new Vector2(0.5f)) * size, Vector2.Zero, size);
		high = Vector2.Clamp((high * 0.5f + new Vector2(0.5f)) * size, Vector2.Zero, size);
		(x, y) = ((int)low.X, (int)low.Y);
		(width, height) = ((int)MathF.Ceiling(high.X) - x, (int)MathF.Ceiling(high.Y) - y);
		return width > 0 && height > 0;
	}

	private void Draw(int index, List<ExtractedView> views, Prepasses prepasses, CameraTextures textures, ViewUniforms uniforms, PassState state)
	{
		if (index >= _depths.Count || _depths[index].IsNull)
			return;
		ref readonly var prepass = ref prepasses[index];
		// Over the picture: glass and what a camera leaves open keep their share of what is behind.
		var pass = _device.BeginPass("volumetric fog", new(textures.Get(views[index]).View, LoadOp.Load));
		state.Begin(pass);
		uniforms.Bind(state, index);
		if (_lights.TryBind(state, index))
		{
			state.SetBindGroup(2, _depths[index]);
			foreach (var shown in _shown)
			{
				var kind = (shown.HasTexture ? 1 : 0) + (prepass.Samples > 1 ? 2 : 0);
				if (shown.View != index || shown.Group.IsNull || !_pipelines.TryGet(new(_vertex, _shader, _defines[kind + (_lights.Parts.Has(LightParts.Air) ? 4 : 0)], LayoutOf(kind), prepass.Format, 1, BlendMode.Blend), out var pipeline))
					continue;
				state.SetPipeline(pipeline);
				state.SetBindGroup(1, shown.Group, (uint)(shown.Uniform * sizeof(Uniform)));
				pass.SetScissor(shown.X, shown.Y, shown.Width, shown.Height);
				state.Draw(3, 1, 0);
			}
		}
		pass.End();
	}

	private int LayoutOf(int kind)
	{
		var lights = _lights.LayoutOf(withBehind: false);
		if (!_pipelineLayouts.TryGetValue(lights, out var layouts))
		{
			layouts = new int[4];
			for (var i = 0; i < layouts.Length; i++)
				layouts[i] = _pipelines.AddLayout([_viewLayout, (i & 1) > 0 ? _textured : _plain, (i & 2) > 0 ? _multisampledDepth : _depth, lights]);
			_pipelineLayouts.Add(lights, layouts);
		}
		return layouts[kind];
	}

	private void ReleaseGroups()
	{
		foreach (var group in _groups)
			_device.Release(group);
		foreach (var group in _depths)
			_device.Release(group);
		_groups.Clear();
		_depths.Clear();
		_textures.Clear();
	}

	public void Dispose()
	{
		ReleaseGroups();
		_uniforms.Dispose();
		_device.Release(_plain);
		_device.Release(_textured);
		_device.Release(_depth);
		_device.Release(_multisampledDepth);
		(_plain, _textured, _depth, _multisampledDepth) = (default, default, default, default);
	}
}
