using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Resource of the render app: filters the images of each <see cref="GeneratedEnvironmentMapLight"/> that an active camera uses, with a pass for each face and level.</summary>
internal sealed unsafe class EnvironmentMaps : IDisposable
{
	public const string ShaderSource = """
		// The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): environment_filter.wesl of bevy_pbr/src/light_probe, with sample_visible_ggx, ggx_vndf_pdf and
		// G_Smith of pbr_lighting.wesl, written for a surface that is seen from straight ahead, which is all that is asked here.
		// What differs: the samples are not turned by noise, those of the diffuse light are taken from the smaller levels too, and how large a pixel of the source is depends on its place.
		struct Side {
			face: u32,
			// Of the target.
			width: f32,
			// The square of the perceptual one.
			roughness: f32,
			// 1: a copy.
			samples: u32,
		}
		@group(0) @binding(0) var<uniform> side: Side;
		@group(0) @binding(1) var source: texture_cube<f32>;
		@group(0) @binding(2) var source_sampler: sampler;

		const PI = 3.14159265;

		// One triangle, twice as wide and high as the level.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
			return vec4f(f32(i & 1u) * 4 - 1, f32(i >> 1u) * 4 - 1, 0, 1);
		}

		// Where a place on the face is seen from the middle of the cube, in whose space all is here.
		fn direction_of(at: vec2f) -> vec3f {
			switch (side.face) {
				case 0u: { return normalize(vec3f(1, -at.y, -at.x)); }
				case 1u: { return normalize(vec3f(-1, -at.y, at.x)); }
				case 2u: { return normalize(vec3f(at.x, 1, at.y)); }
				case 3u: { return normalize(vec3f(at.x, -1, -at.y)); }
				case 4u: { return normalize(vec3f(at.x, -at.y, 1)); }
				default: { return normalize(vec3f(-at.x, -at.y, -1)); }
			}
		}

		// Between two levels. Not by the sampler: one that does it is anisotropic, and what that makes of a given level is another thing on each graphics API.
		fn light_from(direction: vec3f, level: f32) -> vec3f {
			let above = floor(max(level, 0));
			return mix(textureSampleLevel(source, source_sampler, direction, above).rgb, textureSampleLevel(source, source_sampler, direction, above + 1).rgb, max(level, 0) - above);
		}

		@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
			let N = direction_of(position.xy * 2 / side.width - 1);
			let width = f32(textureDimensions(source).x);
			if (side.samples == 1) {
				return vec4f(light_from(N, log2(width / side.width)), 1);
			}

			// Turned little from pixel to pixel everywhere but around straight down: where it jumps, the pattern of the samples does, and a line crosses the glow of a small sun.
			let pole = 1 / max(1 + N.y, 1e-6);
			let across = select(vec3f(1 - N.x * N.x * pole, -N.x, -N.x * N.z * pole), vec3f(1, 0, 0), N.y < -0.99999);
			let up = cross(N, across);
			let samples = f32(side.samples);
			var sum = vec4f(0);
			for (var i = 0u; i < side.samples; i++) {
				// hammersley_2d
				let xi = vec2f(f32(i) / samples, f32(reverseBits(i)) * 2.3283064365386963e-10);
				let around = vec2f(cos(2 * PI * xi.x), sin(2 * PI * xi.x));
				// With N as its z.
				var L: vec3f;
				var pdf: f32;
				var weight = 1.0;
		#ifdef DIFFUSE
				L = vec3f(around * sqrt(xi.y), sqrt(1 - xi.y));
				pdf = L.z / PI;
		#else
				let a2 = side.roughness * side.roughness;
				let z = 1 - xi.y * 2 / (1 + a2);
				let H = normalize(vec3f(around * sqrt(max(1 - z * z, 0)) * side.roughness, 1 + z));
				L = vec3f(2 * H.z * H.xy, 2 * H.z * H.z - 1);
				if (L.z <= 0) {
					continue;
				}
				let d = H.z * H.z * (a2 - 1) + 1;
				pdf = a2 / (PI * d * d) * (1 + a2) / 4;
				let k = side.roughness / 2;
				weight = L.z * L.z / (L.z * (1 - k) + k);
		#endif
				// A sample stands for as much of the sky as is likely to be its own: the level whose pixels are as large, and one more, as neighbours have to overlap for a small sun
				// to be no spots. Seen from the middle, pixels are smaller the nearer they are to a corner of the cube.
				let direction = L.x * across + L.y * up + L.z * N;
				let nearness = max(abs(direction.x), max(abs(direction.y), abs(direction.z)));
				let pixel = 4 * nearness * nearness * nearness / (width * width);
				sum += vec4f(light_from(direction, 0.5 * log2(1 / (samples * pdf * pixel)) + 1), 1) * weight;
			}
			return sum / sum.a;
		}
		""";

	// Side in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Side
	{
		public int Face;
		public float Width, Roughness;
		public int Samples;
	}

