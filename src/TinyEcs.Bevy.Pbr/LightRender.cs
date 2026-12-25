using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>A point light, or a spot light.</summary>
internal struct ExtractedLight
{
	public Vector3 Position;
	public float Radius;
	/// <summary>Linear, times its strength per steradian.</summary>
	public Vector3 Color;
	public float Range;
	/// <summary>Of a spot light: where it shines to.</summary>
	public Vector3 Direction;
	/// <summary>What the cosine of the angle to <see cref="Direction"/> is multiplied by, and what is added: 0 and 1 for a point light.</summary>
	public float ConeScale, ConeOffset;
	/// <summary>The ball around all that it lights.</summary>
	public Vector3 ReachCenter;
	public float Reach;
	public RenderLayers Layers;
	public bool CastsShadows;
	/// <summary>Whether it has a <see cref="VolumetricLight"/>.</summary>
	public bool IsVolumetric;
	/// <summary>Whether it is no spot light.</summary>
	public readonly bool IsPoint => ConeScale == 0;
	/// <summary>Of a light that does.</summary>
	public float ShadowDepthBias, ShadowNormalBias, ShadowMapNearZ;
	/// <summary>Of a spot light that casts shadows: as wide as its map is, less than 90 degrees.</summary>
	public float OuterAngle;

	// At 0 every depth would be the same.
	private const float LeastNearZ = 0.001f;

	public static ExtractedLight From(in PointLight light, in Matrix4x4 world, RenderLayers layers) => new()
	{
		Position = world.Translation,
		Radius = light.Radius,
		Color = PerSteradian(light.Color, light.Intensity),
		Range = light.Range,
		ConeOffset = 1,
		ReachCenter = world.Translation,
		Reach = light.Range,
		Layers = layers,
		CastsShadows = light.ShadowMapsEnabled && float.IsFinite(light.ShadowDepthBias + light.ShadowNormalBias + light.ShadowMapNearZ),
		ShadowDepthBias = light.ShadowDepthBias,
		ShadowNormalBias = light.ShadowNormalBias,
		ShadowMapNearZ = MathF.Max(light.ShadowMapNearZ, LeastNearZ),
	};

	public static ExtractedLight From(in SpotLight light, in Matrix4x4 world, RenderLayers layers)
	{
		var direction = ForwardOf(world);
		var outer = MathF.Min(light.OuterAngle, MathF.PI / 2);
		var (sin, cos) = MathF.SinCos(outer);
		var scale = 1 / MathF.Max(MathF.Cos(light.InnerAngle) - cos, 1e-4f);
		// The ball through the tip and the edge of the cone, or for a wide one the ball around the circle of its edge.
		// Far too large ones are no numbers any more: those get the ball of a point light.
		var (ahead, reach) = light.Range > 1e5f ? (0, 1) : outer > MathF.PI / 4 ? (cos, sin) : (0.5f / cos, 0.5f / cos);
		return new()
		{
			Position = world.Translation,
			Radius = light.Radius,
			Color = PerSteradian(light.Color, light.Intensity),
			Range = light.Range,
			Direction = direction,
			ConeScale = scale,
			ConeOffset = -cos * scale,
			ReachCenter = world.Translation + direction * (ahead * MathF.Min(light.Range, 1e5f)),
			Reach = reach * light.Range,
			Layers = layers,
			CastsShadows = light.ShadowMapsEnabled && outer > 0 && float.IsFinite(light.ShadowDepthBias + light.ShadowNormalBias + light.ShadowMapNearZ),
			ShadowDepthBias = light.ShadowDepthBias,
			ShadowNormalBias = light.ShadowNormalBias,
			ShadowMapNearZ = MathF.Max(light.ShadowMapNearZ, LeastNearZ),
			OuterAngle = MathF.Min(outer, MathF.PI / 2 - 1e-4f),
		};
	}

	/// <summary>Not a number when the light is flat along it.</summary>
	public static Vector3 ForwardOf(in Matrix4x4 world) => -Vector3.Normalize(new(world.M31, world.M32, world.M33));

	public static bool IsFinite(Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

	private static Vector3 PerSteradian(Color color, float lumens) => color.ToLinear().AsVector3() * (lumens / (4 * MathF.PI));
}

internal struct ExtractedDirectionalLight
{
	public ulong Entity;
	public Vector3 ToLight;
	/// <summary>Linear, times its strength.</summary>
	public Vector3 Color;
	public RenderLayers Layers;
	public bool CastsShadows;
	/// <summary>Whether it has a <see cref="VolumetricLight"/>.</summary>
	public bool IsVolumetric;
	public float ShadowDepthBias, ShadowNormalBias;
	/// <summary>Of a light that casts shadows: it has bounds.</summary>
	public CascadeShadowConfig Cascades;
}

/// <summary>Resource of the render app: the lights of the frame that are not hidden.</summary>
internal sealed class ExtractedLights
{
	public readonly List<ExtractedLight> Lights = [];
	/// <summary>Those that cast shadows first, then by entity: when there are too many for a camera, the first ones shine.</summary>
	public readonly List<ExtractedDirectionalLight> Directional = [];
	/// <summary>Of the cameras that have their own.</summary>
	public readonly List<(ulong Camera, Vector3 Color)> Ambient = [];
	public Vector3 GlobalAmbient;
	/// <summary>Of the cameras that have one.</summary>
	public readonly List<(ulong Camera, DistanceFog Fog)> Fogs = [];
	/// <summary>Of the cameras that have one.</summary>
	public readonly List<(ulong Camera, ClusterConfig Config)> Clusters = [];
	/// <summary>Of the cameras that have one.</summary>
	public readonly List<(ulong Camera, ScreenSpaceTransmission Transmission)> Transmissions = [];
	/// <summary>The cameras with <see cref="ShadowFilteringMethod.Hardware2x2"/>.</summary>
	public readonly List<ulong> Hardware2x2 = [];
	/// <summary>As the game has it in <see cref="DirectionalLightShadowMap"/>.</summary>
	public int ShadowMapSize;
	/// <summary>The same in <see cref="PointLightShadowMap"/>.</summary>
	public int PointShadowMapSize;
	/// <summary>Whether a spot or directional light casts shadows, and whether a point light does.</summary>
	public bool HasFlatShadows, HasPointShadows;
	/// <summary>Whether a light casts shadows.</summary>
	public bool HasShadows => HasFlatShadows || HasPointShadows;

