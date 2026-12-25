using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: smooth things mirror what else is in the picture, as a wet street does. What is not in the picture, behind something, or beyond its edge, they cannot mirror: there
/// it is what is around, as without the effect. It needs <see cref="Msaa.Off"/>, without which it is left out, which is reported, and brings <see cref="Hdr"/>, without which it does nothing. With numbers that make no sense it does nothing.
/// </summary>
/// <remarks>Of the opaque things alone. What they mirror is the picture of the last frame.</remarks>
public record struct ScreenSpaceReflections()
{
	/// <summary>From which <see cref="StandardMaterial.PerceptualRoughness"/> on, and from which on fully: 0.08 to 0.12. What is smoother has the map of the surroundings, which is sharper.</summary>
	public Vector2 MinPerceptualRoughness = new(0.08f, 0.12f);
	/// <summary>From which on it gets less, and up to which: 0.55 to 0.6.</summary>
	public Vector2 MaxPerceptualRoughness = new(0.55f, 0.6f);
	/// <summary>How thick things are taken to be, in metres, as only their fronts are known: 0.25.</summary>
	public float Thickness = 0.25f;
	/// <summary>At how many places on its way a mirrored ray is compared with the picture: 10. What is thinner than what is between them may be missed.</summary>
	public int LinearSteps = 10;
	/// <summary>Above 1 the places are closer together near the surface: 1.</summary>
	public float LinearMarchExponent = 1;
	/// <summary>How far from the edge of the picture what is mirrored begins, and from where on it is fully there, as a part of its size: 0 and 0, so not at all.</summary>
	public Vector2 EdgeFadeout;
	/// <summary>How often the way between the two places before and behind a surface is halved, to find it: 5.</summary>
	public int BisectionSteps = 5;
	/// <summary>Whether it then goes straight to where the surface should be: true.</summary>
	public bool UseSecant = true;

	internal readonly bool IsOn => LinearSteps > 0 && BisectionSteps >= 0 && Thickness is > 0 and < float.PositiveInfinity && LinearMarchExponent is > 0 and < float.PositiveInfinity
		&& IsRange(MinPerceptualRoughness) && IsRange(MaxPerceptualRoughness) && IsRange(EdgeFadeout);

	private static bool IsRange(Vector2 range) => range.X >= 0 && range.X <= range.Y && range.Y <= 1;
}

