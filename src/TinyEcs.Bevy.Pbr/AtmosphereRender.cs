using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Resource of the render app: the <see cref="Atmosphere"/>. Its tables are drawn before all else: what the air lets through and how light goes to and fro in it whenever the air is another one, and for each
/// camera with <see cref="AtmosphereSettings"/> its sky and the light between it and what it sees. The lit shaders read the last, and the first, from one texture; the sky is drawn by this, as a <see cref="Skybox"/> is.
/// </summary>
internal sealed unsafe class AtmosphereRender : IDrawer, IDisposable
{
	/// <summary>What the shaders of the tables and the lit ones have in common.</summary>
	public const string ImportSource = """
		// The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): functions.wesl and bruneton_functions.wesl of bevy_pbr/src/atmosphere, after "Precomputed Atmospheric Scattering" by
		// Bruneton and Neyret. Written anew.
		// Everywhere: ends are the radius of the ground and that of the end of the air, r is how far from the middle of the planet a place is, and mu the cosine between up and a direction there.
		const tinyecs_air_size = vec2f(256, 128);

		fn tinyecs_air_meets_ground(ends: vec2f, r: f32, mu: f32) -> bool {
			return mu < 0 && r * r * (mu * mu - 1) + ends.x * ends.x >= 0;
		}

		// To the end of the air.
		fn tinyecs_air_way(ends: vec2f, r: f32, mu: f32) -> f32 {
			return max(-r * mu + sqrt(max(r * r * (mu * mu - 1) + ends.y * ends.y, 0)), 0);
		}

		// What gets through all of the air. The table is the upper left part of a texture, or all of one.
		fn tinyecs_air_through(table: texture_2d<f32>, smooth_sampler: sampler, ends: vec2f, r: f32, mu: f32) -> vec3f {
			let highest = sqrt((ends.y - ends.x) * (ends.y + ends.x));
			let rho = sqrt(max((r - ends.x) * (r + ends.x), 0));
			let least = ends.y - r;
			let at = saturate(vec2f((tinyecs_air_way(ends, r, mu) - least) / (rho + highest - least), rho / highest));
			return textureSampleLevel(table, smooth_sampler, (at * (tinyecs_air_size - 1) + 0.5) / vec2f(textureDimensions(table)), 0).rgb;
		}

		// The same on the way to a sun of that size, of which the ground may hide a part.
		fn tinyecs_air_sun(table: texture_2d<f32>, smooth_sampler: sampler, ends: vec2f, r: f32, mu: f32, size: f32) -> vec3f {
			let horizon = -sqrt(max((r - ends.x) * (r + ends.x), 0)) / r;
			let seen = smoothstep(-0.5, 0.5, (mu - horizon) / max(size, 1e-4));
			return tinyecs_air_through(table, smooth_sampler, ends, r, max(mu, horizon)) * seen;
		}
		""";