	public void Extract(
		Query<View<PointLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> points,
		Query<View<SpotLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> spots,
		Query<View<DirectionalLight, GlobalTransform, InheritedVisibility, RenderLayers, CascadeShadowConfig>, Filter<Optional<RenderLayers>, Optional<CascadeShadowConfig>>> directional,
		Query<View<AmbientLight>> ambient, GlobalAmbientLight global, Query<View<DistanceFog>> fogs,
		Query<View<ShadowFilteringMethod>> filters, Query<View<ClusterConfig>> clusters, Query<View<ScreenSpaceTransmission>> transmissions, Query<Empty, With<VolumetricLight>> volumetric, DirectionalLightShadowMap shadowMap,
		PointLightShadowMap pointShadowMap)
	{
		HasFlatShadows = HasPointShadows = false;
		(ShadowMapSize, PointShadowMapSize) = (shadowMap.Size, pointShadowMap.Size);
		Hardware2x2.Clear();
		foreach (var (camera, filter) in filters)
		{
			if (filter.Ref == ShadowFilteringMethod.Hardware2x2)
				Hardware2x2.Add(camera.Ref);
		}

		Lights.Clear();
		foreach (var (entity, light, at, shown, layers) in points)
		{
			if (shown.Ref.Value)
				Add(ExtractedLight.From(light.Ref, at.Ref.Value, layers.IsValid() ? layers.Ref : new()) with { IsVolumetric = volumetric.Contains(entity.Ref) });
		}
		foreach (var (entity, light, at, shown, layers) in spots)
		{
			if (shown.Ref.Value)
				Add(ExtractedLight.From(light.Ref, at.Ref.Value, layers.IsValid() ? layers.Ref : new()) with { IsVolumetric = volumetric.Contains(entity.Ref) });
		}

		Directional.Clear();
		foreach (var (entity, light, at, shown, layers, cascades) in directional)
		{
			ExtractedDirectionalLight sun = new()
			{
				Entity = entity.Ref,
				ToLight = -ExtractedLight.ForwardOf(at.Ref.Value),
				Color = light.Ref.Color.ToLinear().AsVector3() * light.Ref.Illuminance,
				Layers = layers.IsValid() ? layers.Ref : new(),
				IsVolumetric = volumetric.Contains(entity.Ref),
				CastsShadows = light.Ref.ShadowMapsEnabled && cascades.IsValid() && cascades.Ref.Bounds is { Length: > 0 }
					&& float.IsFinite(light.Ref.ShadowDepthBias + light.Ref.ShadowNormalBias),
				ShadowDepthBias = light.Ref.ShadowDepthBias,
				ShadowNormalBias = light.Ref.ShadowNormalBias,
				Cascades = cascades.IsValid() ? cascades.Ref : default,
			};
			if (!shown.Ref.Value || !ExtractedLight.IsFinite(sun.ToLight) || !ExtractedLight.IsFinite(sun.Color))
				continue;
			Directional.Add(sun);
			HasFlatShadows |= sun.CastsShadows;
		}
		// Not in the order of storage, which any other component changes. As Bevy says it does: its sort puts those with shadows last, against its comment.
		Directional.Sort(static (a, b) => a.CastsShadows != b.CastsShadows ? b.CastsShadows.CompareTo(a.CastsShadows) : a.Entity.CompareTo(b.Entity));

		Ambient.Clear();
		foreach (var (camera, light) in ambient)
			Ambient.Add((camera.Ref, AmbientColor(light.Ref.Color, light.Ref.Brightness)));
		GlobalAmbient = AmbientColor(global.Color, global.Brightness);

		Fogs.Clear();
		foreach (var (camera, fog) in fogs)
			Fogs.Add((camera.Ref, fog.Ref));

		Clusters.Clear();
		foreach (var (camera, config) in clusters)
			Clusters.Add((camera.Ref, config.Ref));

		Transmissions.Clear();
		foreach (var (camera, transmission) in transmissions)
			Transmissions.Add((camera.Ref, transmission.Ref));
	}

	public Vector3 AmbientOf(ulong camera)
	{
		foreach (var (entity, color) in Ambient)
		{
			if (entity == camera)
				return color;
		}
		return GlobalAmbient;
	}

	public FogUniform FogOf(ulong camera)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(Fogs))
		{
			if (entry.Camera == camera)
				return FogUniform.Of(entry.Fog);
		}
		return default;
	}

	public ClusterConfig ConfigOf(ulong camera)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(Clusters))
		{
			if (entry.Camera == camera)
				return entry.Config;
		}
		return new();
	}

	public ScreenSpaceTransmission TransmissionOf(ulong camera)
	{
		foreach (ref readonly var entry in CollectionsMarshal.AsSpan(Transmissions))
		{
			if (entry.Camera == camera)
				return entry.Transmission;
		}
		return new();
	}

	private static Vector3 AmbientColor(Color color, float brightness)
	{
		var light = color.ToLinear().AsVector3() * brightness;
		return ExtractedLight.IsFinite(light) ? light : Vector3.Zero;
	}

	// One light that is no number would make all that it reaches black or white, and so would a radius below 0.
	private void Add(in ExtractedLight light)
	{
		if (light.Radius is not (>= 0 and < float.PositiveInfinity) || !ExtractedLight.IsFinite(light.Direction * light.ConeScale) || !ExtractedLight.IsFinite(light.Color))
			return;
		Lights.Add(light);
		HasFlatShadows |= light.CastsShadows && !light.IsPoint;
		HasPointShadows |= light.CastsShadows && light.IsPoint;
	}
}

internal static class LightChoice
{
	// Of each light that is chosen: its distance, and its index after that, so that equal ones keep their order.
	[ThreadStatic]
	private static List<ulong>? s_keys;

