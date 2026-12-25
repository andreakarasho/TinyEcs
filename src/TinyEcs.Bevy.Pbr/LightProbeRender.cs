using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What the lit shaders of a frame have beyond what those of every scene have. What is not there is in no shader and in no bind group.</summary>
[Flags]
internal enum LightParts : byte
{
	None = 0,
	Probes = 1,
	Volumes = 2,
	/// <summary>Either: what lights from all around is asked by its place.</summary>
	Surroundings = Probes | Volumes,
	Rects = 4,
	/// <summary>A camera sees the <see cref="Pbr.Atmosphere"/>.</summary>
	Air = 8,
	/// <summary>A camera has <see cref="ScreenSpaceReflections"/>.</summary>
	Reflections = 16,
	/// <summary>There is a <see cref="ForwardDecal"/>.</summary>
	SceneDepth = 32,
	/// <summary>There is a <see cref="ClusteredDecal"/>.</summary>
	Decals = 64,
	/// <summary>A camera has <see cref="OrderIndependentTransparencySettings"/>.</summary>
	Fragments = 128,
}

internal static class LightPartsExtensions
{
	/// <summary>Whether it has any of them. HasFlag allocates until the JIT has optimised its caller.</summary>
	public static bool Has(this LightParts parts, LightParts any) => (parts & any) != 0;
}

/// <summary>A <see cref="LightProbe"/> that is not hidden.</summary>
internal struct ExtractedProbe
{
	public ulong Entity;
	public Matrix4x4 World;
	/// <summary>To the space of its box.</summary>
	public Matrix4x4 FromWorld;
	public Vector3 Falloff;
	public ParallaxCorrection Parallax;
	/// <summary>Of an <see cref="IrradianceVolume"/>.</summary>
	public Handle<Image> Voxels;
	/// <inheritdoc cref="Voxels"/>
	public float Intensity;
}

/// <summary>tinyecs_MoreLight in the shader: what <c>Lights</c> ends with when there are <see cref="LightParts"/>.</summary>
[StructLayout(LayoutKind.Sequential, Size = 208)]
internal struct MoreLight
{
	public int FirstProbe, Probes, Volumes;
	/// <summary>Of the map of the camera, while the one in <c>Lights</c> is 1.</summary>
	public float EnvironmentIntensity;
	public int FirstRect, Rects;
	/// <summary>In metres, but where the shader has it in the world: as far as the light between the camera and what it sees is known. And the pixels above that light in its texture.</summary>
	public float AirRange, AirRow;
	public Vector3 AirUp;
	/// <summary>Of the camera from the middle of the planet.</summary>
	public float AirRadius;
	public float AirInner, AirOuter;
	/// <summary>Metres in a unit of the world. 0: this camera sees no air.</summary>
	public float AirScale;
	/// <summary>Four roughnesses, each a byte: see <see cref="ReflectionRender.Import"/>. 0: this camera has no reflections.</summary>
	public uint Reflections;
	/// <summary>Radians, of each directional light.</summary>
	public Vector4 SunSizes;
}

/// <summary>
/// Resource of the render app: the <see cref="LightProbe"/>s of the frame. The maps of those that mirror something are made by <see cref="EnvironmentMaps"/>; the <see cref="IrradianceVolume"/>s it draws
/// into one texture itself, whenever another one comes, goes or changes.
/// </summary>
internal sealed unsafe class LightProbes : IDisposable
{
	/// <summary>Bytes of one in <see cref="Buffer"/>.</summary>
	public static int ProbeSize => sizeof(Uniform);

	/// <summary>How many of either kind a camera gets, as in Bevy.</summary>
	public const int Max = 8;

	private const string Label = "irradiance volumes";
	private const TextureFormat Format = TextureFormat.Rgba16Float;
	private const int PlaceSize = 16, AtlasWidth = 2048;

	public const string ShaderSource = """
		// Lays the layers of a volume next to each other, row by row.
		struct Place {
			origin: vec2u,
			columns: u32,
			// textureNumLayers is wrong on DX12.
			layers: u32,
		}
		@group(0) @binding(0) var<uniform> place: Place;
		@group(0) @binding(1) var voxels: texture_2d_array<f32>;

		@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
			return vec4f(f32(i & 1u) * 4 - 1, f32(i >> 1u) * 4 - 1, 0, 1);
		}

		@fragment fn fragment(@builtin(position) position: vec4f) -> @location(0) vec4f {
			let at = vec2u(position.xy) - place.origin;
			let size = textureDimensions(voxels);
			let tile = at / size;
			let layer = tile.y * place.columns + tile.x;
			if (layer >= place.layers) {
				return vec4f(0);
			}
			return vec4f(textureLoad(voxels, at % size, layer, 0).rgb, 1);
		}
		""";

