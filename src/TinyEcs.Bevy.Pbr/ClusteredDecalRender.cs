using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Resource of the render app: the <see cref="ClusteredDecal"/>s of the frame, and their images in the layers of one texture.</summary>
internal sealed class ClusteredDecals : IDisposable
{
	/// <summary>How many a camera gets, and how many images all of them have.</summary>
	public const int Max = 1024, MaxImages = 64;

	// An image is made as large as the largest of them, but not larger.
	private const int MostPixels = 1024;
	private const string Label = "decal images";
	// 8 bits as the eye tells them apart. What is linear, as a normal map, loses a little.
	private const TextureFormat Format = TextureFormat.Rgba8UnormSrgb;

	public const string ShaderSource = """
		@group(0) @binding(0) var image: texture_2d<f32>;
		@group(0) @binding(1) var bilinear: sampler;
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			return textureSample(image, bilinear, uv);
		}
		""";

	/// <summary><c>tinyecs::decals</c>: what a lit shader takes of it.</summary>
	public const string Import = """
		#ifdef CLUSTERED_DECALS
		struct tinyecs_Decal {
			// To the box, where all is from -0.5 to 0.5: what the place in the world is multiplied by for each axis.
			x: vec4f,
			y: vec4f,
			z: vec4f,
			// In 16 bits each one more than the layer, and 0 for none: base colour and normal map, metallic and roughness and emissive.
			images: vec2u,
			tag: u32,
		}
		@group(3) @binding(22) var<storage, read> tinyecs_decals: array<tinyecs_Decal>;
		@group(3) @binding(23) var tinyecs_decal_images: texture_2d_array<f32>;

		fn tinyecs_decal_texel(uv: vec2f, image: u32, level: f32) -> vec4f {
			return mix(textureSampleLevel(tinyecs_decal_images, tinyecs_map_sampler, uv, image - 1, floor(level)), textureSampleLevel(tinyecs_decal_images, tinyecs_map_sampler, uv, image - 1, ceil(level)), fract(level));
		}

		// clustered.wesl of Bevy 0.20 (MIT or Apache-2.0, bevy.org), written anew. Lays the decals over a surface before it is lit. Not after a branch that is not the same for all pixels.
		fn tinyecs_apply_decals(surface: ptr<function, PbrInput>) {
			let P = (*surface).world_position;
			let across = dpdx(P.xyz);
			let down = dpdy(P.xyz);
			let size = vec2f(textureDimensions(tinyecs_decal_images));
			// Those of the decals follow those of the lamps.
			let clusters = lights.cluster_dimensions;
			let cluster = tinyecs_clusters[tinyecs_cluster_of(P) + clusters.x * clusters.y * clusters.z + 1];
			for (var i = 0u; i < cluster.others; i++) {
				let decal = tinyecs_decals[tinyecs_light_indices[cluster.first + i]];
				let at = vec3f(dot(decal.x, P), dot(decal.y, P), dot(decal.z, P));
				if (P.w == 0 || any(abs(at) > vec3f(0.5))) {
					continue;
				}
				let uv = at.xy * vec2f(1, -1) + 0.5;
				let step_across = vec2f(dot(decal.x.xyz, across), dot(decal.y.xyz, across)) * size;
				let step_down = vec2f(dot(decal.x.xyz, down), dot(decal.y.xyz, down)) * size;
				// (own) Bevy takes the image as it is, which flickers far away.
				let level = clamp(0.5 * log2(max(max(dot(step_across, step_across), dot(step_down, step_down)), 1e-9)), 0, log2(max(size.x, size.y)));
				var share = 1.0;
				if ((decal.images.x & 0xffffu) != 0) {
					let color = tinyecs_decal_texel(uv, decal.images.x & 0xffffu, level);
					share = color.a;
					let base = (*surface).material.base_color;
					(*surface).material.base_color = vec4f(mix(base.rgb, color.rgb, color.a), base.a + color.a * (1 - base.a));
					if ((decal.images.y & 0xffffu) != 0) {
						let texel = tinyecs_decal_texel(uv, decal.images.y & 0xffffu, level);
						(*surface).material.perceptual_roughness = mix((*surface).material.perceptual_roughness, texel.g, share);
						(*surface).material.metallic = mix((*surface).material.metallic, texel.b, share);
					}
				}
				if ((decal.images.x >> 16) != 0) {
					let tilt = tinyecs_decal_texel(uv, decal.images.x >> 16, level).xyz * 2 - 1;
					// (own) By the axes of the box: Bevy takes them for those of the texture of what lies under it.
					let N = (*surface).N + (tilt.x * normalize(decal.x.xyz) + tilt.y * normalize(decal.y.xyz)) / max(tilt.z, 0.01) * share;
					(*surface).N = select((*surface).N, normalize(N), dot(N, N) > 0);
				}
				if ((decal.images.y >> 16) != 0) {
					(*surface).material.emissive += vec4f(tinyecs_decal_texel(uv, decal.images.y >> 16, level).rgb, 0);
				}
			}
		}
		#endif
		""";