	/// <summary>Fills <paramref name="chosen"/> with the indices of the point and spot lights that reach into a view, the nearest first.</summary>
	public static void Choose(ReadOnlySpan<ExtractedLight> lights, in ExtractedView view, List<int> chosen)
	{
		var keys = s_keys ??= [];
		keys.Clear();
		for (var i = 0; i < lights.Length; i++)
		{
			ref readonly var light = ref lights[i];
			if (!(light.Range > 0) || !light.Layers.Intersects(view.Layers) || !view.Frustum.Intersects(light.ReachCenter, light.Reach))
				continue;
			// The bits of numbers that are not negative are in the order of the numbers.
			keys.Add((ulong)BitConverter.SingleToUInt32Bits(Vector3.DistanceSquared(light.Position, view.WorldPosition)) << 32 | (uint)i);
		}
		keys.Sort();
		chosen.Clear();
		foreach (var key in keys)
			chosen.Add((int)(uint)key);
	}
}

/// <summary>Resource of the render app: the lights that shine for each view.</summary>
internal sealed class LightChoices(RenderDevice device)
{
	public const int MaxDirectional = 4;

	// By view, longer than there are views. Of a view that is not 3D they are empty.
	private readonly List<(List<int> Points, List<int> Directional)> _views = [];
	private readonly List<ClusterConfig> _configs = [];
	// The cameras that were reported.
	private readonly HashSet<ulong> _tooManyDirectional = [];

	/// <summary>The point and spot lights of a view, by their index in <see cref="ExtractedLights.Lights"/>, the nearest first.</summary>
	public List<int> PointsOf(int view) => _views[view].Points;

	/// <summary>The same in <see cref="ExtractedLights.Directional"/>.</summary>
	public List<int> DirectionalOf(int view) => _views[view].Directional;

	/// <summary>How a view is cut into clusters, as its camera has it.</summary>
	public ClusterConfig ConfigOf(int view) => _configs[view];

	public void Choose(ExtractedLights lights, List<ExtractedView> views)
	{
		while (_views.Count < views.Count)
			_views.Add(([], []));
		_configs.Clear();
		for (var i = 0; i < views.Count; i++)
		{
			ref readonly var view = ref CollectionsMarshal.AsSpan(views)[i];
			var (points, directional) = _views[i];
			points.Clear();
			directional.Clear();
			_configs.Add(lights.ConfigOf(view.Camera));
			if (!view.Is3d)
				continue;

			for (var light = 0; light < lights.Directional.Count; light++)
			{
				if (!lights.Directional[light].Layers.Intersects(view.Layers))
					continue;
				if (directional.Count == MaxDirectional)
				{
					if (_tooManyDirectional.Add(view.Camera))
						device.Errors.Add("lights", $"Camera entity {view.Camera} has more than 4 directional lights: only 4 of them shine.");
					break;
				}
				directional.Add(light);
			}
			// Not one of them shines without clusters, so they need no shadow maps either.
			if (_configs[i].Kind != ClusterConfig.Mode.None)
				LightChoice.Choose(CollectionsMarshal.AsSpan(lights.Lights), view, points);
		}
	}
}

/// <summary>Resource of the render app: <c>@group(3)</c> of a 3D camera's pass, one place per view, as <see cref="ViewUniforms"/>.</summary>
internal sealed unsafe class LightUniforms : IDisposable
{
	// PointLight in the shader.
	[StructLayout(LayoutKind.Sequential, Size = 64)]
	private struct PointUniform
	{
		public Vector3 Position;
		public float Radius;
		public Vector3 Color;
		public float InverseSquareRange;
		public Vector3 Direction;
		public float ConeScale, ConeOffset;
		public int ShadowLayer;
		public float ShadowDepthBias, ShadowNormalBias;
	}

	// DirectionalLight in the shader.
	[StructLayout(LayoutKind.Sequential, Size = 336)]
	private struct DirectionalUniform
	{
		public Vector3 ToLight;
		public float ShadowDepthBias;
		public Vector3 Color;
		public float ShadowNormalBias;
		public Matrices4 ClipFromWorld;
		public Vector4 FarBounds, TexelSizes;
		public int CascadeCount, ShadowLayer;
		public float CascadeOverlap;
	}

	[InlineArray(Cascade.Max)]
	private struct Matrices4
	{
		private Matrix4x4 _first;
	}

	[InlineArray(ShadowMaps.Max)]
	private struct Matrices8
	{
		private Matrix4x4 _first;
	}

	[InlineArray(LightChoices.MaxDirectional)]
	private struct Directionals
	{
		private DirectionalUniform _first;
	}

	[InlineArray(ShadowMaps.Max)]
	private struct Floats8
	{
		private float _first;
	}

	// Lights in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Explicit, Size = 9 * 256)]
	private struct Uniform
	{
		[FieldOffset(0)] public Vector3 Ambient;
		[FieldOffset(12)] public int DirectionalCount;
		[FieldOffset(16)] public ShadowFilteringMethod ShadowFilter;
		[FieldOffset(20)] public int FirstCluster;
		[FieldOffset(24)] public Vector2 ClusterSlices;
		[FieldOffset(32)] public int ClusterColumns;
		[FieldOffset(36)] public int ClusterRows;
		[FieldOffset(40)] public int ClusterDepth;
		[FieldOffset(44)] public int ClusterIsOrthographic;
		[FieldOffset(48)] public Matrix4x4 ClusterFromWorld;
		[FieldOffset(112)] public Matrices8 SpotClipFromWorld;
		[FieldOffset(624)] public Directionals Directional;
		[FieldOffset(NearZ)] public Floats8 PointNearZ;
		[FieldOffset(NearZ + 32)] public Vector4 EnvironmentRotation;
		[FieldOffset(NearZ + 48)] public float EnvironmentIntensity;
		[FieldOffset(NearZ + 52)] public int EnvironmentLevels;
		[FieldOffset(NearZ + 56)] public float MipBias;
		[FieldOffset(NearZ + 60)] public int HasOcclusion;
		[FieldOffset(NearZ + 64)] public FogUniform Fog;
		// Where Fog has nothing: how often the picture behind a surface is looked up, 0 for not at all, and times 256 a number for what looks different in each frame.
		[FieldOffset(NearZ + 124)] public uint Transmission;
		[FieldOffset(LightsSize)] public MoreLight More;
	}

	private const int NearZ = 1968, LightsSize = NearZ + 128;