	// Place in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Place
	{
		public int X, Y, Columns, Layers;
	}

	/// <summary>An image in the texture of all volumes.</summary>
	private readonly record struct Volume(Handle<Image> Image, uint Version, int Width, int Height, int Layers, int X, int Y, int Columns);

	// tinyecs_Probe in the shader.
	[StructLayout(LayoutKind.Sequential, Size = 112)]
	private struct Uniform
	{
		public Vector4 X, Y, Z;
		public Vector3 Fade;
		public float Intensity;
		public Vector4 Rotation;
		/// <summary>Where the walls are, below 0 for nowhere; of a volume how many points there are.</summary>
		public Vector3 Bounds;
		public int Layer;
		/// <summary>In the world; of a volume where it begins in the texture.</summary>
		public Vector3 Center;
		public int Columns;
	}

	/// <summary>Those with something to mirror, and those with an <see cref="IrradianceVolume"/>. One can be in both.</summary>
	public readonly List<ExtractedProbe> Reflections = [], Volumes = [];

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuImages _images;
	private readonly EnvironmentMaps _maps;
	private readonly PipelineKey _pipeline;
	private readonly GpuBuffer<Uniform> _probes = new("light probes", BufferUsage.Storage);
	private readonly GpuBuffer<Place> _places = new(Label, BufferUsage.Uniform);
	private readonly List<(float Distance, int Index)> _nearest = [];
	private List<Volume> _placed = [], _wanted = [];
	private readonly HashSet<Handle<Image>> _reported = [];
	private readonly List<BindGroupId> _groups = [];
	private BindGroupLayoutId _layout;
	private TextureId _atlas;
	private uint _drawn;
	private bool _reportedDevice;

	private LightProbes(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_images = render.App.GetResource<GpuImages>();
		_maps = render.App.GetResource<EnvironmentMaps>();
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		_layout = _device.CreateLayout(Label, [new(0, BindingKind.Uniform, ShaderStages.Fragment, PlaceSize, HasOffset: true), new(1, BindingKind.TextureArray, ShaderStages.Fragment)]);
		_pipeline = new(shader, shader, 0, _pipelines.AddLayout([_layout]), Format, 1, BlendMode.Replace);
	}

	/// <summary>The texture of all volumes; none without any.</summary>
	public TextureViewId Atlas { get; private set; }

	/// <summary>Another one when <see cref="Atlas"/> is.</summary>
	public uint Version { get; private set; }

	/// <summary>What <see cref="AddTo(ref MoreLight, in ExtractedView)"/> added for all views.</summary>
	public BufferId Buffer => _probes.Buffer;

	public LightParts Parts => (_maps.Probes.Specular.IsNotNull ? LightParts.Probes : 0) | (Atlas.IsNotNull ? LightParts.Volumes : 0);

	/// <summary>Brings the <see cref="LightProbe"/>s of the game to the renderer.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<LightProbe, Transform>(() => new Transform());
		app.RequireComponent<LightProbe, Visibility>();
		app.RequireComponent<IrradianceVolume, LightProbe>();
		var render = app.GetResource<RenderApp>();
		render.Own(new LightProbes(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::irradiance_volumes", Source = ShaderSource })));
		app.AddSystem((Query<View<LightProbe, GlobalTransform, InheritedVisibility, ParallaxCorrection, IrradianceVolume>, Filter<Optional<ParallaxCorrection>, Optional<IrradianceVolume>>> probes,
			RenderRes<LightProbes> to) => to.Value.Extract(probes)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<LightProbes> probes, Res<ExtractedViews> views) => probes.Value.Prepare(views.Value.Views)).InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Build();
	}

	private void Extract(Query<View<LightProbe, GlobalTransform, InheritedVisibility, ParallaxCorrection, IrradianceVolume>, Filter<Optional<ParallaxCorrection>, Optional<IrradianceVolume>>> probes)
	{
		Reflections.Clear();
		Volumes.Clear();
		foreach (var (entity, probe, at, shown, parallax, volume) in probes)
		{
			if (!shown.Ref.Value || !Matrix4x4.Invert(at.Ref.Value, out var fromWorld) || !float.IsFinite(fromWorld.GetDeterminant()) || !ExtractedLight.IsFinite(at.Ref.Value.Translation + probe.Ref.Falloff))
				continue;
			ExtractedProbe extracted = new()
			{
				Entity = entity.Ref, World = at.Ref.Value, FromWorld = fromWorld, Falloff = probe.Ref.Falloff, Parallax = parallax.IsValid() ? parallax.Ref : default,
			};
			Reflections.Add(extracted);
			if (volume.IsValid() && volume.Ref.Intensity is >= 0 and < float.PositiveInfinity)
				Volumes.Add(extracted with { Voxels = volume.Ref.Voxels, Intensity = volume.Ref.Intensity });
		}
	}