/// <summary>
/// Resource of the render app: for each camera with <see cref="ScreenSpaceReflections"/> keeps the picture of the last frame, and after the prepass looks up in it what each pixel would mirror if it were smooth. The
/// lit shaders take that by their roughness from the levels of the texture.
/// </summary>
internal sealed unsafe class ReflectionRender : IDisposable
{
	/// <summary>The search is that of Bevy 0.20 (MIT or Apache-2.0, bevy.org), written anew. Its vertex shader is that of the <see cref="Blitter"/>.</summary>
	public const string ShaderSource = """
		struct Reflections {
			// With the jitter of the depth.
			clip_from_view: mat4x4f,
			view_from_clip: mat4x4f,
			world_from_view: mat4x4f,
			// Of a depth z: (x z + y) / (z z + w) in front of the camera.
			distance: vec4f,
			edge_fadeout: vec2f,
			thickness: f32,
			exponent: f32,
			steps: u32,
			halvings: u32,
			use_secant: u32,
			// Another in each frame with TAA, which mixes them.
			frame: f32,
		}
		@group(0) @binding(0) var<uniform> settings: Reflections;
		@group(0) @binding(1) var depths: texture_depth_2d;
		@group(0) @binding(2) var normals: texture_2d<f32>;
		@group(0) @binding(3) var motions: texture_2d<f32>;
		@group(0) @binding(4) var picture: texture_2d<f32>;
		// Clamps to the edge.
		@group(0) @binding(5) var bilinear: sampler;

		fn distance_of(depth: f32) -> f32 {
			let parts = settings.distance;
			let below = parts.z * depth + parts.w;
			// Nothing is there, and the camera sees without end.
			return select((parts.x * depth + parts.y) / below, 1e9, depth <= 0 || below == 0);
		}
		// How far the ray is behind what is seen at its place, below 0 while it is in front. Between the pixels the depth of something flat is exactly what is mixed of them, so that a floor does not hit itself,
		// and at the edge of a thing that would be a wall that is not there: so x is behind that and the nearest pixel, and y behind one of them.
		fn gap_at(ray: vec3f, size: vec2f) -> vec2f {
			let place = (ray.xy * vec2f(0.5, -0.5) + 0.5) * size;
			let last = vec2i(size) - 1;
			let corner = floor(place - 0.5);
			let part = place - 0.5 - corner;
			let a = clamp(vec2i(corner), vec2i(0), last);
			let b = clamp(vec2i(corner) + 1, vec2i(0), last);
			let mixed = distance_of(mix(mix(textureLoad(depths, a, 0), textureLoad(depths, vec2i(b.x, a.y), 0), part.x),
				mix(textureLoad(depths, vec2i(a.x, b.y), 0), textureLoad(depths, b, 0), part.x), part.y));
			let nearest = distance_of(textureLoad(depths, clamp(vec2i(place), vec2i(0), last), 0));
			let ray_distance = distance_of(max(ray.z, 1e-9));
			return ray_distance - vec2f(max(mixed, nearest) * 1.00001, min(mixed, nearest));
		}
		// By their bits, as compilers take all to be numbers.
		fn are_numbers(v: vec4f) -> bool {
			return all((bitcast<vec4u>(v) & vec4u(0x7fffffffu)) < vec4u(0x7f800000u));
		}

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let size = vec2f(textureDimensions(depths));
			let pixel = vec2i(uv * size);
			let depth = textureLoad(depths, pixel, 0);
			let packed = textureLoad(normals, pixel, 0);
			if (depth <= 0 || packed.a == 0) {
				return vec4f(0);
			}
			let there = settings.view_from_clip * vec4f(uv.x * 2 - 1, 1 - uv.y * 2, depth, 1);
			let P = there.xyz / there.w;
			// A camera that is scaled has long axes: so normalize.
			let N = normalize((packed.xyz * 2 - 1) * mat3x3f(settings.world_from_view[0].xyz, settings.world_from_view[1].xyz, settings.world_from_view[2].xyz));
			let is_flat = settings.clip_from_view[2][3] == 0;
			let R = reflect(select(normalize(P), vec3f(0, 0, -1), is_flat), N);

			// The way to where the ray leaves what the camera sees.
			let start = settings.clip_from_view * vec4f(P + N * 0.002 * abs(P.z), 1);
			let way = settings.clip_from_view * vec4f(R, 0);
			let room = array<vec2f, 6>(vec2f(start.w - start.x, way.w - way.x), vec2f(start.w + start.x, way.w + way.x), vec2f(start.w - start.y, way.w - way.y),
				vec2f(start.w + start.y, way.w + way.y), vec2f(start.w - start.z, way.w - way.z), vec2f(start.z, way.z));
			var length_of_way = 1e5;
			for (var i = 0; i < 6; i++) {
				if (room[i].y < 0) {
					length_of_way = min(length_of_way, max(room[i].x, 0) / -room[i].y);
				}
			}
			let end = start + way * length_of_way;
			if (start.w <= 0 || end.w <= 0) {
				return vec4f(0);
			}
			let first = start.xyz / start.w;
			let last = end.xyz / end.w;
			let steps = clamp(u32(length((last.xy - first.xy) * 0.5 * size)), 2, max(settings.steps, 2));

			// So that few steps look like grain and not like stripes.
			let noise = fract(52.9829189 * fract(dot(vec2f(pixel) + 5.588238 * settings.frame, vec2f(0.06711056, 0.00583715))));
			var before = 0.0;
			var gap_before = vec2f(0);
			var was_behind = false;
			for (var i = 0u; i < steps; i++) {
				let at = pow((f32(i) + 1 - noise) / f32(steps), settings.exponent);
				let gap = gap_at(mix(first, last, at), size);
				if (gap.x > 0 && !was_behind) {
					var near = before;
					var gap_near = gap_before;
					var far = at;
					var gap_far = gap;
					for (var j = 0u; j < settings.halvings; j++) {
						let middle = (near + far) / 2;
						let gap_middle = gap_at(mix(first, last, middle), size);
						if (gap_middle.x > 0) {
							far = middle;
							gap_far = gap_middle;
						} else {
							near = middle;
							gap_near = gap_middle;
						}
					}
					if (settings.use_secant != 0) {
						let straight = mix(near, far, gap_near.x / (gap_near.x - gap_far.x));
						let gap_there = gap_at(mix(first, last, straight), size);
						if (abs(gap_there.x) < gap_far.x * 0.9) {
							far = straight;
							gap_far = gap_there;
						}
					}
					// Farther behind it, the ray goes on behind the thing.
					if (gap_far.y < settings.thickness) {
						return seen_at(mix(first, last, far).xy * vec2f(0.5, -0.5) + 0.5, size);
					}
				}
				was_behind = gap.x > 0;
				before = at;
				gap_before = gap;
			}
			return vec4f(0);
		}

		// The light there, times how much it counts for, which is the alpha.
		fn seen_at(uv: vec2f, size: vec2f) -> vec4f {
			let motion = textureLoad(motions, clamp(vec2i(uv * size), vec2i(0), vec2i(size) - 1), 0).xy;
			let place = uv - motion;
			if (!are_numbers(motion.xyxy) || any(place < vec2f(0)) || any(place > vec2f(1))) {
				return vec4f(0);
			}
			let color = textureSampleLevel(picture, bilinear, place, 0);
			// It would stay for ever, as the next picture has what this one mirrors.
			if (!are_numbers(color)) {
				return vec4f(0);
			}
			let edge = min(min(uv.x, 1 - uv.x), min(uv.y, 1 - uv.y));
			let fade = settings.edge_fadeout;
			return vec4f(color.rgb, 1) * smoothstep(0, 1, saturate((edge - fade.x) / max(fade.y - fade.x, 1e-6)));
		}
		""";