	private readonly RenderDevice _device;
	private readonly ShadowMaps _maps;
	private readonly ToneTable _table;
	private readonly GpuBuffer<Uniform> _uniforms = new("lights", BufferUsage.Uniform);
	// The point and spot lights, their clusters, and which lights those have: the views one after another. What says where something is counts from the beginning of its buffer.
	private readonly GpuBuffer<PointUniform> _points = new("point lights", BufferUsage.Storage);
	private readonly GpuBuffer<Cluster> _clusters = new("light clusters", BufferUsage.Storage);
	private readonly GpuBuffer<int> _indices = new("light indices", BufferUsage.Storage);
	internal readonly ClusterLists _lists = new();
	private readonly List<bool> _casts = [];
	// The cameras that were reported.
	private readonly HashSet<ulong> _wrongConfigs = [], _fullLists = [];
	private readonly EnvironmentMaps _environment;
	private readonly AmbientOcclusion _occlusion;
	private readonly LightProbes _probes;
	private readonly RectLights _rects;
	private readonly AtmosphereRender _air;
	private readonly ReflectionRender _reflections;
	private readonly SceneDepths _depths;
	private readonly ClusteredDecals _decals;
	private readonly TransparencyLists _transparency;
	private readonly ClusterLists _decalLists = new();
	private readonly List<int> _seenDecals = [];
	private (BufferId Uniforms, BufferId Points, BufferId Clusters, BufferId Indices, int Flat, int Cubes, uint Table, uint Occlusion) _bound;
	// The same of the LightParts.
	private (LightParts Parts, BufferId Probes, uint ProbeMaps, uint Volumes, BufferId Rects, uint Air, uint Reflections, uint Depths, BufferId Decals, uint DecalImages, uint Fragments) _boundMore;
	private readonly BindingLayout[] _bindings = [];
	private readonly Dictionary<(LightParts Parts, bool WithBehind), BindGroupLayoutId> _layouts = [];
	// One for each map of the surroundings that is in use, by its version, and what each view has of its own, and that of each view: none when it is not 3D.
	private readonly List<(uint Map, OfView Own, BindGroupId Group)> _groups = [];
	private readonly List<BindGroupId> _ofView = [];
	// The same with the picture behind, of the views that need it. Made anew in each frame: it costs little, and nothing has to notice that a texture was replaced.
	private readonly List<BindGroupId> _withBehind = [];
	private readonly List<(int First, int Count)> _pointsOf = [];
	private bool _reportedDevice;

	/// <summary>What only one view has.</summary>
	private readonly record struct OfView(TextureViewId Occlusion, TextureViewId Reflected, TextureViewId Depth, BufferId Fragments);

	/// <summary>How many indices each camera has at most. Less for tests.</summary>
	internal int MaxIndices = ClusterLists.MaxIndices;