	public const string ShaderSource = """
		#import tinyecs::atmosphere
		// The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): the shaders of bevy_pbr/src/atmosphere, after "A Scalable and Production Ready Sky and Atmosphere Rendering Technique" by
		// Hillaire. Written anew.
		// What differs: fragment shaders draw the tables; what lies between the camera and what it sees is one march for each distance, not one for all, and how much gets through there is in the
		// table too, as what gets through all of the air says little of it along the horizon; steps get longer the farther away they are;
		// the height in the picture of the sky goes to straight up and straight down from every height; and the ground is lit wherever it ends the way.
		struct Term {
			absorption: vec3f,
			// 0 linear, 1 exponential, 2 a tent.
			falloff: u32,
			scattering: vec3f,
			// 0 to all sides, 1 Rayleigh, 2 Mie.
			phase: u32,
			shape: vec2f,
			asymmetry: f32,
		}
		// Directions have up as y.
		struct Sun {
			direction: vec3f,
			size: f32,
			color: vec3f,
			// How bright it is itself.
			disk: f32,
		}
		struct Air {
			terms: array<Term, 8>,
			albedo: vec3f,
			term_count: u32,
			ends: vec2f,
			// Of the camera.
			r: f32,
			// As far as the light between the camera and what it sees is known.
			range: f32,
			suns: array<Sun, 4>,
			// To the upper left of the picture, and from there to its other sides.
			look: vec3f,
			sun_count: u32,
			right: vec3f,
			sky_samples: u32,
			down: vec3f,
			near_samples: u32,
			exposure: f32,
			// As view.tonemapping.
			curve: u32,
			// 64 and 20, for the table of what goes to and fro. Not in the shader: the compiler of Direct3D would unroll the loops, for a second.
			bounce_directions: u32,
			bounce_steps: u32,
		}
		#ifdef SKY
		#import tinyecs::tonemapping
		@group(1) @binding(0) var<uniform> air: Air;
		@group(1) @binding(1) var through_table: texture_2d<f32>;
		@group(1) @binding(3) var sky_table: texture_2d<f32>;
		@group(1) @binding(4) var smooth_sampler: sampler;
		@group(1) @binding(5) var tone_table: texture_2d<f32>;
		@group(1) @binding(6) var tone_sampler: sampler;
		#else
		@group(0) @binding(0) var<uniform> air: Air;
		@group(0) @binding(1) var through_table: texture_2d<f32>;
		@group(0) @binding(2) var bounce_table: texture_2d<f32>;
		@group(0) @binding(3) var sky_table: texture_2d<f32>;
		@group(0) @binding(4) var smooth_sampler: sampler;
		#endif

		const PI = 3.14159265;
		const SKY_SIZE = vec2f(400, 200);
		const BOUNCE_SIZE = 32.0;

		struct Varyings { @builtin(position) position: vec4f, @location(0) uv: vec2f }

		// One triangle, twice as wide and high as the picture, as far away as anything can be. uv is 0 at the upper left.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> Varyings {
			let uv = vec2f(f32((i << 1u) & 2u), f32(i & 2u));
			return Varyings(vec4f(uv.x * 2 - 1, 1 - uv.y * 2, 0, 1), uv);
		}

		// How far below the horizontal the ground begins, not above 0.
		fn horizon() -> f32 {
			return -atan2(sqrt(max((air.r - air.ends.x) * (air.r + air.ends.x), 0)), air.ends.x);
		}

		fn sky_uv(direction: vec3f) -> vec2f {
			let above = asin(clamp(direction.y, -1, 1)) - horizon();
			let share = above / select(PI / 2 + horizon(), PI / 2 - horizon(), above > 0);
			let at = vec2f(atan2(direction.x, -direction.z) / (2 * PI) + 0.5, 0.5 + 0.5 * sign(share) * sqrt(saturate(abs(share))));
			return (at * (SKY_SIZE - 1) + 0.5) / SKY_SIZE;
		}

		#ifdef SKY
		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let direction = normalize(air.look + in.uv.x * air.right + in.uv.y * air.down);
			var light = textureSampleLevel(sky_table, smooth_sampler, sky_uv(direction), 0).rgb;
			var left = vec3f(0);
			// What a pixel is wide.
			let width = length(air.right) * fwidth(in.uv.x) / length(air.look + in.uv.x * air.right + in.uv.y * air.down);
			if (!tinyecs_air_meets_ground(air.ends, air.r, direction.y)) {
				left = tinyecs_air_through(through_table, smooth_sampler, air.ends, air.r, direction.y);
				for (var i = 0u; i < air.sun_count; i++) {
					let radius = 0.5 * air.suns[i].size;
					// More exact than an angle that comes from a cosine.
					let off = length(direction - air.suns[i].direction);
					light += left * air.suns[i].color * air.suns[i].disk * (1 - smoothstep(radius - width, radius + width, off));
				}
			}
			light = tinyecs_limited(light * air.exposure, air.curve);
		#ifdef BEHIND
			return tinyecs_tone_mapping(air.curve, vec4f(light, 1 - dot(left, vec3f(1.0 / 3))), tone_table, tone_sampler);
		#else
			return tinyecs_tone_mapping(air.curve, vec4f(light, 1), tone_table, tone_sampler);
		#endif
		}
		#else

		struct Medium { extinction: vec3f, scattering: vec3f }

		fn thickness(i: u32, r: f32) -> f32 {
			// 1 on the ground.
			let p = 1 - saturate((r - air.ends.x) / (air.ends.y - air.ends.x));
			let shape = air.terms[i].shape;
			if (air.terms[i].falloff == 1) {
				let least = exp(-1 / shape.x);
				return (exp((p - 1) / shape.x) - least) / (1 - least);
			}
			if (air.terms[i].falloff == 2) {
				return max(0, 1 - abs(p - shape.x) / (0.5 * shape.y));
			}
			return p;
		}

		fn medium_at(r: f32) -> Medium {
			var medium = Medium(vec3f(0), vec3f(0));
			for (var i = 0u; i < air.term_count; i++) {
				let share = thickness(i, r);
				medium.scattering += share * air.terms[i].scattering;
				medium.extinction += share * (air.terms[i].scattering + air.terms[i].absorption);
			}
			return medium;
		}

		// To the ground or the end of the air.
		fn way_of(r: f32, mu: f32) -> f32 {
			if (tinyecs_air_meets_ground(air.ends, r, mu)) {
				return max(-r * mu - sqrt(max(r * r * (mu * mu - 1) + air.ends.x * air.ends.x, 0)), 0);
			}
			return tinyecs_air_way(air.ends, r, mu);
		}

		fn sun_at(r: f32, mu: f32, size: f32) -> vec3f {
			return tinyecs_air_sun(through_table, smooth_sampler, air.ends, r, mu, size);
		}

		fn phase(i: u32, along: f32) -> f32 {
			if (air.terms[i].phase == 1) {
				return 3 / (16 * PI) * (1 + along * along);
			}
			if (air.terms[i].phase == 2) {
				let g = air.terms[i].asymmetry;
				let d = max(1 + g * g - 2 * g * along, 1e-6);
				return (1 - g * g) / (4 * PI * d * sqrt(d));
			}
			return 1 / (4 * PI);
		}

		// The light that comes from a direction, of the air as far as t, and of the ground there.
		fn march(direction: vec3f, t: f32, samples: u32, with_ground: bool) -> vec3f {
			var light = vec3f(0);
			var through = vec3f(1);
			for (var step = 0u; step < samples; step++) {
				let ends = vec2f(f32(step), f32(step + 1)) / f32(samples);
				let middle = (f32(step) + 0.5) / f32(samples);
				let size = t * (ends.y * ends.y - ends.x * ends.x);
				let place = vec3f(0, air.r, 0) + t * middle * middle * direction;
				let far = length(place);
				let r = clamp(far, air.ends.x, air.ends.y);
				let medium = medium_at(r);
				var here = vec3f(0);
				for (var sun = 0u; sun < air.sun_count; sun++) {
					let mu = dot(place, air.suns[sun].direction) / far;
					let along = dot(direction, air.suns[sun].direction);
					var sent = vec3f(0);
					for (var i = 0u; i < air.term_count; i++) {
						sent += thickness(i, r) * phase(i, along) * air.terms[i].scattering;
					}
					let bounce_uv = (saturate(vec2f(mu * 0.5 + 0.5, (r - air.ends.x) / (air.ends.y - air.ends.x))) * (BOUNCE_SIZE - 1) + 0.5) / BOUNCE_SIZE;
					let bounced = textureSampleLevel(bounce_table, smooth_sampler, bounce_uv, 0).rgb;
					here += air.suns[sun].color * (sun_at(r, mu, air.suns[sun].size) * sent + bounced * medium.scattering);
				}
				let left = exp(-medium.extinction * size);
				light += through * here * (1 - left) / max(medium.extinction, vec3f(1e-12));
				through *= left;
			}
			if (with_ground && tinyecs_air_meets_ground(air.ends, air.r, direction.y)) {
				let up = normalize(vec3f(0, air.r, 0) + t * direction);
				for (var sun = 0u; sun < air.sun_count; sun++) {
					let mu = dot(up, air.suns[sun].direction);
					light += through * air.suns[sun].color * sun_at(air.ends.x, mu, air.suns[sun].size) * max(mu, 0) * air.albedo / PI;
				}
			}
			return light;
		}

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
		#ifdef THROUGH
			let at = (in.position.xy - 0.5) / (tinyecs_air_size - 1);
			let highest = sqrt((air.ends.y - air.ends.x) * (air.ends.y + air.ends.x));
			let rho = at.y * highest;
			let r = sqrt(rho * rho + air.ends.x * air.ends.x);
			let least = air.ends.y - r;
			let t = least + at.x * (rho + highest - least);
			let mu = clamp(select((highest * highest - rho * rho - t * t) / (2 * r * t), 1.0, t < 1), -1, 1);
			var depth = vec3f(0);
			for (var i = 0u; i < 40; i++) {
				let along = t * (f32(i) + 0.5) / 40;
				depth += medium_at(sqrt(r * r + along * along + 2 * r * mu * along)).extinction * t / 40;
			}
			return vec4f(exp(-depth), 1);
		#endif
		#ifdef BOUNCES
			// How much light goes to and fro until it is lost, for a sun of 1.
			let at = (in.position.xy - 0.5) / (BOUNCE_SIZE - 1);
			let sun = vec3f(0, at.x * 2 - 1, sqrt(max(1 - (at.x * 2 - 1) * (at.x * 2 - 1), 0)));
			let r = mix(air.ends.x, air.ends.y, clamp(at.y, 0.0001, 0.9999));
			var second = vec3f(0);
			var again = vec3f(0);
			for (var i = 0u; i < air.bounce_directions; i++) {
				let y = 1 - (f32(i) + 0.5) * 2 / f32(air.bounce_directions);
				let around = f32(i) * 2.39996323;
				let direction = vec3f(sqrt(1 - y * y) * cos(around), y, sqrt(1 - y * y) * sin(around));
				let t = way_of(r, y);
				var through = vec3f(1);
				for (var step = 0u; step < air.bounce_steps; step++) {
					let place = vec3f(0, r, 0) + direction * t * (f32(step) + 0.5) / f32(air.bounce_steps);
					let far = length(place);
					let medium = medium_at(far);
					let left = exp(-medium.extinction * t / f32(air.bounce_steps));
					let sent = through * medium.scattering * (1 - left) / max(medium.extinction, vec3f(1e-12));
					again += sent;
					second += sent * sun_at(clamp(far, air.ends.x, air.ends.y), dot(place, sun) / far, 0.0093) / (4 * PI);
					through *= left;
				}
				if (tinyecs_air_meets_ground(air.ends, r, y)) {
					let mu = dot(normalize(vec3f(0, r, 0) + direction * t), sun);
					second += through * sun_at(air.ends.x, mu, 0.0093) * max(mu, 0) * air.albedo / PI;
				}
			}
			let count = f32(air.bounce_directions);
			return vec4f(second / count / max(1 - again / count, vec3f(0.01)), 1);
		#endif
		#ifdef SKY_VIEW
			let at = (in.position.xy - 0.5) / (SKY_SIZE - 1) * 2 - 1;
			let height = horizon() + at.y * abs(at.y) * select(PI / 2 + horizon(), PI / 2 - horizon(), at.y > 0);
			let around = at.x * PI;
			let direction = vec3f(cos(height) * sin(around), sin(height), -cos(height) * cos(around));
			return vec4f(min(march(direction, way_of(air.r, direction.y), air.sky_samples, true), vec3f(65504)), 1);
		#endif
		#ifdef BETWEEN
			if (in.position.y < tinyecs_air_size.y) {
				return textureLoad(through_table, vec2u(in.position.xy), 0);
			}
			// Of each camera two rows: how much is left of what is there, and what comes to it.
			let is_light = (vec2u(in.position.xy).y / 32) % 2 == 1;
			let pixel = vec2u(in.position.xy) % 32;
			let uv = vec2f(pixel) / 31;
			let direction = normalize(air.look + uv.x * air.right + uv.y * air.down);
			let t = air.range * f32(vec2u(in.position.xy).x / 32 + 1) / 32;
			// As logarithms, so that what is between two pixels is right.
			if (!is_light) {
				var depth = vec3f(0);
				for (var i = 0u; i < air.near_samples; i++) {
					depth += medium_at(length(vec3f(0, air.r, 0) + direction * t * (f32(i) + 0.5) / f32(air.near_samples))).extinction;
				}
				return vec4f(max(-depth * t / f32(air.near_samples), vec3f(-60)), 1);
			}
			return vec4f(log(clamp(march(direction, t, air.near_samples, false), vec3f(1e-6), vec3f(65504))), 1);
		#endif
		#ifdef AROUND
			let direction = normalize(air.look + in.uv.x * air.right + in.uv.y * air.down);
			return textureSampleLevel(sky_table, smooth_sampler, sky_uv(direction), 0);
		#endif
		}
		#endif
		""";