	private void Prepare(List<ExtractedView> views)
	{
		_probes.Clear();
		_wanted.Clear();
		if (!_device.CanReadCubeArrays && !_reportedDevice)
		{
			foreach (var probe in Reflections)
				_reportedDevice |= _maps.HasLight(probe.Entity);
			if (_reportedDevice)
				_device.Errors.Add("lights", "This GPU cannot read arrays of cubes: light probes with an environment map do nothing.");
		}
		var is3d = false;
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			is3d |= view.Is3d;
		if (is3d)
		{
			foreach (ref readonly var volume in CollectionsMarshal.AsSpan(Volumes))
				Want(volume.Voxels);
		}
		if (_wanted.Count == 0)
		{
			ReleaseAtlas();
			return;
		}
		if (!CollectionsMarshal.AsSpan(_wanted).SequenceEqual(CollectionsMarshal.AsSpan(_placed)))
		{
			ReleaseAtlas();
			(_placed, _wanted) = (_wanted, _placed);
			var (width, height) = (0, 0);
			foreach (var volume in _placed)
				(width, height) = (Math.Max(width, volume.Columns * volume.Width), volume.Y + RowsOf(volume) * volume.Height);
			_atlas = _device.CreateTexture(Label, new(width, height, Format, TextureUsage.Target | TextureUsage.Sampled));
			Atlas = _device.CreateView(Label, _atlas, new(Format));
			Version++;
			_drawn = _images.FramesSent;
		}
		// Else the frame with it got to the GPU, or that refused it.
		if (Atlas.IsNotNull && _drawn == _images.FramesSent && !Draw())
		{
			_device.Release(Atlas);
			_device.Release(_atlas);
			(Atlas, _atlas) = (default, default);
			Version++;
		}
	}

	private static int RowsOf(in Volume volume) => (volume.Layers + volume.Columns - 1) / volume.Columns;

	private void Want(Handle<Image> voxels)
	{
		if (IndexOf(_wanted, voxels) >= 0 || !_images.TryGet(voxels, ViewKind.Array, out var image))
			return;
		string? problem = null;
		if (image.Layers % 3 != 0 || image.Height % 2 != 0)
			problem = $"it has {image.Layers} layers of {image.Width}x{image.Height}: an irradiance volume of X by Y by Z points has 3 Z layers of X by 2 Y pixels";
		var y = _wanted.Count == 0 ? 0 : _wanted[^1].Y + RowsOf(_wanted[^1]) * _wanted[^1].Height;
		Volume volume = new(voxels, image.Version, image.Width, image.Height, image.Layers, 0, y, Math.Clamp(Math.Min(AtlasWidth, _device.MaxTextureSize) / image.Width, 1, image.Layers));
		if (y + RowsOf(volume) * volume.Height > _device.MaxTextureSize)
			problem = "there is no room for it beside the other irradiance volumes";
		if (problem is null)
			_wanted.Add(volume);
		else if (_reported.Add(voxels))
			_device.Errors.Add(GpuImages.NameOf(voxels), problem + ": it is left out");
	}

	private static int IndexOf(List<Volume> volumes, Handle<Image> voxels)
	{
		for (var i = 0; i < volumes.Count; i++)
		{
			if (volumes[i].Image == voxels)
				return i;
		}
		return -1;
	}