	// tinyecs_Decal in the shader.
	[StructLayout(LayoutKind.Sequential, Size = 64)]
	private struct Uniform
	{
		public Vector4 X, Y, Z;
		public uint BaseAndNormal, RoughnessAndEmissive, Tag;
	}

	private struct Extracted
	{
		public ClusteredDecal Decal;
		public Matrix4x4 FromWorld;
	}

	public static int DecalSize => sizeof(Uniform);

	// What the clusters and the choice need to know of each: a ball, as if it were a lamp.
	private readonly List<ExtractedLight> _balls = [];
	private readonly List<Extracted> _all = [];
	private readonly GpuBuffer<Uniform> _decals = new("decals", BufferUsage.Storage);
	private readonly List<(Handle<Image> Image, uint Version)> _placed = [], _wanted = [];
	private readonly List<BindGroupId> _groups = [];
	private readonly HashSet<ulong> _tooMany = [];
	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly Mipmaps _mipmaps;
	private readonly SamplerId _bilinear;
	private readonly PipelineKey _pipeline;
	private BindGroupLayoutId _layout;
	private GpuImage _texture;
	private uint _drawn;
	private bool _reportedImages;

	private ClusteredDecals(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_mipmaps = render.App.GetResource<Mipmaps>();
		_bilinear = render.App.GetResource<ToneTable>().Sampler;
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		_layout = _device.CreateLayout(Label, [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		_pipeline = new(render.App.GetResource<Blitter>().Shader, shader, 0, _pipelines.AddLayout([_layout]), Format, 1, BlendMode.Replace);
	}

	/// <summary>The layers of all images; none without a decal.</summary>
	public TextureViewId Images { get; private set; }

	/// <summary>Another one when <see cref="Images"/> is.</summary>
	public uint Version { get; private set; }

	/// <summary>Of all decals of the frame.</summary>
	public BufferId Buffer => _decals.Buffer;

	/// <summary>Whether the lit shaders have decals in this frame.</summary>
	public bool IsSeen => Images.IsNotNull && _balls.Count > 0;

	/// <summary>The ball around each, in place of a lamp. Its place is that in <see cref="Buffer"/>.</summary>
	public ReadOnlySpan<ExtractedLight> Balls => CollectionsMarshal.AsSpan(_balls);

	/// <summary>Brings the <see cref="ClusteredDecal"/>s of the game to the renderer.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<ClusteredDecal, Transform>(() => new Transform());
		app.RequireComponent<ClusteredDecal, Visibility>();
		var render = RenderApp.Of(app);
		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::decals", Source = Import });
		render.Own(new ClusteredDecals(render, shaders.Add(new() { ImportName = "tinyecs::decal_images", Source = ShaderSource })));
		app.AddSystem((Query<View<ClusteredDecal, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> decals, RenderRes<ClusteredDecals> to) => to.Value.Extract(decals)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<ClusteredDecals> decals, Res<ExtractedViews> views) => decals.Value.Prepare(views.Value.Views)).InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Build();
	}