	// Term in the shader.
	[StructLayout(LayoutKind.Sequential, Size = 48)]
	private struct Term
	{
		public Vector3 Absorption;
		public uint Falloff;
		public Vector3 Scattering;
		public uint Phase;
		public Vector2 Shape;
		public float Asymmetry;
	}

	/// <summary>Sun in the shader.</summary>
	private record struct Sun(Vector3 Direction, float Size, Vector3 Color, float Disk);

	[InlineArray(MaxTerms)]
	private struct Terms
	{
		private Term _first;
	}

	[InlineArray(LightChoices.MaxDirectional)]
	private struct Suns
	{
		private Sun _first;
	}

	// Air in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 768)]
	private struct Uniform
	{
		public Terms Terms;
		public Vector3 Albedo;
		public int TermCount;
		public float Inner, Outer, Radius, Range;
		public Suns Suns;
		public Vector3 Look;
		public int SunCount;
		public Vector3 Right;
		public int SkySamples;
		public Vector3 Down;
		public int NearSamples;
		public float Exposure;
		public uint Curve;
		public int BounceDirections, BounceSteps;
	}

	/// <summary>A camera that sees the air, in this frame or in the last one.</summary>
	private sealed class Seen
	{
		public int View;
		public Vector3 Up;
		public float Scale;
		public Vector4 SunSizes;
		public TextureId Sky;
		public TextureViewId SkyView;
		public BindGroupId Group;
	}