	/// <summary><c>tinyecs::reflections</c>: what a lit shader takes of it.</summary>
	public const string Import = """
		#ifdef SCREEN_SPACE_REFLECTIONS
		@group(3) @binding(20) var tinyecs_reflections: texture_2d<f32>;

		fn tinyecs_reflected_level(uv: vec2f, level: f32, spread: f32) -> vec4f {
			// Four at up to half a pixel of the level: a pixel of a small level would be seen as a square. The first is as it is.
			let half = 0.5 * spread / vec2f(textureDimensions(tinyecs_reflections, u32(level)));
			return (textureSampleLevel(tinyecs_reflections, tinyecs_map_sampler, uv + half * vec2f(-1, -1), level) + textureSampleLevel(tinyecs_reflections, tinyecs_map_sampler, uv + half * vec2f(1, -1), level)
				+ textureSampleLevel(tinyecs_reflections, tinyecs_map_sampler, uv + half * vec2f(-1, 1), level) + textureSampleLevel(tinyecs_reflections, tinyecs_map_sampler, uv + half * vec2f(1, 1), level)) / 4;
		}

		// Light as it is in the picture, times how much of what is around it takes the place of, which is the alpha.
		fn tinyecs_reflected(P: vec3f, perceptual_roughness: f32) -> vec4f {
			// From where on it is there and fully there, and from where on it is less and gone. Without the effect no roughness is within them.
			let ends = unpack4x8unorm(lights.more.reflections);
			let begun = select(smoothstep(0, 1, saturate((perceptual_roughness - ends.x) / max(ends.y - ends.x, 1e-3))), 1.0, perceptual_roughness >= ends.y);
			let left = select(smoothstep(0, 1, saturate((ends.w - perceptual_roughness) / max(ends.w - ends.z, 1e-3))), 1.0, perceptual_roughness <= ends.z);
			let share = begun * left;
			if (share <= 0) {
				return vec4f(0);
			}
			let clip = view.clip_from_world * vec4f(P, 1);
			let uv = clip.xy / clip.w * vec2f(0.5, -0.5) + 0.5;
			// (own) As wide as the lobe of a thing that is as far away as the surface. Bevy asks a few rays of the lobe, which is grain without TAA.
			let size = vec2f(textureDimensions(tinyecs_reflections, 0));
			// 8 levels at most, and no textureNumLevels: Direct3D gives other numbers for such.
			let level = min(log2(max(perceptual_roughness * perceptual_roughness * size.y * 0.25, 1)), min(floor(log2(max(size.x, size.y))), 7));
			return mix(tinyecs_reflected_level(uv, floor(level), saturate(level)), tinyecs_reflected_level(uv, ceil(level), saturate(level)), fract(level)) * share;
		}
		#endif
		""";