	/// <summary>One that an active camera used in this frame, or in the last one.</summary>
	private sealed class Made
	{
		public Handle<Image> Source;
		/// <summary>That of the image when it was made.</summary>
		public uint SourceVersion;
		/// <summary><c>default</c> when the GPU refused any of it: the next version of the image is another try.</summary>
		public EnvironmentMap Map;
		public TextureId Diffuse, Specular;
		/// <summary><see cref="GpuImages.FramesSent"/> when it was drawn: while it is the same, that frame did not reach the GPU.</summary>
		public uint Drawn;
		public bool Used;
	}

	private const int SideSize = 16, DiffuseWidth = 32, DiffuseSamples = 1024;
	private const TextureFormat Format = TextureFormat.Rgba16Float;
	private const string Label = "environment filter", BlackLabel = "no environment map";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly PipelineKey _specular, _diffuse;
	private readonly GpuBuffer<Side> _sides = new(Label + " settings", BufferUsage.Uniform);
	private readonly List<(ulong Camera, GeneratedEnvironmentMapLight Light)> _lights = [];
	private readonly List<Made> _made = [];
	// To be drawn in this frame, and where their sides begin.
	private readonly List<(Made Map, GpuImage Source, int First)> _wanted = [];
	private BindGroupLayoutId _layout;
	private TextureId _black;
	private uint _version;