	/// <summary>The image that stands for the sky of the air, where the surroundings of something are asked for. No asset has it.</summary>
	public static readonly Handle<Image> Around = new(uint.MaxValue, uint.MaxValue);

	/// <summary>Terms that a <see cref="ScatteringMedium"/> has at most.</summary>
	public const int MaxTerms = 8;

	// The cube has no smaller levels: a sky without its sun has nothing small in it that a rough surface could miss.
	private const int AirSize = 608, ThroughWidth = 256, ThroughHeight = 128, BounceSize = 32, SkyWidth = 400, SkyHeight = 200, Slice = 32, Slices = 32, AroundWidth = 128, MaxSamples = 256;
	private const TextureFormat Format = TextureFormat.Rgba16Float;
	private const string Label = "atmosphere";

	private static readonly ScatteringMedium s_earth = ScatteringMedium.Earth;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly ToneTable _table;
	private readonly EnvironmentMaps _environment;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer, _skyLayout;
	private readonly int[] _skyDefines = [];
	private readonly PipelineKey _through, _bounces, _skyView, _between, _around;
	private readonly GpuBuffer<Uniform> _uniforms = new(Label, BufferUsage.Uniform);
	private readonly List<(ulong Camera, AtmosphereSettings Settings)> _settings = [];
	private readonly List<(ulong Light, SunDisk Disk)> _disks = [];
	// The first _count are of this frame.
	private readonly List<Seen> _seen = [];
	private int _count;
	// What the game has, and the middle of the planet; no medium when there is none.
	private (Atmosphere Atmosphere, ScatteringMedium? Medium, Vector3 Center, float Scale) _air;
	// What the tables are made of, and FramesSent when they were drawn: while it is the same, that frame did not reach the GPU.
	private (float Inner, float Outer, Vector3 Albedo, ScatteringMedium? Medium) _made, _aroundMade;
	private uint _madeIn, _aroundIn;
	private BindGroupLayoutId _layout;
	private SamplerId _sampler;
	private TextureId _black, _throughTexture, _bounceTexture, _betweenTexture, _aroundTexture;
	private TextureViewId _blackView, _throughView, _bounceView, _aroundView;
	private int _rows;
	// What was around when the cube was drawn.
	private (float Radius, int Count, Suns Suns, Vector3 Up) _aroundOf;
	private uint _aroundVersion;
	private bool _reported;

	private AtmosphereRender(RenderApp render, EnvironmentMaps environment, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_table = render.App.GetResource<ToneTable>();
		(_environment, _shader) = (environment, shader);
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		_layout = _device.CreateLayout(Label, [
			new(0, BindingKind.Uniform, ShaderStages.Fragment, AirSize, HasOffset: true),
			new(1, BindingKind.Texture, ShaderStages.Fragment),
			new(2, BindingKind.Texture, ShaderStages.Fragment),
			new(3, BindingKind.Texture, ShaderStages.Fragment),
			new(4, BindingKind.Sampler, ShaderStages.Fragment),
			new(5, BindingKind.Texture, ShaderStages.Fragment),
			new(6, BindingKind.Sampler, ShaderStages.Fragment)]);
		var layout = _pipelines.AddLayout([_layout]);
		_skyLayout = _pipelines.AddLayout([render.App.GetResource<ViewUniforms>().Layout, _layout]);
		_skyDefines = [_pipelines.AddDefines("SKY"), _pipelines.AddDefines("SKY", "BEHIND")];
		_through = new(shader, shader, _pipelines.AddDefines("THROUGH"), layout, Format, 1, BlendMode.Replace);
		_bounces = _through with { Defines = _pipelines.AddDefines("BOUNCES") };
		_skyView = _through with { Defines = _pipelines.AddDefines("SKY_VIEW") };
		_between = _through with { Defines = _pipelines.AddDefines("BETWEEN") };
		_around = _through with { Defines = _pipelines.AddDefines("AROUND") };
	}