	private void Extract(Query<View<ClusteredDecal, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> decals)
	{
		_all.Clear();
		_balls.Clear();
		foreach (var (decal, at, shown, layers) in decals)
		{
			var world = at.Ref.Value;
			if (!shown.Ref.Value || !Matrix4x4.Invert(world, out var fromWorld) || !float.IsFinite(fromWorld.GetDeterminant()) || !ExtractedLight.IsFinite(world.Translation))
				continue;
			ref readonly var its = ref decal.Ref;
			if (its.BaseColorTexture == default && its.NormalMapTexture == default && its.EmissiveTexture == default)
				continue;
			Vector3 x = new(world.M11, world.M12, world.M13), y = new(world.M21, world.M22, world.M23), z = new(world.M31, world.M32, world.M33);
			var radius = MathF.Sqrt(MathF.Max(MathF.Max((x + y + z).LengthSquared(), (x + y - z).LengthSquared()), MathF.Max((x - y + z).LengthSquared(), (y + z - x).LengthSquared()))) / 2;
			_all.Add(new() { Decal = its, FromWorld = fromWorld });
			_balls.Add(new() { Position = world.Translation, ReachCenter = world.Translation, Reach = radius, Range = radius, ConeOffset = 1, Layers = layers.IsValid() ? layers.Ref : new() });
		}
	}

	private void Prepare(List<ExtractedView> views)
	{
		var is3d = false;
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			is3d |= view.Is3d;
		_wanted.Clear();
		_decals.Clear();
		// One whose images are not there yet is left out, but keeps the others where they are.
		var count = 0;
		for (var i = 0; is3d && i < _all.Count; i++)
		{
			var decal = _all[i].Decal;
			if (!Want(decal.BaseColorTexture, out var color) | !Want(decal.NormalMapTexture, out var normal) | !Want(decal.MetallicRoughnessTexture, out var roughness) | !Want(decal.EmissiveTexture, out var emissive))
				continue;
			var from = _all[i].FromWorld;
			_decals.Add(new()
			{
				X = new(from.M11, from.M21, from.M31, from.M41), Y = new(from.M12, from.M22, from.M32, from.M42), Z = new(from.M13, from.M23, from.M33, from.M43),
				BaseAndNormal = color | normal << 16, RoughnessAndEmissive = roughness | emissive << 16, Tag = decal.Tag,
			});
			_balls[count++] = _balls[i];
		}
		_balls.RemoveRange(count, _balls.Count - count);
		if (count == 0)
		{
			ReleaseImages();
			return;
		}

		// shortcut: the layer of an image that is no longer used stays until another image comes; draw into free layers when images change often.
		if (!IsPlaced())
		{
			ReleaseImages();
			_placed.AddRange(_wanted);
			var (width, height) = (1, 1);
			foreach (var (handle, _) in _placed)
			{
				_images.TryGet(handle, out var image);
				(width, height) = (Math.Clamp(image.Width, width, MostPixels), Math.Clamp(image.Height, height, MostPixels));
			}
			var levels = BitOperations.Log2((uint)Math.Max(width, height)) + 1;
			_texture = new()
			{
				Texture = _device.CreateTexture(Label, new(width, height, Format, TextureUsage.Target | TextureUsage.Sampled, MipLevels: levels, Layers: _placed.Count)),
				Format = Format, Width = width, Height = height, MipLevels = levels, Layers = _placed.Count,
			};
			Images = _device.CreateView("decal images view", _texture.Texture, new(Format, Kind: ViewKind.Array));
			_drawn = _images.FramesSent;
		}
		// Now where they are.
		var decals = _decals.Items;
		foreach (ref var decal in decals)
		{
			decal.BaseAndNormal = LayerOf(decal.BaseAndNormal & 0xffff) | LayerOf(decal.BaseAndNormal >> 16) << 16;
			decal.RoughnessAndEmissive = LayerOf(decal.RoughnessAndEmissive & 0xffff) | LayerOf(decal.RoughnessAndEmissive >> 16) << 16;
		}
		_decals.Upload(_device);
		// Else the frame with them got to the GPU, or that refused them.
		if (_decals.Buffer.IsNull || Images.IsNotNull && _drawn == _images.FramesSent && !Draw())
			ReleaseImages();
	}