	// Reflections in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public Matrix4x4 ClipFromView, ViewFromClip, WorldFromView;
		public Vector4 Distance;
		public Vector2 EdgeFadeout;
		public float Thickness, Exponent;
		public int Steps, Halvings;
		public uint UseSecant;
		public float Frame;
	}

	private const int UniformSize = 240;
	private const TextureFormat Format = TextureFormat.Rgba16Float;
	// More are of no use, and a number without a limit would stop the driver.
	private const int MostSteps = 512, MostHalvings = 32;
	private const int MostLevels = 8;

	/// <summary>Of one camera.</summary>
	private sealed class Textures : IDisposable
	{
		private readonly RenderDevice _device;
		public readonly (int Width, int Height, TextureFormat Picture) Size;
		/// <summary>The picture of a frame before.</summary>
		public readonly TextureId Last;
		public readonly TextureViewId LastView, First, All;
		public readonly GpuImage Reflected;
		/// <summary><see cref="Prepasses.Frame"/> of the picture.</summary>
		public uint Frame;
		public bool Used;

		public Textures(RenderDevice device, (int Width, int Height, TextureFormat Picture) size)
		{
			(_device, Size) = (device, size);
			Last = device.CreateTexture("last picture", new(size.Width, size.Height, size.Picture, TextureUsage.Sampled | TextureUsage.CopyTarget));
			LastView = device.CreateView("last picture view", Last, new(size.Picture));
			var levels = Math.Min(BitOperations.Log2((uint)Math.Max(size.Width, size.Height)) + 1, MostLevels);
			var texture = device.CreateTexture("reflections", new(size.Width, size.Height, Format, TextureUsage.Target | TextureUsage.Sampled, MipLevels: levels));
			First = device.CreateView("reflections target", texture, new(Format, 0));
			All = device.CreateView("reflections view", texture, new(Format));
			Reflected = new() { Texture = texture, Format = Format, Width = size.Width, Height = size.Height, MipLevels = levels, Layers = 1 };
		}

		public bool IsUsable => LastView.IsNotNull && First.IsNotNull && All.IsNotNull;

		public void Dispose()
		{
			_device.Release(LastView);
			_device.Release(Last);
			_device.Release(First);
			_device.Release(All);
			_device.Release(Reflected.Texture);
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Mipmaps _mipmaps;
	private readonly SamplerId _bilinear;
	private readonly PipelineKey _pipeline;
	private readonly GpuBuffer<Uniform> _uniforms = new("reflections uniforms", BufferUsage.Uniform);
	private readonly Dictionary<ulong, Textures> _textures = [];
	// For each view: null without the effect. Only one with a last picture is drawn.
	private readonly List<(Textures? Textures, uint Ends, bool IsDrawn)> _views = [];
	private BindGroupLayoutId _layout;

	private ReflectionRender(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_mipmaps = render.App.GetResource<Mipmaps>();
		_bilinear = render.App.GetResource<ToneTable>().Sampler;
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has the effect.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		_layout = _device.CreateLayout("reflections", [
			new(0, BindingKind.Uniform, ShaderStages.Fragment, UniformSize), new(1, BindingKind.DepthTexture, ShaderStages.Fragment), new(2, BindingKind.Texture, ShaderStages.Fragment),
			new(3, BindingKind.Texture, ShaderStages.Fragment), new(4, BindingKind.Texture, ShaderStages.Fragment), new(5, BindingKind.Sampler, ShaderStages.Fragment)]);
		_pipeline = new(render.App.GetResource<Blitter>().Shader, shader, 0, _pipelines.AddLayout([_layout]), Format, 1, BlendMode.Replace);
	}

	/// <summary>Another one when what <see cref="Of"/> gave is no longer of use.</summary>
	public uint Version { get; private set; }

	/// <summary>Whether a camera has the effect in this frame. Settled before <see cref="LightUniforms.Upload"/>.</summary>
	public bool IsSeen { get; private set; }

	/// <summary>What the lit shaders read for a view, and the ends of its roughness. None, and ends that nothing is within, without the effect, and in the first frame with it.</summary>
	public (TextureViewId Reflected, uint Ends) Of(int view) => _views[view] is ({ } textures, var ends, true) ? (textures.All, ends) : (default, 0x0000ffff);

	public static void AddTo(App app)
	{
		app.RequireComponent<ScreenSpaceReflections, Hdr>();
		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::reflections", Source = Import });
		render.Own(new ReflectionRender(render, shaders.Add(new() { ImportName = "tinyecs::screen_space_reflections", Source = ShaderSource })));
		render.App.AddSystem((Res<ReflectionRender> reflections, Res<ExtractedViews> views, Res<Prepasses> prepasses) => reflections.Value.Prepare(views.Value.Views, prepasses.Value))
			.InStage(RenderSteps.PrepareViews).After(ViewSets.Cameras).Before(ViewSets.Upload).Build();
		render.App.AddSystem((Res<ReflectionRender> reflections, Res<CurrentView> current, Res<Prepasses> prepasses) => reflections.Value.Draw(current.Value.Index, prepasses.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Prepass).After(PrepassSets.Drawn).Build();
		render.App.AddSystem((Res<ReflectionRender> reflections, Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> reflections.Value.Keep(current.Value.Index, views.Value.Views, prepasses.Value, textures.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.PostProcess).After(EffectSets.Transparency).Before(EffectSets.Fog).Build();
	}

	private void Prepare(List<ExtractedView> views, Prepasses prepasses)
	{
		_views.Clear();
		_uniforms.Clear();
		IsSeen = false;
		for (var i = 0; i < views.Count; i++)
		{
			ref readonly var prepass = ref prepasses[i];
			if (!prepass.Exists || prepass.Reflections is not { } effect || !views[i].IsHdr || Get(views[i], prepass.Format) is not { IsUsable: true } textures)
			{
				_views.Add(default);
				_uniforms.Add(default);
				continue;
			}
			var isDrawn = !prepass.Record.IsNew && textures.Frame == prepasses.Frame - 1;
			Vector4 ends = new(effect.MinPerceptualRoughness, effect.MaxPerceptualRoughness.X, effect.MaxPerceptualRoughness.Y);
			ends = Vector4.Round(ends * 255);
			_views.Add((textures, (uint)ends.X | (uint)ends.Y << 8 | (uint)ends.Z << 16 | (uint)ends.W << 24, isDrawn));
			_uniforms.Add(UniformOf(views[i], effect, prepass));
			IsSeen = true;
		}
		if (IsSeen)
			_uniforms.Upload(_device);
		if (_uniforms.Buffer.IsNull || !_pipelines.TryGet(_pipeline, out _))
			for (var i = 0; i < _views.Count; i++)
				_views[i] = _views[i] with { IsDrawn = false };
		foreach (var (camera, textures) in _textures)
		{
			if (!textures.Used)
			{
				textures.Dispose();
				_textures.Remove(camera); // which a dictionary allows while it is walked through
				Version++;
				continue;
			}
			textures.Used = false;
		}
	}

	private static Uniform UniformOf(in ExtractedView view, in ScreenSpaceReflections effect, in PrepassView prepass)
	{
		var clip = view.Jittered(view.ClipFromView);
		Matrix4x4.Invert(clip, out var back);
		return new()
		{
			ClipFromView = clip,
			ViewFromClip = back,
			WorldFromView = view.WorldFromView,
			Distance = new(-back.M33, -back.M43, back.M34, back.M44),
			EdgeFadeout = effect.EdgeFadeout,
			Thickness = effect.Thickness,
			Exponent = effect.LinearMarchExponent,
			Steps = Math.Min(effect.LinearSteps, MostSteps),
			Halvings = Math.Min(effect.BisectionSteps, MostHalvings),
			UseSecant = effect.UseSecant ? 1u : 0,
			Frame = prepass.HasTaa ? prepass.Record.Frame % 64 : 0,
		};
	}

	private Textures Get(in ExtractedView view, TextureFormat format)
	{
		var size = (view.Viewport.Width, view.Viewport.Height, format);
		if (!_textures.TryGetValue(view.Camera, out var textures) || textures.Size != size)
		{
			textures?.Dispose();
			_textures[view.Camera] = textures = new(_device, size);
			Version++;
		}
		textures.Used = true;
		return textures;
	}

	private void Draw(int view, Prepasses prepasses)
	{
		if (_views[view] is not ({ } textures, _, true) || !_pipelines.TryGet(_pipeline, out var pipeline))
			return;
		ref readonly var prepass = ref prepasses[view];
		// Made each time, as the prepass has other textures when a camera comes or goes.
		var group = _device.CreateBindGroup("reflections", _layout, [
			new(0, _uniforms.Buffer, (ulong)(view * sizeof(Uniform)), UniformSize), new(1, prepass.Depth), new(2, prepass.Normal), new(3, prepass.Motion), new(4, textures.LastView), new(5, _bilinear)]);
		// Without a group it is empty: nothing is mirrored.
		var pass = _device.BeginPass("reflections", new(textures.First, LoadOp.Clear));
		if (group.IsNotNull)
		{
			pass.SetPipeline(pipeline);
			pass.SetBindGroup(0, group);
			pass.Draw(3);
		}
		pass.End();
		_device.Release(group);
		_mipmaps.Make(textures.Reflected, _bilinear);
	}

	/// <summary>Before the effects that come after the main pass, or fog and blur would be there twice.</summary>
	private void Keep(int view, List<ExtractedView> views, Prepasses prepasses, CameraTextures cameras)
	{
		if (_views[view].Textures is not { } textures)
			return;
		var picture = cameras.Get(views[view]);
		_device.CopyTexture(picture.Texture, 0, 0, textures.Last, picture.Width, picture.Height);
		textures.Frame = prepasses.Frame;
	}

	public void Dispose()
	{
		foreach (var textures in _textures.Values)
			textures.Dispose();
		_textures.Clear();
		_uniforms.Dispose();
		_device.Release(_layout);
		_layout = default;
	}
}