	private bool Draw()
	{
		_places.Clear();
		foreach (var volume in _placed)
			_places.Add(new() { X = volume.X, Y = volume.Y, Columns = volume.Columns, Layers = volume.Layers });
		_places.Upload(_device);
		if (_places.Buffer.IsNull || !_pipelines.TryGet(_pipeline, out var pipeline))
			return false;
		var pass = _device.BeginPass(Label, new(Atlas, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		var isGood = true;
		for (var i = 0; i < _placed.Count; i++)
		{
			var volume = _placed[i];
			_images.TryGet(volume.Image, ViewKind.Array, out var image);
			var group = _device.CreateBindGroup(Label, _layout, [new(0, _places.Buffer, size: PlaceSize), new(1, image.View)]);
			isGood &= group.IsNotNull;
			if (group.IsNull)
				break;
			pass.SetBindGroup(0, group, (uint)(i * sizeof(Place)));
			pass.SetScissor(volume.X, volume.Y, volume.Columns * volume.Width, RowsOf(volume) * volume.Height);
			pass.Draw(3);
			_groups.Add(group);
		}
		pass.End();
		foreach (var group in _groups)
			_device.Release(group);
		_groups.Clear();
		return isGood;
	}

	/// <summary>Adds those that a camera sees, the nearest first, and says where they are.</summary>
	public void AddTo(ref MoreLight more, in ExtractedView view)
	{
		more.FirstProbe = _probes.Count;
		if (Parts.Has(LightParts.Probes))
		{
			Choose(Reflections, view);
			foreach (var (_, index) in _nearest)
			{
				ref readonly var probe = ref CollectionsMarshal.AsSpan(Reflections)[index];
				if (more.Probes == Max || !_maps.TryGetSlot(probe.Entity, out var light, out var slot))
					continue;
				var bounds = probe.Parallax.Mode switch { ParallaxCorrectionMode.Auto => new(0.5f), ParallaxCorrectionMode.Custom => probe.Parallax.Bounds, _ => new Vector3(-1) };
				_probes.Add(Of(probe) with
				{
					Intensity = light.Intensity,
					// The sky of the atmosphere stays where it is. Bevy turns it with the box.
					Rotation = light.Source == AtmosphereRender.Around ? Quaternion.Identity.AsVector4() : (Skybox.RotationOf(light.Rotation).AsQuaternion() * RotationOf(probe)).AsVector4(),
					Bounds = ExtractedLight.IsFinite(bounds) ? bounds : new(-1),
					Layer = slot,
					Center = probe.World.Translation,
				});
				more.Probes++;
			}
		}

		if (!Parts.Has(LightParts.Volumes))
			return;
		Choose(Volumes, view);
		foreach (var (_, index) in _nearest)
		{
			ref readonly var probe = ref CollectionsMarshal.AsSpan(Volumes)[index];
			if (more.Volumes == Max || IndexOf(_placed, probe.Voxels) is not (>= 0 and var place))
				continue;
			var volume = _placed[place];
			_probes.Add(Of(probe) with
			{
				Intensity = probe.Intensity,
				Rotation = RotationOf(probe).AsVector4(),
				Bounds = new(volume.Width, volume.Height / 2, volume.Layers / 3),
				Center = new(volume.X, volume.Y, 0),
				Columns = volume.Columns,
			});
			more.Volumes++;
		}
	}

	/// <summary>Sends what was added. False when the GPU has no room for it.</summary>
	public bool Upload()
	{
		// Nothing empty can be bound.
		if (_probes.Count == 0)
			_probes.Add(default);
		_probes.Upload(_device);
		return _probes.Buffer.IsNotNull;
	}

	private void Choose(List<ExtractedProbe> probes, in ExtractedView view)
	{
		_nearest.Clear();
		Aabb box = new() { HalfExtents = new(0.5f) };
		for (var i = 0; i < probes.Count; i++)
		{
			ref readonly var probe = ref CollectionsMarshal.AsSpan(probes)[i];
			if (view.Frustum.Intersects(box, probe.World))
				_nearest.Add((Vector3.DistanceSquared(probe.World.Translation, view.WorldPosition), i));
		}
		_nearest.Sort(static (a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Index.CompareTo(b.Index));
	}

	private static Uniform Of(in ExtractedProbe probe)
	{
		var m = probe.FromWorld;
		return new() { X = new(m.M11, m.M21, m.M31, m.M41), Y = new(m.M12, m.M22, m.M32, m.M42), Z = new(m.M13, m.M23, m.M33, m.M43), Fade = Vector3.One / Vector3.Max(probe.Falloff, new(1e-4f)) };
	}

	// From the world to its box. One that a parent bends is no turn: the nearest one keeps its z axis.
	private static Quaternion RotationOf(in ExtractedProbe probe)
	{
		ref readonly var m = ref probe.World;
		return Quaternion.Conjugate(Matrix4x4.Decompose(m, out _, out var rotation, out _) ? rotation
			: Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(default, new(-m.M31, -m.M32, -m.M33), new(m.M21, m.M22, m.M23))));
	}

	private void ReleaseAtlas()
	{
		_placed.Clear();
		if (_atlas.IsNull)
			return;
		_device.Release(Atlas);
		_device.Release(_atlas);
		(Atlas, _atlas) = (default, default);
		Version++;
	}

	public void Dispose()
	{
		ReleaseAtlas();
		_probes.Dispose();
		_places.Dispose();
		_device.Release(_layout);
		_layout = default;
	}
}
