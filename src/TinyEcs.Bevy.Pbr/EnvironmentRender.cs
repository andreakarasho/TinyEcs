using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What a <see cref="GeneratedEnvironmentMapLight"/> or an <see cref="EnvironmentMapLight"/> says.</summary>
/// <param name="Source">What is mirrored.</param>
/// <param name="Diffuse">What lights the rest, ready; <c>default</c> for what is made from <paramref name="Source"/>.</param>
/// <param name="Intensity">How bright white is.</param>
/// <param name="Rotation">Of the surroundings.</param>
internal readonly record struct Surroundings(Handle<Image> Source, Handle<Image> Diffuse, float Intensity, Quaternion Rotation);

/// <summary>
/// Resource of the render app: filters the images of each <see cref="GeneratedEnvironmentMapLight"/> and <see cref="EnvironmentMapLight"/> that an active camera uses, and of those of
/// <see cref="LightProbe"/>s, with a pass for each face and level.
/// </summary>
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
		public required Handle<Image> Source, DiffuseSource;
		/// <summary>Of what is made to filter it: no string is made in a frame.</summary>
		public required string FilterName, ViewName;
		/// <summary>Those of the images when it was filtered; the second is 0 without one.</summary>
		public uint SourceVersion, DiffuseVersion;
		/// <summary>Where it is in the textures of all probes; -1 when it has its own.</summary>
		public int Slot = -1;
		/// <summary>Pixels along a side of what it mirrors.</summary>
		public int Width;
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
	private readonly List<(ulong Entity, Surroundings Light)> _lights = [];
	private readonly List<Made> _made = [];
	// To be drawn in this frame, and where their sides begin.
	private readonly List<(Made Map, GpuImage Source, GpuImage Diffuse, int First)> _wanted = [];
	private TextureId _probesDiffuse, _probesSpecular;
	private int _probeRoom;
	private bool _reportedProbes;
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

	/// <summary>Pixels along a side of what the probes mirror, and its levels: one size for all, as they are in one texture.</summary>
	public const int ProbeWidth = 256, ProbeLevels = 9;

	/// <summary>How many different maps probes have at most: textures of 256 layers are what every GPU has.</summary>
	public const int MaxProbeMaps = 256 / 6;

	/// <summary>The maps of all probes, as arrays of cubes. None without any.</summary>
	public EnvironmentMap Probes { get; private set; }

	/// <summary>Of <see cref="ViewSets.Extra"/>: filters what is new.</summary>
	public static readonly SystemSet Filtering = new("views:environment maps");

	/// <summary>Gives the surroundings of an <see cref="AtmosphereEnvironmentMapLight"/>.</summary>
	public AtmosphereRender? Air { get; set; }

	/// <summary>Whether something is lit by an image.</summary>
	public bool Uses(Handle<Image> source)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_lights))
		{
			if (entry.Light.Source == source)
				return true;
		}
		return false;
	}

	/// <summary>Whether a camera or a probe has a light from all around.</summary>
	public bool HasLight(ulong entity) => TryGetLight(entity, out _);

	/// <summary>Brings the <see cref="GeneratedEnvironmentMapLight"/> and <see cref="EnvironmentMapLight"/> of the game to the renderer.</summary>
	public static void AddTo(App app)
	{
		var render = app.GetResource<RenderApp>();
		render.Own(new EnvironmentMaps(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::environment_filter", Source = ShaderSource })));
		app.AddSystem((Query<View<GeneratedEnvironmentMapLight>> lights, Query<View<EnvironmentMapLight>> ready, Query<View<AtmosphereEnvironmentMapLight>> airs, RenderRes<EnvironmentMaps> maps) => maps.Value.Extract(lights, ready, airs))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<EnvironmentMaps> maps, Res<LightProbes> probes, Res<ExtractedViews> views) => maps.Value.Prepare(views.Value.Views, probes.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).InSet(Filtering).Build();
	}

	/// <summary>False until it is made, and when the GPU refused it.</summary>
	public bool TryGet(Handle<Image> source, out EnvironmentMap map, Handle<Image> diffuse = default)
	{
		foreach (var made in _made)
		{
			if (made.Source == source && made.DiffuseSource == diffuse && made.Slot < 0 && made.Map.Levels > 0)
			{
				map = made.Map;
				return true;
			}
		}
		map = default;
		return false;
	}

	/// <summary>What lights a camera, and how: <see cref="Black"/> when nothing does.</summary>
	public EnvironmentMap MapOf(ulong camera, out Surroundings light)
		=> TryGetLight(camera, out light) && TryGet(light.Source, out var map, light.Diffuse) ? map : Black;

	/// <summary>The place of the map of a probe in <see cref="Probes"/>. False until it is made.</summary>
	public bool TryGetSlot(ulong probe, out Surroundings light, out int slot)
	{
		slot = -1;
		if (!TryGetLight(probe, out light))
			return false;
		foreach (var made in _made)
		{
			if (made.Slot >= 0 && made.Source == light.Source && made.DiffuseSource == light.Diffuse && made.Map.Levels > 0)
				slot = made.Slot;
		}
		return slot >= 0;
	}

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

	/// <summary>Whether a map of that version is filtered in this frame.</summary>
	public bool IsFiltered(uint version)
	{
		foreach (var (made, _, _, _) in _wanted)
		{
			if (made.Map.Version == version)
				return true;
		}
		return false;
	}

	public void Dispose()
	{
		foreach (var made in _made)
			Release(made);
		_made.Clear();
		ReleaseProbes();
		_sides.Dispose();
		_device.Release(Black.Diffuse);
		_device.Release(_black);
		_device.Release(_layout);
		_device.Release(Sampler);
		(Black, _black, _layout, Sampler) = (default, default, default, default);
	}

	private void Extract(Query<View<GeneratedEnvironmentMapLight>> lights, Query<View<EnvironmentMapLight>> ready, Query<View<AtmosphereEnvironmentMapLight>> airs)
	{
		_lights.Clear();
		// First, so that they win where something has both.
		foreach (var (entity, light) in lights)
			Add(entity.Ref, new(light.Ref.EnvironmentMap, default, light.Ref.Intensity, light.Ref.Rotation));
		foreach (var (entity, light) in ready)
			Add(entity.Ref, new(light.Ref.SpecularMap, light.Ref.DiffuseMap, light.Ref.Intensity, light.Ref.Rotation));
		foreach (var (entity, light) in airs)
			Add(entity.Ref, new(AtmosphereRender.Around, default, light.Ref.Intensity, Quaternion.Identity));

		void Add(ulong entity, in Surroundings light)
		{
			if (light.Intensity is >= 0 and < float.PositiveInfinity)
				_lights.Add((entity, light));
		}
	}

	private bool TryGetLight(ulong entity, out Surroundings light)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(_lights))
		{
			if (entry.Entity == entity)
			{
				light = entry.Light;
				return true;
			}
		}
		light = default;
		return false;
	}

	private void Prepare(List<ExtractedView> views, LightProbes probes)
	{
		_wanted.Clear();
		_sides.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			if (view.Is3d && TryGetImages(view.Camera, out var light, out var source, out var diffuse))
				Use(Get(light, source, diffuse), source, diffuse);
		}
		UseProbes(probes.Reflections);
		FreeUnused();
		// All of them, before the first pass that reads one.
		_sides.Upload(_device);
		foreach (var (made, source, diffuse, first) in _wanted)
		{
			if (Draw(made, source, diffuse, first))
				Filtered++;
			else
				Release(made);
		}
	}

	private void Use(Made made, in GpuImage source, in GpuImage diffuse)
	{
		if (!made.Used && made.Map.Levels > 0 && made.Drawn == _images.FramesSent)
		{
			_wanted.Add((made, source, diffuse, _sides.Count));
			AddSides(made.Map.Levels, made.Width, made.DiffuseSource != default);
		}
		made.Used = true;
	}

	private bool TryGetImages(ulong entity, out Surroundings light, out GpuImage source, out GpuImage diffuse)
	{
		(source, diffuse) = (default, default);
		return TryGetLight(entity, out light) && (light.Source == AtmosphereRender.Around ? Air is not null && Air.TryGetAround(out source) : _images.TryGetCube(light.Source, out source)) && (light.Diffuse == default || _images.TryGetCube(light.Diffuse, out diffuse));
	}

	// Of all probes, seen or not: they are made once, not when the camera turns to one.
	private void UseProbes(List<ExtractedProbe> probes)
	{
		var count = 0;
		for (var i = 0; _device.CanReadCubeArrays && i < probes.Count; i++)
		{
			if (!TryGetImages(probes[i].Entity, out var light, out var source, out var diffuse))
				continue;
			count++;
			if (Find(light, source, diffuse, isOfProbe: true) is { } made)
				Use(made, source, diffuse);
		}
		if (count == 0)
		{
			ReleaseProbes();
			return;
		}
		// The new ones may have the places of those that are gone.
		_made.RemoveAll(static made => made.Slot >= 0 && !made.Used);
		for (var i = 0; i < probes.Count; i++)
		{
			if (!TryGetImages(probes[i].Entity, out var light, out var source, out var diffuse))
				continue;
			var made = Find(light, source, diffuse, isOfProbe: true);
			if (made is null)
			{
				var slot = FreeSlot();
				if (slot < 0 && _probeRoom < MaxProbeMaps)
				{
					// The GPU refused them, which was reported.
					if (Probes is { Levels: > 0, Specular.IsNull: true })
						return;
					MakeRoomForProbes(Math.Max(4, 2 * _probeRoom));
					i = -1;
					continue;
				}
				if (slot < 0)
				{
					if (!_reportedProbes)
						_device.Errors.Add("lights", $"There are light probes with more than {MaxProbeMaps} different maps: the others do not shine.");
					_reportedProbes = true;
					continue;
				}
				made = Add(light, source, diffuse, ProbeWidth);
				(made.Slot, made.Map) = (slot, new(default, default, ProbeLevels, 0));
			}
			Use(made, source, diffuse);
		}
	}

	private int FreeSlot()
	{
		var taken = 0ul;
		foreach (var made in _made)
			taken |= made.Slot >= 0 ? 1ul << made.Slot : 0;
		var free = BitOperations.TrailingZeroCount(~taken);
		return free < _probeRoom ? free : -1;
	}

	private void MakeRoomForProbes(int count)
	{
		// What was drawn is drawn again into the larger ones.
		// shortcut: when the GPU refuses those, all probes go dark, until there are fewer or none. Keep the old ones until then if that is ever seen: it takes the memory of both at once.
		_wanted.RemoveAll(static wanted => wanted.Map.Slot >= 0);
		_made.RemoveAll(static made => made.Slot >= 0);
		ReleaseProbes();
		_probeRoom = Math.Min(count, MaxProbeMaps);
		const TextureUsage usage = TextureUsage.Target | TextureUsage.Sampled;
		const string Name = "maps of light probes";
		_probesDiffuse = _device.CreateTexture(Name, new(DiffuseWidth, DiffuseWidth, Format, usage, Layers: 6 * _probeRoom));
		_probesSpecular = _probesDiffuse.IsNull ? default : _device.CreateTexture(Name, new(ProbeWidth, ProbeWidth, Format, usage, ProbeLevels, Layers: 6 * _probeRoom));
		var diffuse = _probesSpecular.IsNull ? default : _device.CreateView(Name, _probesDiffuse, new(Format, Kind: ViewKind.CubeArray));
		var specular = diffuse.IsNull ? default : _device.CreateView(Name, _probesSpecular, new(Format, Kind: ViewKind.CubeArray));
		Probes = new(diffuse, specular, ProbeLevels, ++_version);
		if (specular.IsNotNull)
			return;
		ReleaseProbes();
		// Not tried again in each frame.
		Probes = new(default, default, ProbeLevels, 0);
	}

	private void ReleaseProbes()
	{
		_device.Release(Probes.Diffuse);
		_device.Release(Probes.Specular);
		_device.Release(_probesDiffuse);
		_device.Release(_probesSpecular);
		(Probes, _probesDiffuse, _probesSpecular, _probeRoom) = (default, default, default, 0);
	}

	// As large as the image, within bounds: a small one has too few levels to tell the roughness by.
	private static int WidthOf(in GpuImage source) => Math.Clamp(source.Width, 64, 512);

	/// <summary>What the GPU objects of its map are called.</summary>
	public static string NameOf(Handle<Image> source) => $"environment map of {(source == AtmosphereRender.Around ? "the atmosphere" : GpuImages.NameOf(source))}";

	private Made Get(in Surroundings light, in GpuImage image, in GpuImage diffuseImage)
		=> Find(light, image, diffuseImage, isOfProbe: false) ?? Make(light, image, diffuseImage);

	// When an image is another one by now, the new one is filtered into the same textures.
	private Made? Find(in Surroundings light, in GpuImage image, in GpuImage diffuse, bool isOfProbe)
	{
		foreach (var made in _made)
		{
			if (made.Source != light.Source || made.DiffuseSource != light.Diffuse || made.Slot >= 0 != isOfProbe)
				continue;
			if (made.SourceVersion == image.Version && made.DiffuseVersion == diffuse.Version)
				return made;
			if (isOfProbe)
				made.Map = new(default, default, ProbeLevels, 0);
			else if (made.Map.Levels == 0 || made.Width != WidthOf(image))
				continue;
			(made.SourceVersion, made.DiffuseVersion, made.Drawn) = (image.Version, diffuse.Version, _images.FramesSent);
			return made;
		}
		return null;
	}

	private Made Add(in Surroundings light, in GpuImage image, in GpuImage diffuse, int width)
	{
		var name = NameOf(light.Source);
		Made added = new()
		{
			Source = light.Source, DiffuseSource = light.Diffuse, FilterName = name + " filter", ViewName = name + " view", SourceVersion = image.Version, DiffuseVersion = diffuse.Version, Width = width, Drawn = _images.FramesSent,
		};
		_made.Add(added);
		return added;
	}

	private Made Make(in Surroundings light, in GpuImage image, in GpuImage diffuseImage)
	{
		var (name, width) = (NameOf(light.Source), WidthOf(image));
		var added = Add(light, image, diffuseImage, width);
		var levels = BitOperations.Log2((uint)width) + 1;
		const TextureUsage usage = TextureUsage.Target | TextureUsage.Sampled;
		added.Diffuse = _device.CreateTexture(name, new(DiffuseWidth, DiffuseWidth, Format, usage, Layers: 6));
		added.Specular = added.Diffuse.IsNull ? default : _device.CreateTexture(name, new(width, width, Format, usage, levels, Layers: 6));
		var diffuse = added.Specular.IsNull ? default : _device.CreateView(added.ViewName, added.Diffuse, new(Format, Kind: ViewKind.Cube));
		var specular = diffuse.IsNull ? default : _device.CreateView(added.ViewName, added.Specular, new(Format, Kind: ViewKind.Cube));
		added.Map = new(diffuse, specular, levels, ++_version);
		if (specular.IsNull)
			Release(added);
		return added;
	}

	private void AddSides(int levels, int width, bool hasDiffuse)
	{
		for (var level = 0; level < levels; level++)
		{
			var perceptual = level / (levels - 1f);
			for (var face = 0; face < 6; face++)
				_sides.Add(new() { Face = face, Width = width >> level, Roughness = perceptual * perceptual, Samples = level == 0 ? 1 : 32 << (int)(perceptual * 4) });
		}
		for (var face = 0; face < 6; face++)
			_sides.Add(new() { Face = face, Width = DiffuseWidth, Samples = hasDiffuse ? 1 : DiffuseSamples });
	}

	/// <summary>Records the passes. False when the GPU refused any of it, which was reported.</summary>
	private bool Draw(Made made, in GpuImage source, in GpuImage diffuseSource, int first)
	{
		if (_sides.Buffer.IsNull || !_pipelines.TryGet(_specular, out var specular) || !_pipelines.TryGet(_diffuse, out var diffuse))
			return false;
		var group = _device.CreateBindGroup(made.FilterName, _layout, [new(0, _sides.Buffer, size: SideSize), new(1, source.View), new(2, Sampler)]);
		if (group.IsNull)
			return false;
		var ofDiffuse = made.DiffuseSource == default ? group : _device.CreateBindGroup(made.FilterName, _layout, [new(0, _sides.Buffer, size: SideSize), new(1, diffuseSource.View), new(2, Sampler)]);
		var (isDrawn, firstLayer) = (ofDiffuse.IsNotNull, 6 * Math.Max(made.Slot, 0));
		for (var i = 0; isDrawn && i < 6 * (made.Map.Levels + 1); i++)
		{
			var isDiffuse = i >= 6 * made.Map.Levels;
			var target = _device.CreateView(made.ViewName, isDiffuse ? made.Slot >= 0 ? _probesDiffuse : made.Diffuse : made.Slot >= 0 ? _probesSpecular : made.Specular,
				new(Format, isDiffuse ? 0 : i / 6, Layer: firstLayer + i % 6));
			if (target.IsNull)
			{
				isDrawn = false;
				break;
			}
			var pass = _device.BeginPass(Label, new(target, LoadOp.Clear));
			pass.SetPipeline(isDiffuse ? diffuse : specular);
			pass.SetBindGroup(0, isDiffuse ? ofDiffuse : group, (uint)((first + i) * sizeof(Side)));
			pass.Draw(3);
			pass.End();
			_device.Release(target);
		}
		if (ofDiffuse != group)
			_device.Release(ofDiffuse);
		_device.Release(group);
		return isDrawn;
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