	/// <summary>What the lit shaders read: what is between each camera and what it sees, below the table of what the air lets through.</summary>
	public TextureViewId Between { get; private set; }

	/// <summary>Another one for each <see cref="Between"/>.</summary>
	public uint Version { get; private set; }

	/// <summary>Whether a camera sees the air in this frame.</summary>
	public bool IsSeen => _count > 0;

	/// <summary>How often the cube of the sky was drawn.</summary>
	internal int Arounds { get; private set; }

	/// <summary>Brings the <see cref="Atmosphere"/> of the game to the renderer.</summary>
	public static void AddTo(App app)
	{
		if (!app.HasResource<Assets<ScatteringMedium>>())
			app.AddResource(new Assets<ScatteringMedium>());
		var render = app.GetResource<RenderApp>();
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::atmosphere", Source = ImportSource });
		var environment = render.App.GetResource<EnvironmentMaps>();
		render.Own(environment.Air = new AtmosphereRender(render, environment, shaders.Add(new() { ImportName = "tinyecs::atmosphere_tables", Source = ShaderSource })));
		app.AddSystem((Query<View<Atmosphere, GlobalTransform>, Optional<GlobalTransform>> airs, Query<View<AtmosphereSettings>> settings, Query<View<SunDisk>> disks, Res<Assets<ScatteringMedium>> media,
				RenderRes<AtmosphereRender> air) => air.Value.Extract(airs, settings, disks, media.Value))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<AtmosphereRender> air, Res<ExtractedViews> views, Res<ExtractedLights> lights) => air.Value.Prepare(views.Value.Views, lights.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Before(EnvironmentMaps.Filtering).Build();
		render.App.AddSystem((Res<AtmosphereRender> air, Res<SkyboxDrawer> skies, Res<RenderPhases> phases) => air.Value.Queue(skies.Value, phases.Value))
			.InStage(RenderSteps.Queue).After(SkyboxDrawer.Queued).Build();
	}

	/// <summary>The sky as a picture of the surroundings, at the place of the first camera that sees it. Its version is another one whenever it looks different.</summary>
	public bool TryGetAround(out GpuImage cube)
	{
		cube = new() { Texture = _aroundTexture, View = _aroundView, Sampler = _sampler, Width = AroundWidth, Height = AroundWidth, Version = _aroundVersion };
		return _count > 0 && _aroundView.IsNotNull;
	}

	/// <summary>Tells the lit shaders of a view about the air.</summary>
	public void AddTo(ref MoreLight light, int view)
	{
		for (var i = 0; i < _count; i++)
		{
			var seen = _seen[i];
			if (seen.View != view)
				continue;
			ref readonly var uniform = ref _uniforms.Items[i];
			(light.AirUp, light.AirRadius, light.AirScale, light.SunSizes) = (seen.Up, uniform.Radius, 1 / seen.Scale, seen.SunSizes);
			(light.AirInner, light.AirOuter, light.AirRange, light.AirRow) = (uniform.Inner, uniform.Outer, uniform.Range, ThroughHeight + i * 2 * Slice);
		}
	}

	private void Extract(Query<View<Atmosphere, GlobalTransform>, Optional<GlobalTransform>> airs, Query<View<AtmosphereSettings>> settings, Query<View<SunDisk>> disks, Assets<ScatteringMedium> media)
	{
		_air = default;
		var chosen = ulong.MaxValue;
		foreach (var (entity, air, at) in airs)
		{
			// Not the first one in storage, which any other component changes.
			if (entity.Ref > chosen)
				continue;
			chosen = entity.Ref;
			ref readonly var it = ref air.Ref;
			var medium = s_earth;
			// Not there yet: no air so far.
			if (it.Medium != default && !media.TryGet(it.Medium, out medium!))
			{
				_air = default;
				continue;
			}
			var world = at.IsValid() ? at.Ref.Value : Matrix4x4.CreateTranslation(0, -it.InnerRadius, 0);
			var scale = new Vector3(world.M11, world.M12, world.M13).Length();
			var isRight = it.InnerRadius > 0 && it.OuterRadius > it.InnerRadius && scale > 0 && ScatteringTerm.IsWithin(it.GroundAlbedo, 1) && ExtractedLight.IsFinite(world.Translation + new Vector3(it.OuterRadius * scale))
				&& medium.Terms.Length <= MaxTerms;
			foreach (ref readonly var term in medium.Terms.AsSpan())
				isRight &= term.IsRight(it.OuterRadius - it.InnerRadius);
			if (!isRight && !_reported)
			{
				_reported = true;
				_device.Errors.Add("lights", $"The {nameof(Atmosphere)} of entity {entity.Ref} makes no sense, or its medium has more than {MaxTerms} terms: it is left out.");
			}
			_air = (it, isRight ? medium : null, world.Translation, scale);
		}
		_settings.Clear();
		foreach (var (camera, setting) in settings)
			_settings.Add((camera.Ref, setting.Ref));
		_disks.Clear();
		foreach (var (light, disk) in disks)
			_disks.Add((light.Ref, disk.Ref));
	}