	public LightUniforms(RenderApp render)
	{
		_device = render.Device;
		_maps = render.App.GetResource<ShadowMaps>();
		_table = render.App.GetResource<ToneTable>();
		_environment = render.App.GetResource<EnvironmentMaps>();
		_occlusion = render.App.GetResource<AmbientOcclusion>();
		_probes = render.App.GetResource<LightProbes>();
		_rects = render.App.GetResource<RectLights>();
		_air = render.App.GetResource<AtmosphereRender>();
		_reflections = render.App.GetResource<ReflectionRender>();
		_depths = render.App.GetResource<SceneDepths>();
		_decals = render.App.GetResource<ClusteredDecals>();
		_transparency = render.App.GetResource<TransparencyLists>();
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed)
			return;
		List<BindingLayout> bindings = [
			new(0, BindingKind.Uniform, ShaderStages.Fragment, LightsSize, HasOffset: true),
			new(1, BindingKind.DepthTextureArray, ShaderStages.Fragment),
			new(2, BindingKind.ComparisonSampler, ShaderStages.Fragment),
			new(4, BindingKind.Texture, ShaderStages.Fragment),
			new(5, BindingKind.Sampler, ShaderStages.Fragment),
			new(6, BindingKind.CubeTexture, ShaderStages.Fragment),
			new(7, BindingKind.CubeTexture, ShaderStages.Fragment),
			new(8, BindingKind.Sampler, ShaderStages.Fragment),
			new(10, BindingKind.Storage, ShaderStages.Fragment, sizeof(PointUniform)),
			new(11, BindingKind.Storage, ShaderStages.Fragment, sizeof(Cluster)),
			new(12, BindingKind.Storage, ShaderStages.Fragment, sizeof(int))];
		// Not every GPU has these two.
		if (_maps.Cubes is not null)
			bindings.Add(new(3, BindingKind.DepthCubeArray, ShaderStages.Fragment));
		if (_device.CanCompute)
			bindings.Add(new(9, BindingKind.UnfilteredTexture, ShaderStages.Fragment));
		_bindings = [.. bindings];
		Layout = _device.CreateLayout("lights", _bindings);
		LayoutWithBehind = _device.CreateLayout("lights and what is behind", [.. _bindings, s_behind]);
	}

	private static readonly BindingLayout s_behind = new(13, BindingKind.Texture, ShaderStages.Fragment);

	public BindGroupLayoutId Layout { get; private set; }

	/// <summary>For materials with <see cref="MaterialTraits.Refracts"/>.</summary>
	public BindGroupLayoutId LayoutWithBehind { get; private set; }

	/// <summary>What the lit shaders of this frame have, those of all cameras. Settled in <see cref="Upload"/>.</summary>
	public LightParts Parts { get; private set; }

	/// <summary><see cref="Layout"/> or <see cref="LayoutWithBehind"/> for the <see cref="Parts"/>.</summary>
	public BindGroupLayoutId LayoutOf(bool withBehind)
	{
		if (Parts == 0)
			return withBehind ? LayoutWithBehind : Layout;
		if (_layouts.TryGetValue((Parts, withBehind), out var layout))
			return layout;
		// Lights is longer then.
		List<BindingLayout> bindings = [_bindings[0] with { Size = sizeof(Uniform) }, .. _bindings.AsSpan(1)];
		if (withBehind)
			bindings.Add(s_behind);
		if (Parts.Has(LightParts.Surroundings))
			bindings.Add(new(14, BindingKind.Storage, ShaderStages.Fragment, LightProbes.ProbeSize));
		if (Parts.Has(LightParts.Probes))
			bindings.AddRange([new(15, BindingKind.CubeTextureArray, ShaderStages.Fragment), new(16, BindingKind.CubeTextureArray, ShaderStages.Fragment)]);
		if (Parts.Has(LightParts.Volumes))
			bindings.Add(new(17, BindingKind.Texture, ShaderStages.Fragment));
		if (Parts.Has(LightParts.Rects))
			bindings.Add(new(18, BindingKind.Storage, ShaderStages.Fragment, RectLights.BufferSize));
		if (Parts.Has(LightParts.Air))
			bindings.Add(new(19, BindingKind.Texture, ShaderStages.Fragment));
		if (Parts.Has(LightParts.Reflections))
			bindings.Add(new(20, BindingKind.Texture, ShaderStages.Fragment));
		if (Parts.Has(LightParts.SceneDepth))
			bindings.Add(new(21, BindingKind.UnfilteredTexture, ShaderStages.Fragment));
		if (Parts.Has(LightParts.Decals))
			bindings.AddRange([new(22, BindingKind.Storage, ShaderStages.Fragment, ClusteredDecals.DecalSize), new(23, BindingKind.TextureArray, ShaderStages.Fragment)]);
		if (Parts.Has(LightParts.Fragments))
			bindings.Add(new(24, BindingKind.StorageWrite, ShaderStages.Fragment, TransparencyLists.LeastSize));
		_layouts.Add((Parts, withBehind), layout = _device.CreateLayout($"lights with {Parts}", CollectionsMarshal.AsSpan(bindings)));
		return layout;
	}

	/// <summary>What <see cref="LightParts"/> define in the shaders.</summary>
	public static string[] DefinesOf(LightParts parts)
	{
		List<string> names = ["MORE_LIGHT"];
		if (parts.Has(LightParts.Surroundings))
			names.Add("MORE_SURROUNDINGS");
		if (parts.Has(LightParts.Probes))
			names.Add("LIGHT_PROBES");
		if (parts.Has(LightParts.Volumes))
			names.Add("IRRADIANCE_VOLUMES");
		if (parts.Has(LightParts.Rects))
			names.Add("RECT_LIGHTS");
		if (parts.Has(LightParts.Air))
			names.Add("ATMOSPHERE");
		if (parts.Has(LightParts.Reflections))
			names.Add("SCREEN_SPACE_REFLECTIONS");
		if (parts.Has(LightParts.SceneDepth))
			names.Add("SCENE_DEPTH");
		if (parts.Has(LightParts.Decals))
			names.Add("CLUSTERED_DECALS");
		if (parts.Has(LightParts.Fragments))
			names.Add("ORDER_INDEPENDENT_TRANSPARENCY");
		return [.. names];
	}

	/// <summary>Copies the lights of each view to the GPU.</summary>
	public void Upload(ExtractedLights lights, LightChoices choices, List<ExtractedView> views, Prepasses prepasses)
	{
		_uniforms.Clear();
		_points.Clear();
		_clusters.Clear();
		_indices.Clear();
		_pointsOf.Clear();
		Parts = _probes.Parts | (_rects.All.Count > 0 ? LightParts.Rects : 0) | (_air.IsSeen ? LightParts.Air : 0) | (_reflections.IsSeen ? LightParts.Reflections : 0) | (_depths.IsSeen ? LightParts.SceneDepth : 0)
			| (_decals.IsSeen ? LightParts.Decals : 0) | (_transparency.IsSeen ? LightParts.Fragments : 0);
		if (Parts.Has(LightParts.Rects))
			_rects.Begin();
		for (var i = 0; i < views.Count; i++)
		{
			ref var view = ref CollectionsMarshal.AsSpan(views)[i];
			if (!view.Is3d)
			{
				_uniforms.Add(default);
				_pointsOf.Add(default);
				continue;
			}
			var transmission = lights.TransmissionOf(view.Camera);
			view.TransmissionSteps = _device.CanPrepass ? Math.Max(transmission.Steps, 0) : 0;
			_uniforms.Add(Of(i, view, lights, choices, prepasses[i].MipBias) with
			{
				Transmission = view.TransmissionSteps == 0 ? 0 : transmission.Taps | (prepasses[i].HasTaa ? (uint)prepasses[i].Record.Frame % 64 << 8 : 0),
			});
		}
		// Nothing empty can be bound.
		if (_points.Count == 0)
			_points.Add(default);
		if (_clusters.Count == 0)
			_clusters.Add(default);
		if (_indices.Count == 0)
			_indices.Add(default);
		_uniforms.Upload(_device);
		_points.Upload(_device);
		_clusters.Upload(_device);
		_indices.Upload(_device);
		var hasMore = (!Parts.Has(LightParts.Surroundings) || _probes.Upload()) & (!Parts.Has(LightParts.Rects) || _rects.Upload());

		_ofView.Clear();
		ReleaseWithBehind();
		var current = (_uniforms.Buffer, _points.Buffer, _clusters.Buffer, _indices.Buffer, _maps.Flat.Version, _maps.Cubes?.Version ?? 0, _table.Version, _occlusion.Version);
		var more = Parts == 0 ? default : (Parts, _probes.Buffer, _environment.Probes.Version, _probes.Version, _rects.Buffer, _air.Version, _reflections.Version, _depths.Version, _decals.Buffer, _decals.Version, _transparency.Version);
		if (current != _bound || more != _boundMore)
			ReleaseGroups();
		for (var i = _groups.Count - 1; i >= 0; i--)
		{
			// One that was refused is tried again with the next version of the image.
			if (_environment.Has(_groups[i].Map) && !(_groups[i].Group.IsNull && _environment.IsFiltered(_groups[i].Map)))
				continue;
			_device.Release(_groups[i].Group);
			_groups.RemoveAt(i);
		}
		if (views.Count == 0 || _uniforms.Buffer.IsNull || _points.Buffer.IsNull || _clusters.Buffer.IsNull || _indices.Buffer.IsNull || _maps.Flat.All.IsNull || _maps.Cubes is { All.IsNull: true } || !hasMore)
			return;
		(_bound, _boundMore) = (current, more);
		for (var i = 0; i < views.Count; i++)
		{
			var own = OwnOf(i);
			_ofView.Add(views[i].Is3d && !(_device.CanCompute && own.Occlusion.IsNull) ? GroupOf(_environment.MapOf(views[i].Camera, out var light), light.Source, own) : default);
		}
	}

	private OfView OwnOf(int view) => new(_occlusion.Of(view), _reflections.Of(view).Reflected, _depths.Of(view), _transparency.IsSeen ? _transparency.Of(view) : default);

	// One that the GPU refused is kept as none, so it is reported once: the lights are there without the map.
	private BindGroupId GroupOf(in EnvironmentMap map, Handle<Image> source, in OfView own)
	{
		var isBlack = map.Version == _environment.Black.Version;
		foreach (var (version, its, there) in _groups)
		{
			if (version == map.Version && its == own)
				return there.IsNull && !isBlack ? GroupOf(_environment.Black, default, own) : there;
		}
		_groups.Add((map.Version, own, CreateGroup(isBlack ? "lights" : EnvironmentMaps.NameOf(source) + " lights", map, own, LayoutOf(withBehind: false), default)));
		return GroupOf(map, source, own);
	}

	private BindGroupId CreateGroup(string label, in EnvironmentMap map, in OfView own, BindGroupLayoutId layout, TextureViewId behind)
	{
		Span<Binding> bindings = [new(0, _uniforms.Buffer, size: (ulong)(Parts == 0 ? LightsSize : sizeof(Uniform))), new(1, _maps.Flat.All), new(2, _maps.Sampler), new(4, _table.View), new(5, _table.Sampler),
			new(6, map.Diffuse), new(7, map.Specular), new(8, _environment.Sampler), new(10, _points.Buffer), new(11, _clusters.Buffer), new(12, _indices.Buffer),
			default, default, default, default, default, default, default, default, default, default, default, default, default, default];
		var count = 11;
		if (_maps.Cubes is { } cubes)
			bindings[count++] = new(3, cubes.All);
		if (_device.CanCompute)
			bindings[count++] = new(9, own.Occlusion);
		if (behind.IsNotNull)
			bindings[count++] = new(13, behind);
		if (Parts.Has(LightParts.Surroundings))
			bindings[count++] = new(14, _probes.Buffer);
		if (Parts.Has(LightParts.Probes))
			(bindings[count++], bindings[count++]) = (new(15, _environment.Probes.Diffuse), new(16, _environment.Probes.Specular));
		if (Parts.Has(LightParts.Volumes))
			bindings[count++] = new(17, _probes.Atlas);
		if (Parts.Has(LightParts.Rects))
			bindings[count++] = new(18, _rects.Buffer);
		if (Parts.Has(LightParts.Air))
			bindings[count++] = new(19, _air.Between);
		// A camera without any does not read it, but something has to be there.
		if (Parts.Has(LightParts.Reflections))
			bindings[count++] = new(20, own.Reflected.IsNull ? _table.View : own.Reflected);
		if (Parts.Has(LightParts.SceneDepth))
			bindings[count++] = new(21, own.Depth.IsNull ? _table.View : own.Depth);
		if (Parts.Has(LightParts.Decals))
			(bindings[count++], bindings[count++]) = (new(22, _decals.Buffer), new(23, _decals.Images));
		if (Parts.Has(LightParts.Fragments))
			bindings[count++] = new(24, own.Fragments);
		return _device.CreateBindGroup(label, layout, bindings[..count]);
	}

	/// <summary>Once the phases are filled: gives each view that has something with <see cref="MaterialTraits.Refracts"/> the picture behind it.</summary>
	public void BindBehind(List<ExtractedView> views, RenderPhases phases, CameraTextures textures)
	{
		for (var i = 0; i < _ofView.Count; i++)
		{
			_withBehind.Add(default);
			if (phases[i].Transmissive.Count == 0 || _ofView[i].IsNull)
				continue;
			if (!_device.CanPrepass && !_reportedDevice)
			{
				_reportedDevice = true;
				_device.Errors.Add("cameras", "This GPU cannot go on with a picture in a second pass: what lets light through shows its environment map, not what is behind it.");
			}
			// The shader does not read it without steps, but something has to be there.
			var behind = _table.View;
			if (views[i].TransmissionSteps > 0 && !textures.Get(views[i]).TryGetBehind(out _, out behind))
				continue;
			var map = _environment.MapOf(views[i].Camera, out _);
			var own = OwnOf(i);
			// That the GPU refused the map is reported already.
			if (_groups.Contains((map.Version, own, default)))
				map = _environment.Black;
			_withBehind[i] = CreateGroup("lights and what is behind", map, own, LayoutOf(withBehind: true), behind);
		}
	}

	/// <summary>Where the point and spot lights of a view begin in the shader, and how many of <see cref="LightChoices.PointsOf"/>, the first ones, are there.</summary>
	public (int First, int Count) PointsOf(int view) => _pointsOf[view];

	/// <summary>Whether <see cref="TryBind"/> will be true.</summary>
	public bool CanBind(int view) => view < _ofView.Count && _ofView[view].IsNotNull;

	/// <summary>Sets <c>@group(3)</c> to the lights of a view. False when the GPU refused them, which was reported: nothing lit can be drawn.</summary>
	/// <param name="pass">The pass.</param>
	/// <param name="view">The view.</param>
	/// <param name="withBehind">Whether with the picture behind, for a <see cref="LayoutWithBehind"/>.</param>
	public bool TryBind(PassState pass, int view, bool withBehind = false)
	{
		var groups = withBehind ? _withBehind : _ofView;
		if (view >= groups.Count || groups[view].IsNull)
			return false;
		pass.SetBindGroup(3, groups[view], (uint)(view * sizeof(Uniform)));
		return true;
	}

	public void Dispose()
	{
		ReleaseGroups();
		ReleaseWithBehind();
		_uniforms.Dispose();
		_points.Dispose();
		_clusters.Dispose();
		_indices.Dispose();
		_device.Release(Layout);
		_device.Release(LayoutWithBehind);
		Layout = LayoutWithBehind = default;
		foreach (var layout in _layouts.Values)
			_device.Release(layout);
		_layouts.Clear();
	}

	// From the middle of a pixel to its corner.
	private const float Diagonal = 1.41421356f;

	private Uniform Of(int view, in ExtractedView seen, ExtractedLights lights, LightChoices choices, float mipBias)
	{
		var camera = seen.Camera;
		var environment = _environment.MapOf(camera, out var surroundings);
		Uniform uniform = new()
		{
			EnvironmentRotation = Skybox.RotationOf(surroundings.Rotation),
			EnvironmentIntensity = surroundings.Intensity,
			EnvironmentLevels = environment.Levels,
			MipBias = mipBias,
			HasOcclusion = _occlusion.Has(view) ? 1 : 0,
			Fog = lights.FogOf(camera),
			Ambient = lights.AmbientOf(camera),
			ShadowFilter = lights.Hardware2x2.Contains(camera) ? ShadowFilteringMethod.Hardware2x2 : ShadowFilteringMethod.Gaussian,
		};
		if (Parts.Has(LightParts.Surroundings))
		{
			_probes.AddTo(ref uniform.More, seen);
			// 0 levels would say that there is nothing around at all.
			(uniform.More.EnvironmentIntensity, uniform.EnvironmentIntensity, uniform.EnvironmentLevels) = (environment.Levels > 0 ? surroundings.Intensity : 0, 1, Math.Max(environment.Levels, 1));
		}
		if (Parts.Has(LightParts.Rects))
			_rects.AddTo(ref uniform.More, seen);
		if (Parts.Has(LightParts.Air))
			_air.AddTo(ref uniform.More, view);
		if (Parts.Has(LightParts.Reflections))
			uniform.More.Reflections = _reflections.Of(view).Ends;
		var maps = CollectionsMarshal.AsSpan(_maps.Views);
		foreach (var index in choices.DirectionalOf(view))
		{
			ref readonly var light = ref CollectionsMarshal.AsSpan(lights.Directional)[index];
			ref var to = ref uniform.Directional[uniform.DirectionalCount++];
			to = new() { ToLight = light.ToLight, Color = light.Color };
			var cascades = _maps.CascadesOf(view, index);
			if (cascades.Count == 0)
				continue;
			(to.ShadowDepthBias, to.ShadowNormalBias) = (light.ShadowDepthBias, light.ShadowNormalBias * Diagonal);
			(to.CascadeCount, to.ShadowLayer, to.CascadeOverlap) = (cascades.Count, maps[cascades.First].Layer, light.Cascades.OverlapProportion);
			for (var i = 0; i < cascades.Count; i++)
			{
				ref readonly var map = ref maps[cascades.First + i];
				to.ClipFromWorld[i] = map.ClipFromWorld;
				to.FarBounds[i] = light.Cascades.Bounds[i];
				to.TexelSizes[i] = map.TexelSize;
			}
		}

		AddPoints(ref uniform, seen, lights, CollectionsMarshal.AsSpan(choices.PointsOf(view)), choices.ConfigOf(view));
		return uniform;
	}

	private void AddPoints(ref Uniform uniform, in ExtractedView view, ExtractedLights lights, ReadOnlySpan<int> chosen, in ClusterConfig config)
	{
		var all = CollectionsMarshal.AsSpan(lights.Lights);
		var farthest = ClusterLists.FarthestOf(view, all, chosen);
		_seenDecals.Clear();
		if (Parts.Has(LightParts.Decals))
		{
			_decals.Choose(view, _seenDecals);
			farthest = MathF.Max(farthest, ClusterLists.FarthestOf(view, _decals.Balls, CollectionsMarshal.AsSpan(_seenDecals)));
		}
		var grid = ClusterGrid.Of(config, view, farthest, out var isDefault);
		if (isDefault && _wrongConfigs.Add(view.Camera))
			_device.Errors.Add("lights", $"Camera entity {view.Camera} has a ClusterConfig that makes no sense, or more than {ClusterConfig.MaxClusters} clusters: the default is used.");

		// Nothing to look for: the one empty list will do.
		if (chosen.Length == 0 && _seenDecals.Count == 0)
			grid = default;

		// shortcut: lamps that a full list leaves out may still hold shadow maps, which only costs time; choose the maps after the lists if it shows.
		_casts.Clear();
		foreach (var index in chosen)
			_casts.Add(_maps.PlaceOf(index) >= 0);
		var count = _lists.Assign(grid, view, all, chosen, CollectionsMarshal.AsSpan(_casts), MaxIndices);
		if (count < chosen.Length && _fullLists.Add(view.Camera))
			_device.Errors.Add("lights", $"Camera entity {view.Camera} has lamps in more places than there is room for: those farther away do not shine.");

		(uniform.ClusterFromWorld, uniform.ClusterSlices, uniform.ClusterIsOrthographic) = (grid.FromWorld, grid.Slices, grid.IsOrthographic ? 1 : 0);
		(uniform.ClusterColumns, uniform.ClusterRows, uniform.ClusterDepth, uniform.FirstCluster) = (grid.X, grid.Y, grid.Z, _clusters.Count);
		var (firstPoint, firstIndex) = (_points.Count, _indices.Count);
		_pointsOf.Add((firstPoint, count));
		AddLists(_lists);
		foreach (ref var index in _indices.Items[firstIndex..])
			index += firstPoint;
		if (Parts.Has(LightParts.Decals))
			AddDecals(grid, view);

		var maps = CollectionsMarshal.AsSpan(_maps.Views);
		foreach (var index in chosen[..count])
		{
			ref readonly var light = ref all[index];
			var place = _maps.PlaceOf(index);
			// Of a pixel of its map, per metre of distance.
			var texel = 0f;
			if (place >= 0 && light.IsPoint)
			{
				uniform.PointNearZ[place] = light.ShadowMapNearZ;
				texel = 2f / lights.PointShadowMapSize;
			}
			else if (place >= 0)
			{
				uniform.SpotClipFromWorld[place] = maps[place].ClipFromWorld;
				texel = maps[place].TexelSize;
			}
			_points.Add(new()
			{
				Position = light.Position,
				Radius = light.Radius,
				Color = light.Color,
				InverseSquareRange = 1 / (light.Range * light.Range),
				Direction = light.Direction,
				ConeScale = light.ConeScale,
				ConeOffset = light.ConeOffset,
				ShadowLayer = place,
				ShadowDepthBias = light.ShadowDepthBias,
				ShadowNormalBias = light.ShadowNormalBias * Diagonal * texel,
			});
		}
	}

	private void AddLists(ClusterLists lists)
	{
		var firstIndex = _indices.Count;
		var clusters = CollectionsMarshal.AsSpan(lists.Clusters);
		var to = _clusters.AddRange(clusters.Length);
		for (var i = 0; i < to.Length; i++)
			to[i] = clusters[i] with { First = firstIndex + clusters[i].First };
		CollectionsMarshal.AsSpan(lists.Indices).CopyTo(_indices.AddRange(lists.Indices.Count));
	}

	// The same clusters once more, right after those with the lamps: that is where the shader looks.
	private void AddDecals(in ClusterGrid grid, in ExtractedView view)
	{
		_casts.Clear();
		CollectionsMarshal.SetCount(_casts, _seenDecals.Count);
		CollectionsMarshal.AsSpan(_casts).Clear();
		var chosen = CollectionsMarshal.AsSpan(_seenDecals);
		if (_decalLists.Assign(grid, view, _decals.Balls, chosen, CollectionsMarshal.AsSpan(_casts), MaxIndices) < chosen.Length && grid.Count > 0)
			_decals.Report(view.Camera);
		foreach (ref var place in CollectionsMarshal.AsSpan(_decalLists.Indices))
			place = chosen[place];
		AddLists(_decalLists);
	}

	private void ReleaseWithBehind()
	{
		foreach (var group in _withBehind)
			_device.Release(group);
		_withBehind.Clear();
	}

	private void ReleaseGroups()
	{
		foreach (var (_, _, group) in _groups)
			_device.Release(group);
		_groups.Clear();
		_bound = default;
	}
}