	private EnvironmentMaps(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		Sampler = _device.CreateSampler("environment map sampler", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false));
		_black = _device.CreateTexture(BlackLabel, new(1, 1, Format, TextureUsage.Sampled, Layers: 6)); // nothing is written
		var view = _device.CreateView(BlackLabel, _black, new(Format, Kind: ViewKind.Cube));
		Black = new(view, view, 0, 0);
		_layout = _device.CreateLayout(Label, [
			new(0, BindingKind.Uniform, ShaderStages.Fragment, SideSize, HasOffset: true),
			new(1, BindingKind.CubeTexture, ShaderStages.Fragment),
			new(2, BindingKind.Sampler, ShaderStages.Fragment)]);
		_specular = new(shader, shader, 0, _pipelines.AddLayout([_layout]), Format, 1, BlendMode.Replace);
		_diffuse = _specular with { Defines = _pipelines.AddDefines("DIFFUSE") };
	}

	/// <summary>For cameras without one.</summary>
	public EnvironmentMap Black { get; private set; }

	/// <summary>For all of them.</summary>
	public SamplerId Sampler { get; private set; }

	/// <summary>How often a map was made.</summary>
	internal int Filtered { get; private set; }

	/// <summary>Brings the <see cref="GeneratedEnvironmentMapLight"/> of the game's cameras to the renderer.</summary>
	public static void AddTo(App app)
	{
		var render = app.GetResource<RenderApp>();
		render.Own(new EnvironmentMaps(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::environment_filter", Source = ShaderSource })));
		app.AddSystem((Query<View<GeneratedEnvironmentMapLight>> lights, RenderRes<EnvironmentMaps> maps) => maps.Value.Extract(lights)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<EnvironmentMaps> maps, Res<ExtractedViews> views) => maps.Value.Prepare(views.Value.Views))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Build();
	}

	/// <summary>False until it is made, and when the GPU refused it.</summary>
	public bool TryGet(Handle<Image> source, out EnvironmentMap map)
	{
		foreach (var made in _made)
		{
			if (made.Source == source && made.Map.Levels > 0)
			{
				map = made.Map;
				return true;
			}
		}
		map = default;
		return false;
	}

	/// <summary>What lights a camera, and how: <see cref="Black"/> when nothing does.</summary>
	public EnvironmentMap MapOf(ulong camera, out GeneratedEnvironmentMapLight light)
		=> TryGetLight(camera, out light) && TryGet(light.EnvironmentMap, out var map) ? map : Black;

	/// <summary>Whether a map of that version is there still: what binds another one can go.</summary>
	public bool Has(uint version)
	{
		foreach (var made in _made)
		{
			if (made.Map.Version == version)
				return true;
		}
		return version == Black.Version;
	}

	public void Dispose()
	{
		foreach (var made in _made)
			Release(made);
		_made.Clear();
		_sides.Dispose();
		_device.Release(Black.Diffuse);
		_device.Release(_black);
		_device.Release(_layout);
		_device.Release(Sampler);
		(Black, _black, _layout, Sampler) = (default, default, default, default);
	}

	private void Extract(Query<View<GeneratedEnvironmentMapLight>> lights)
	{
		_lights.Clear();
		foreach (var (camera, light) in lights)
		{
			if (light.Ref.Intensity is >= 0 and < float.PositiveInfinity)
				_lights.Add((camera.Ref, light.Ref));
		}
	}

	private bool TryGetLight(ulong camera, out GeneratedEnvironmentMapLight light)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_lights))
		{
			if (entry.Camera == camera)
			{
				light = entry.Light;
				return true;
			}
		}
		light = default;
		return false;
	}

	private void Prepare(List<ExtractedView> views)
	{
		_wanted.Clear();
		_sides.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			if (!view.Is3d || !TryGetLight(view.Camera, out var light) || !_images.TryGetCube(light.EnvironmentMap, out var source))
				continue;
			var made = Get(light.EnvironmentMap, source);
			if (!made.Used && made.Map.Levels > 0 && made.Drawn == _images.FramesSent)
			{
				_wanted.Add((made, source, _sides.Count));
				AddSides(made.Map.Levels, WidthOf(source));
			}
			made.Used = true;
		}
		FreeUnused();
		// All of them, before the first pass that reads one.
		_sides.Upload(_device);
		foreach (var (made, source, first) in _wanted)
		{
			if (Draw(made, source, first))
				Filtered++;
			else
				Release(made);
		}
	}

	// As large as the image, within bounds: a small one has too few levels to tell the roughness by.
	private static int WidthOf(in GpuImage source) => Math.Clamp(source.Width, 64, 512);

	/// <summary>What the GPU objects of its map are called.</summary>
	public static string NameOf(Handle<Image> source) => $"environment map of {GpuImages.NameOf(source)}";

	private Made Get(Handle<Image> source, in GpuImage image)
	{
		foreach (var made in _made)
		{
			if (made.Source == source && made.SourceVersion == image.Version)
				return made;
		}
		var added = new Made { Source = source, SourceVersion = image.Version, Drawn = _images.FramesSent };
		_made.Add(added);
		var (name, width) = (NameOf(source), WidthOf(image));
		var levels = BitOperations.Log2((uint)width) + 1;
		const TextureUsage usage = TextureUsage.Target | TextureUsage.Sampled;
		added.Diffuse = _device.CreateTexture(name, new(DiffuseWidth, DiffuseWidth, Format, usage, Layers: 6));
		added.Specular = added.Diffuse.IsNull ? default : _device.CreateTexture(name, new(width, width, Format, usage, levels, Layers: 6));
		var diffuse = added.Specular.IsNull ? default : _device.CreateView(name + " view", added.Diffuse, new(Format, Kind: ViewKind.Cube));
		var specular = diffuse.IsNull ? default : _device.CreateView(name + " view", added.Specular, new(Format, Kind: ViewKind.Cube));
		added.Map = new(diffuse, specular, levels, ++_version);
		if (specular.IsNull)
			Release(added);
		return added;
	}

	private void AddSides(int levels, int width)
	{
		for (var level = 0; level < levels; level++)
		{
			var perceptual = level / (levels - 1f);
			for (var face = 0; face < 6; face++)
				_sides.Add(new() { Face = face, Width = width >> level, Roughness = perceptual * perceptual, Samples = level == 0 ? 1 : 32 << (int)(perceptual * 4) });
		}
		for (var face = 0; face < 6; face++)
			_sides.Add(new() { Face = face, Width = DiffuseWidth, Samples = DiffuseSamples });
	}

	/// <summary>Records the passes. False when the GPU refused any of it, which was reported.</summary>
	private bool Draw(Made made, in GpuImage source, int first)
	{
		if (_sides.Buffer.IsNull || !_pipelines.TryGet(_specular, out var specular) || !_pipelines.TryGet(_diffuse, out var diffuse))
			return false;
		var name = NameOf(made.Source);
		var group = _device.CreateBindGroup(name + " filter", _layout, [new(0, _sides.Buffer, size: SideSize), new(1, source.View), new(2, Sampler)]);
		if (group.IsNull)
			return false;
		for (var i = 0; i < 6 * (made.Map.Levels + 1); i++)
		{
			var isDiffuse = i >= 6 * made.Map.Levels;
			var target = _device.CreateView(name + " view", isDiffuse ? made.Diffuse : made.Specular, new(Format, isDiffuse ? 0 : i / 6, Layer: i % 6));
			if (target.IsNull)
			{
				_device.Release(group);
				return false;
			}
			var pass = _device.BeginPass(Label, new(target, LoadOp.Clear));
			pass.SetPipeline(isDiffuse ? diffuse : specular);
			pass.SetBindGroup(0, group, (uint)((first + i) * sizeof(Side)));
			pass.Draw(3);
			pass.End();
			_device.Release(target);
		}
		_device.Release(group);
		return true;
	}

	private void FreeUnused()
	{
		for (var i = _made.Count - 1; i >= 0; i--)
		{
			if (!_made[i].Used)
			{
				Release(_made[i]);
				_made.RemoveAt(i);
				continue;
			}
			_made[i].Used = false;
		}
	}

	private void Release(Made made)
	{
		_device.Release(made.Map.Diffuse);
		_device.Release(made.Map.Specular);
		_device.Release(made.Diffuse);
		_device.Release(made.Specular);
		(made.Map, made.Diffuse, made.Specular) = (default, default, default);
	}
}