	private void Prepare(List<ExtractedView> views, ExtractedLights lights)
	{
		_uniforms.Clear();
		_count = 0;
		for (var i = 0; _air.Medium is not null && i < views.Count; i++)
		{
			ref readonly var view = ref CollectionsMarshal.AsSpan(views)[i];
			// A camera without a perspective looks along the ground from many places at once.
			if (!view.Is3d || view.ClipFromView.M34 == 0)
				continue;
			foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_settings))
			{
				if (entry.Camera == view.Camera && entry.Settings.IsOn)
					See(i, view, entry.Settings, lights);
			}
		}
		for (var i = _seen.Count - 1; i >= _count; i--)
		{
			Release(_seen[i]);
			_seen.RemoveAt(i);
		}
		if (_count == 0)
		{
			ReleaseTables();
			return;
		}
		var mustDrawAround = MustDrawAround();
		if (mustDrawAround)
			AddSides(views[_seen[0].View]);
		_uniforms.Upload(_device);
		if (_uniforms.Buffer.IsNull || !MakeTextures() || !DrawTables())
		{
			_count = 0;
			return;
		}
		if (mustDrawAround)
			DrawAround();
	}

	private void See(int index, in ExtractedView view, in AtmosphereSettings settings, ExtractedLights lights)
	{
		if (_seen.Count == _count)
			_seen.Add(new());
		var seen = _seen[_count++];
		var (atmosphere, medium, center, scale) = _air;
		// With floats a camera would jump by half a metre.
		var (x, y, z) = (((double)view.WorldPosition.X - center.X) / scale, ((double)view.WorldPosition.Y - center.Y) / scale, ((double)view.WorldPosition.Z - center.Z) / scale);
		var radius = Math.Sqrt(x * x + y * y + z * z);
		seen.Up = radius > 0 ? new((float)(x / radius), (float)(y / radius), (float)(z / radius)) : Vector3.UnitY;
		(seen.View, seen.Scale, seen.SunSizes) = (index, scale, default);
		var toAir = ToAir(seen.Up);
		Uniform uniform = new()
		{
			Albedo = atmosphere.GroundAlbedo,
			TermCount = medium!.Terms.Length,
			Inner = atmosphere.InnerRadius,
			Outer = atmosphere.OuterRadius,
			Radius = Math.Clamp((float)radius, atmosphere.InnerRadius, atmosphere.OuterRadius),
			Range = settings.AerialViewLutMaxDistance,
			SkySamples = Math.Min(settings.SkyViewLutSamples, MaxSamples),
			NearSamples = Math.Min(settings.AerialViewLutSamples, MaxSamples),
			Exposure = view.Exposure,
			Curve = view.IsHdr ? 0 : _table.CurveOf(view.Tonemapping),
			BounceDirections = 64,
			BounceSteps = 20,
		};
		for (var i = 0; i < medium.Terms.Length; i++)
		{
			ref readonly var term = ref medium.Terms[i];
			uniform.Terms[i] = new()
			{
				Absorption = term.Absorption, Scattering = term.Scattering, Falloff = (uint)term.Falloff.Kind, Shape = new(term.Falloff.A, term.Falloff.B), Phase = (uint)term.Phase.Kind, Asymmetry = term.Phase.Asymmetry,
			};
		}
		// The same ones in the same order as LightChoices has them.
		foreach (ref readonly var light in CollectionsMarshal.AsSpan(lights.Directional))
		{
			if (!light.Layers.Intersects(view.Layers) || uniform.SunCount == LightChoices.MaxDirectional)
				continue;
			var disk = DiskOf(light.Entity);
			seen.SunSizes[uniform.SunCount] = disk.AngularSize;
			// Its light, by how much of the sky it covers.
			var brightness = disk.AngularSize > 0 ? disk.Intensity * 4 / (MathF.PI * disk.AngularSize * disk.AngularSize) : 0;
			uniform.Suns[uniform.SunCount++] = new(Vector3.Transform(light.ToLight, toAir), disk.AngularSize, light.Color, float.IsFinite(brightness) ? MathF.Max(brightness, 0) : 0);
		}
		var slope = new Vector2(1 / view.ClipFromView.M11, 1 / view.ClipFromView.M22);
		SetLook(ref uniform, Look(new(-slope.X, slope.Y, -1), view.WorldFromView), Look(new(2 * slope.X, 0, 0), view.WorldFromView), Look(new(0, -2 * slope.Y, 0), view.WorldFromView), toAir);
		_uniforms.Add(uniform);

		static Vector3 Look(Vector3 direction, in Matrix4x4 worldFromView) => Vector3.TransformNormal(direction, worldFromView);
	}

	private static void SetLook(ref Uniform uniform, Vector3 look, Vector3 right, Vector3 down, Quaternion toAir)
		=> (uniform.Look, uniform.Right, uniform.Down) = (Vector3.Transform(look, toAir), Vector3.Transform(right, toAir), Vector3.Transform(down, toAir));

	private SunDisk DiskOf(ulong light)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_disks))
		{
			if (entry.Light == light)
				return float.IsFinite(entry.Disk.AngularSize) ? entry.Disk : SunDisk.Off;
		}
		return new();
	}

	// The shortest way that brings what is up in the world to y.
	private static Quaternion ToAir(Vector3 up)
		=> up.Y < -0.99999f ? new(1, 0, 0, 0) : Quaternion.Normalize(new(Vector3.Cross(up, Vector3.UnitY), 1 + up.Y));

	// A cube of the sky costs a filter of 60 passes: it is made anew when its light is another one by about 2 percent, by where the suns are, how bright they are, and how high the camera is.
	private bool MustDrawAround()
	{
		const float Farthest = 0.25f * MathF.PI / 180;
		if (!_environment.Uses(Around))
			return false;
		ref readonly var now = ref _uniforms.Items[0];
		var isSame = _aroundView.IsNotNull && _aroundIn != _images.FramesSent && IsMade() && _aroundMade == _made && now.SunCount == _aroundOf.Count && IsNear(_seen[0].Up, _aroundOf.Up, Farthest)
			&& MathF.Abs(now.Radius - _aroundOf.Radius) <= MathF.Min(0.05f * (now.Radius - now.Inner + 100), (now.Outer - now.Inner) / 1000);
		for (var i = 0; isSame && i < now.SunCount; i++)
		{
			var (a, b) = (now.Suns[i], _aroundOf.Suns[i]);
			isSame = IsNear(a.Direction, b.Direction, StepOf(a.Direction.Y)) && Vector3.Distance(a.Color, b.Color) <= 0.02f * a.Color.Length() && a.Size == b.Size;
		}
		if (!isSame)
			_aroundOf = (now.Radius, now.SunCount, now.Suns, _seen[0].Up);
		return !isSame;

		// By the difference, as a cosine is not exact enough.
		static bool IsNear(Vector3 a, Vector3 b, float most) => Vector3.DistanceSquared(a, b) < most * most;

		// How far a sun may move: the lower it is, the faster the light goes. Farther than 18 degrees below the ground there is none left.
		static float StepOf(float height) => height < -0.31f ? Farthest : Math.Clamp(0.015f * height, 0.01f * MathF.PI / 180, Farthest);
	}

	// Each side of a cube as a picture that the first camera takes.
	private void AddSides(in ExtractedView view)
	{
		var toAir = ToAir(_seen[0].Up);
		// As EnvironmentMaps looks from the middle of one: to the upper left, to the right and down. The space of a cube is left-handed.
		ReadOnlySpan<(Vector3 Look, Vector3 Right, Vector3 Down)> sides = [
			(new(1, 1, 1), new(0, 0, -2), new(0, -2, 0)), (new(-1, 1, -1), new(0, 0, 2), new(0, -2, 0)), (new(-1, 1, -1), new(2, 0, 0), new(0, 0, 2)),
			(new(-1, -1, 1), new(2, 0, 0), new(0, 0, -2)), (new(-1, 1, 1), new(2, 0, 0), new(0, -2, 0)), (new(1, 1, -1), new(-2, 0, 0), new(0, -2, 0))];
		Vector3 toWorld = new(1, 1, -1);
		foreach (var (look, right, down) in sides)
		{
			var side = _uniforms.Items[0];
			SetLook(ref side, look * toWorld, right * toWorld, down * toWorld, toAir);
			_uniforms.Add(side);
		}
	}

	private bool IsMade() => _throughView.IsNotNull && _made == (_air.Atmosphere.InnerRadius, _air.Atmosphere.OuterRadius, _air.Atmosphere.GroundAlbedo, _air.Medium);

	private bool MakeTextures()
	{
		if (_sampler.IsNull)
		{
			_sampler = _device.CreateSampler(Label + " sampler", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false));
			_black = _device.CreateTexture("no " + Label, new(1, 1, Format, TextureUsage.Sampled)); // nothing is written
			_blackView = _device.CreateView("no " + Label, _black, new(Format));
			(_throughTexture, _throughView) = Make("what air lets through", ThroughWidth, ThroughHeight);
			(_bounceTexture, _bounceView) = Make("bounces in air", BounceSize, BounceSize);
			_made = default;
		}
		if (_rows != _count)
		{
			_device.Release(Between);
			_device.Release(_betweenTexture);
			(_betweenTexture, Between) = Make("air between", Slice * Slices, ThroughHeight + _count * 2 * Slice);
			_rows = _count;
			Version++;
		}
		var isThere = _sampler.IsNotNull && _blackView.IsNotNull && _throughView.IsNotNull && _bounceView.IsNotNull && Between.IsNotNull;
		for (var i = 0; i < _count; i++)
		{
			if (_seen[i].Sky.IsNull)
				(_seen[i].Sky, _seen[i].SkyView) = Make("sky of the air", SkyWidth, SkyHeight);
			isThere &= _seen[i].SkyView.IsNotNull;
		}
		// Tried anew in the next frame.
		if (!isThere)
			ReleaseTables();
		return isThere;
	}

	private (TextureId, TextureViewId) Make(string name, int width, int height)
	{
		var texture = _device.CreateTexture(name, new(width, height, Format, TextureUsage.Target | TextureUsage.Sampled));
		return (texture, texture.IsNull ? default : _device.CreateView(name + " view", texture, new(Format)));
	}

	private BindGroupId GroupOf(TextureViewId through, TextureViewId bounces, TextureViewId sky) => _device.CreateBindGroup(Label, _layout, [
		new(0, _uniforms.Buffer, size: AirSize), new(1, through), new(2, bounces), new(3, sky), new(4, _sampler), new(5, _table.View), new(6, _table.Sampler)]);

	// Each needs those before. False when the GPU refused any of it, which was reported.
	private bool DrawTables()
	{
		if (!_pipelines.TryGet(_through, out var through) || !_pipelines.TryGet(_bounces, out var bounces) || !_pipelines.TryGet(_skyView, out var skyView) || !_pipelines.TryGet(_between, out var between))
			return false;
		if (!IsMade() || _madeIn == _images.FramesSent)
		{
			if (!DrawOne(through, _throughView, _blackView, _blackView) || !DrawOne(bounces, _bounceView, _throughView, _blackView))
				return false;
			_made = (_air.Atmosphere.InnerRadius, _air.Atmosphere.OuterRadius, _air.Atmosphere.GroundAlbedo, _air.Medium);
			_madeIn = _images.FramesSent;
		}
		var group = GroupOf(_throughView, _bounceView, _blackView);
		if (group.IsNull)
			return false;
		for (var i = 0; i < _count; i++)
			Draw(skyView, _seen[i].SkyView, group, i);

		var pass = _device.BeginPass(Label, new(Between, LoadOp.Clear));
		pass.SetPipeline(between);
		pass.SetBindGroup(0, group, 0);
		pass.SetScissor(0, 0, ThroughWidth, ThroughHeight);
		pass.Draw(3);
		for (var i = 0; i < _count; i++)
		{
			pass.SetBindGroup(0, group, (uint)(i * sizeof(Uniform)));
			pass.SetScissor(0, ThroughHeight + i * 2 * Slice, Slice * Slices, 2 * Slice);
			pass.Draw(3);
		}
		pass.End();
		_device.Release(group);
		return true;
	}

	private bool DrawOne(PipelineId pipeline, TextureViewId target, TextureViewId through, TextureViewId bounces)
	{
		var group = GroupOf(through, bounces, _blackView);
		if (group.IsNull)
			return false;
		Draw(pipeline, target, group, 0);
		_device.Release(group);
		return true;
	}

	private void Draw(PipelineId pipeline, TextureViewId target, BindGroupId group, int uniform)
	{
		var pass = _device.BeginPass(Label, new(target, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group, (uint)(uniform * sizeof(Uniform)));
		pass.Draw(3);
		pass.End();
	}

	private void DrawAround()
	{
		if (_aroundTexture.IsNull)
		{
			const string Name = "sky all around";
			_aroundTexture = _device.CreateTexture(Name, new(AroundWidth, AroundWidth, Format, TextureUsage.Target | TextureUsage.Sampled, Layers: 6));
			_aroundView = _aroundTexture.IsNull ? default : _device.CreateView(Name + " view", _aroundTexture, new(Format, Kind: ViewKind.Cube));
		}
		var group = !_pipelines.TryGet(_around, out var pipeline) || _aroundView.IsNull ? default : GroupOf(_throughView, _bounceView, _seen[0].SkyView);
		var isDrawn = group.IsNotNull;
		for (var i = 0; isDrawn && i < 6; i++)
		{
			var side = _device.CreateView("side of the sky", _aroundTexture, new(Format, Layer: i));
			if (side.IsNull)
				isDrawn = false;
			else
				Draw(pipeline, side, group, _count + i);
			_device.Release(side);
		}
		_device.Release(group);
		if (!isDrawn)
		{
			ReleaseAround();
			return;
		}
		(_aroundIn, _aroundVersion, _aroundMade) = (_images.FramesSent, _aroundVersion + 1, _made);
		Arounds++;
	}

	private void Queue(SkyboxDrawer skies, RenderPhases phases)
	{
		for (var i = 0; i < _seen.Count; i++)
		{
			var seen = _seen[i];
			_device.Release(seen.Group);
			seen.Group = i < _count ? GroupOf(_throughView, _bounceView, seen.SkyView) : default;
			if (seen.Group.IsNotNull)
				phases[seen.View].Transparent.Add(new() { Z = float.NegativeInfinity, Drawer = _drawer, Instance = 2 * i + (skies.Shows(seen.View) ? 1 : 0) });
		}
	}

	/// <summary>Nothing: there is one sky in a view, and <see cref="Queue"/> made all for it.</summary>
	public void Prepare(int view, Span<PhaseItem> run) { }

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var (index, defines) = (batch[0].Instance / 2, _skyDefines[batch[0].Instance % 2]);
		if (!_pipelines.TryGet(new(_shader, _shader, defines, _skyLayout, pass.Format, pass.Samples, BlendMode.BlendWithDepth), out var pipeline))
			return;
		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, _seen[index].Group, (uint)(index * sizeof(Uniform)));
		pass.State.Draw(3, 1, 0);
	}

	public void Dispose()
	{
		ReleaseTables();
		_uniforms.Dispose();
		_device.Release(_layout);
		_layout = default;
	}

	private void Release(Seen seen)
	{
		_device.Release(seen.Group);
		_device.Release(seen.SkyView);
		_device.Release(seen.Sky);
		(seen.Group, seen.SkyView, seen.Sky) = (default, default, default);
	}

	private void ReleaseAround()
	{
		_device.Release(_aroundView);
		_device.Release(_aroundTexture);
		(_aroundView, _aroundTexture) = (default, default);
	}

	private void ReleaseTables()
	{
		foreach (var seen in _seen)
			Release(seen);
		ReleaseAround();
		foreach (var view in (ReadOnlySpan<TextureViewId>)[Between, _blackView, _throughView, _bounceView])
			_device.Release(view);
		foreach (var texture in (ReadOnlySpan<TextureId>)[_betweenTexture, _black, _throughTexture, _bounceTexture])
			_device.Release(texture);
		_device.Release(_sampler);
		(Between, _blackView, _throughView, _bounceView, _betweenTexture, _black, _throughTexture, _bounceTexture, _sampler, _rows) = (default, default, default, default, default, default, default, default, default, 0);
	}
}