internal static class LightPlugin
{
	/// <summary>Of <see cref="RenderStages.Extract"/>: fills <see cref="ExtractedLights"/>.</summary>
	public static readonly SystemSet Extracted = new("extract:lights");

	/// <summary>Gives each light what it needs, and brings the lights of the game to <see cref="LightUniforms"/> and <see cref="ShadowMaps"/>.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<PointLight, Transform>(() => new Transform());
		app.RequireComponent<PointLight, Visibility>();
		app.RequireComponent<SpotLight, Transform>(() => new Transform());
		app.RequireComponent<SpotLight, Visibility>();
		app.RequireComponent<DirectionalLight, Transform>(() => new Transform());
		app.RequireComponent<DirectionalLight, Visibility>();
		app.RequireComponent<DirectionalLight, CascadeShadowConfig>(() => new CascadeShadowConfig());
		app.RequireComponent<Camera3d, ShadowFilteringMethod>();
		app.RequireComponent<Camera3d, ClusterConfig>(() => new ClusterConfig());
		if (!app.HasResource<GlobalAmbientLight>())
			app.AddResource(new GlobalAmbientLight());
		if (!app.HasResource<DirectionalLightShadowMap>())
			app.AddResource(new DirectionalLightShadowMap());
		if (!app.HasResource<PointLightShadowMap>())
			app.AddResource(new PointLightShadowMap());