	// The number of the image in _wanted, from 1 on, and 0 for none.
	private bool Want(Handle<Image> handle, out uint number)
	{
		number = 0;
		if (handle == default)
			return true;
		if (!_images.TryGet(handle, out var image))
			return false;
		for (var i = 0; i < _wanted.Count; i++)
		{
			if (_wanted[i].Image == handle)
			{
				number = (uint)i + 1;
				return true;
			}
		}
		if (_wanted.Count == MaxImages)
		{
			if (!_reportedImages)
				_device.Errors.Add("decals", $"The {nameof(ClusteredDecal)}s have more than {MaxImages} images: those with a further one are left out.");
			_reportedImages = true;
			return false;
		}
		_wanted.Add((handle, image.Version));
		number = (uint)_wanted.Count;
		return true;
	}

	private bool IsPlaced()
	{
		foreach (var wanted in _wanted)
		{
			if (!_placed.Contains(wanted))
				return false;
		}
		return true;
	}

	private uint LayerOf(uint number) => number == 0 ? 0 : (uint)_placed.IndexOf(_wanted[(int)number - 1]) + 1;

	private bool Draw()
	{
		if (!_pipelines.TryGet(_pipeline, out var pipeline))
			return false;
		var isGood = true;
		for (var i = 0; i < _placed.Count && isGood; i++)
		{
			// One that is no longer used may be gone: what its layer has is seen by none.
			if (!_images.TryGet(_placed[i].Image, out var image))
				continue;
			var target = _device.CreateView(Label, _texture.Texture, new(Format, 0, Layer: i));
			var group = _device.CreateBindGroup(Label, _layout, [new(0, image.View), new(1, _bilinear)]);
			isGood = target.IsNotNull && group.IsNotNull;
			if (isGood)
			{
				var pass = _device.BeginPass(Label, new(target, LoadOp.Clear));
				pass.SetPipeline(pipeline);
				pass.SetBindGroup(0, group);
				pass.Draw(3);
				pass.End();
			}
			_device.Release(target);
			_device.Release(group);
		}
		return isGood && _mipmaps.Make(_texture, _bilinear);
	}

	/// <summary>Finds those that a camera sees, by their place in <see cref="Buffer"/>.</summary>
	public void Choose(in ExtractedView view, List<int> chosen)
	{
		chosen.Clear();
		for (var i = 0; i < _balls.Count; i++)
		{
			ref readonly var ball = ref CollectionsMarshal.AsSpan(_balls)[i];
			if (!ball.Layers.Intersects(view.Layers) || !view.Frustum.Intersects(ball.ReachCenter, ball.Reach))
				continue;
			if (chosen.Count == Max)
			{
				Report(view.Camera);
				return;
			}
			chosen.Add(i);
		}
	}

	/// <summary>That a camera sees more than there is room for.</summary>
	public void Report(ulong camera)
	{
		if (_tooMany.Add(camera))
			_device.Errors.Add("decals", $"Camera entity {camera} sees more {nameof(ClusteredDecal)}s than there is room for, {Max} at most: some are left out.");
	}

	private void ReleaseImages()
	{
		_placed.Clear();
		if (_texture.Texture.IsNull)
			return;
		_device.Release(Images);
		_device.Release(_texture.Texture);
		(Images, _texture) = (default, default);
		Version++;
	}

	public void Dispose()
	{
		ReleaseImages();
		_decals.Dispose();
		_device.Release(_layout);
		_layout = default;
	}
}