		var render = app.GetResource<RenderApp>();
		render.App.AddResource(new ExtractedLights());
		render.App.AddResource(new LightChoices(render.Device));
		render.Own(new ShadowMaps(render));
		render.Own(new LightUniforms(render));
		app.AddSystem((
			Query<View<PointLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> points,
			Query<View<SpotLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> spots,
			Query<View<DirectionalLight, GlobalTransform, InheritedVisibility, RenderLayers, CascadeShadowConfig>, Filter<Optional<RenderLayers>, Optional<CascadeShadowConfig>>> directional,
			Query<View<AmbientLight>> ambient, Res<GlobalAmbientLight> global, Query<View<DistanceFog>> fogs,
			Query<View<ShadowFilteringMethod>> filters, Query<View<ClusterConfig>> clusters, Query<View<ScreenSpaceTransmission>> transmissions, Query<Empty, With<VolumetricLight>> volumetric, Res<DirectionalLightShadowMap> shadowMap, Res<PointLightShadowMap> pointShadowMap,
			RenderRes<ExtractedLights> extracted) => extracted.Value.Extract(points, spots, directional, ambient, global.Value, fogs, filters, clusters, transmissions, volumetric, shadowMap.Value, pointShadowMap.Value))
			.InStage(RenderStages.Extract).InSet(Extracted).Build();
		render.App.AddSystem((Res<ExtractedLights> lights, Res<ExtractedViews> views, Res<ExtraViews> extra, Res<LightChoices> choices, Res<ShadowMaps> maps) =>
			{
				choices.Value.Choose(lights.Value, views.Value.Views);
				maps.Value.Place(lights.Value, choices.Value, views.Value.Views, extra.Value.Views);
			})
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Build();
		render.App.AddSystem((Res<ExtractedLights> lights, Res<ExtractedViews> views, Res<LightChoices> choices, Res<LightUniforms> uniforms, Res<Prepasses> prepasses)
				=> uniforms.Value.Upload(lights.Value, choices.Value, views.Value.Views, prepasses.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Upload).Build();

		render.App.AddSystem((Res<LightUniforms> uniforms, Res<ExtractedViews> views, Res<RenderPhases> phases, Res<CameraTextures> textures)
				=> uniforms.Value.BindBehind(views.Value.Views, phases.Value, textures.Value))
			.InStage(RenderSteps.Prepare).Build();

		render.App.AddStage(PbrSteps.Shadows).After(RenderSteps.Prepare);
		render.App.AddSystem((Res<ShadowMaps> maps, Res<ExtractedViews> views, Res<ExtraViews> extra, Res<ViewUniforms> uniforms, Res<RenderPhases> phases, Res<PassState> state)
				=> maps.Value.Draw(-1, views.Value, extra.Value, uniforms.Value, phases.Value, state.Value))
			.InStage(PbrSteps.Shadows).After(CullingSets.Cull).Build();
		render.App.AddSystem((Res<CurrentView> current, Res<ShadowMaps> maps, Res<ExtractedViews> views, Res<ExtraViews> extra, Res<ViewUniforms> uniforms, Res<RenderPhases> phases, Res<PassState> state)
				=> maps.Value.Draw(current.Value.Index, views.Value, extra.Value, uniforms.Value, phases.Value, state.Value))
			.InStage(RenderSteps.Core3d).InSet(Core3dSets.Shadows).Build();
	}
}
