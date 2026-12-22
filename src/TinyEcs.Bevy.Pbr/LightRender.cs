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
		};
	}

	/// <summary>Not a number when the light is flat along it.</summary>
	public static Vector3 ForwardOf(in Matrix4x4 world) => -Vector3.Normalize(new(world.M31, world.M32, world.M33));

	public static bool IsFinite(Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

	private static Vector3 PerSteradian(Color color, float lumens) => color.ToLinear().AsVector3() * (lumens / (4 * MathF.PI));
}

internal struct ExtractedDirectionalLight
{
	public Vector3 ToLight;
	/// <summary>Linear, times its strength.</summary>
	public Vector3 Color;
	public RenderLayers Layers;
}

/// <summary>Resource of the render app: the lights of the frame that are not hidden.</summary>
internal sealed class ExtractedLights
{
	public readonly List<ExtractedLight> Lights = [];
	public readonly List<ExtractedDirectionalLight> Directional = [];
	/// <summary>Of the cameras that have their own.</summary>
	public readonly List<(ulong Camera, Vector3 Color)> Ambient = [];
	public Vector3 GlobalAmbient;

	public void Extract(
		Query<View<PointLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> points,
		Query<View<SpotLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> spots,
		Query<View<DirectionalLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> directional,
		Query<View<AmbientLight>> ambient, GlobalAmbientLight global)
	{
		Lights.Clear();
		foreach (var (light, at, shown, layers) in points)
		{
			if (shown.Ref.Value)
				Add(ExtractedLight.From(light.Ref, at.Ref.Value, layers.IsValid() ? layers.Ref : new()));
		}
		foreach (var (light, at, shown, layers) in spots)
		{
			if (shown.Ref.Value)
				Add(ExtractedLight.From(light.Ref, at.Ref.Value, layers.IsValid() ? layers.Ref : new()));
		}

		Directional.Clear();
		foreach (var (light, at, shown, layers) in directional)
		{
			ExtractedDirectionalLight sun = new()
			{
				ToLight = -ExtractedLight.ForwardOf(at.Ref.Value),
				Color = light.Ref.Color.ToLinear().AsVector3() * light.Ref.Illuminance,
				Layers = layers.IsValid() ? layers.Ref : new(),
			};
			if (shown.Ref.Value && ExtractedLight.IsFinite(sun.ToLight) && ExtractedLight.IsFinite(sun.Color))
				Directional.Add(sun);
		}

		Ambient.Clear();
		foreach (var (camera, light) in ambient)
			Ambient.Add((camera.Ref, AmbientColor(light.Ref.Color, light.Ref.Brightness)));
		GlobalAmbient = AmbientColor(global.Color, global.Brightness);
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

	private static Vector3 AmbientColor(Color color, float brightness)
	{
		var light = color.ToLinear().AsVector3() * brightness;
		return ExtractedLight.IsFinite(light) ? light : Vector3.Zero;
	}

	// One light that is no number would make all that it reaches black or white, and so would a radius below 0.
	private void Add(in ExtractedLight light)
	{
		if (light.Radius is >= 0 and < float.PositiveInfinity && ExtractedLight.IsFinite(light.Direction * light.ConeScale) && ExtractedLight.IsFinite(light.Color))
			Lights.Add(light);
	}
}

internal static class LightChoice
{
	/// <summary>Point and spot lights for one view, as many as the shader has room for.</summary>
	public const int Max = 64;

	/// <summary>Fills <paramref name="chosen"/> with the indices of the lights that reach into a view: at most <see cref="Max"/>, those nearest to it, the nearest first.</summary>
	/// <returns>Whether that is all of them.</returns>
	public static bool Choose(ReadOnlySpan<ExtractedLight> lights, in ExtractedView view, List<int> chosen)
	{
		chosen.Clear();
		var all = true;
		Span<float> distances = stackalloc float[Max];
		for (var i = 0; i < lights.Length; i++)
		{
			ref readonly var light = ref lights[i];
			if (!(light.Range > 0) || !light.Layers.Intersects(view.Layers) || !view.Frustum.Intersects(light.ReachCenter, light.Reach))
				continue;

			var distance = Vector3.DistanceSquared(light.Position, view.WorldPosition);
			var place = chosen.Count;
			while (place > 0 && distances[place - 1] > distance)
				place--;
			if (chosen.Count == Max)
			{
				all = false;
				if (place == Max)
					continue;
				chosen.RemoveAt(Max - 1);
			}
			distances[place..chosen.Count].CopyTo(distances[(place + 1)..]);
			distances[place] = distance;
			chosen.Insert(place, i);
		}
		return all;
	}
}

/// <summary>Resource of the render app: <c>@group(3)</c> of a 3D camera's pass, one place per view, as <see cref="ViewUniforms"/>.</summary>
internal sealed unsafe class LightUniforms : IDisposable
{
	private const int MaxDirectional = 4;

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
	}

	// DirectionalLight in the shader.
	[StructLayout(LayoutKind.Explicit, Size = 32)]
	private struct DirectionalUniform
	{
		[FieldOffset(0)] public Vector3 ToLight;
		[FieldOffset(16)] public Vector3 Color;
	}

	[InlineArray(LightChoice.Max)]
	private struct Points
	{
		private PointUniform _first;
	}

	[InlineArray(MaxDirectional)]
	private struct Directionals
	{
		private DirectionalUniform _first;
	}

	// Lights in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Explicit, Size = 17 * 256)]
	private struct Uniform
	{
		[FieldOffset(0)] public Vector3 Ambient;
		[FieldOffset(12)] public int DirectionalCount;
		[FieldOffset(16)] public int PointCount;
		[FieldOffset(32)] public Directionals Directional;
		[FieldOffset(160)] public Points Points;
	}

	private const int LightsSize = 160 + LightChoice.Max * 64;

	private readonly RenderDevice _device;
	private readonly GpuBuffer<Uniform> _uniforms = new("lights", BufferUsage.Uniform);
	private readonly List<int> _chosen = [];
	private BufferId _bound;
	private BindGroupId _group;
	// The cameras that were reported.
	private readonly HashSet<ulong> _tooManyPoints = [], _tooManyDirectional = [];

	public LightUniforms(RenderApp render)
	{
		_device = render.Device;
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (!render.IsDisposed)
			Layout = _device.CreateLayout("lights", [new(0, BindingKind.Uniform, ShaderStages.Fragment, LightsSize, HasOffset: true)]);
	}

	public BindGroupLayoutId Layout { get; private set; }

	/// <summary>Chooses the lights of each view, and copies them to the GPU.</summary>
	public void Upload(ExtractedLights lights, List<ExtractedView> views)
	{
		_uniforms.Clear();
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
			_uniforms.Add(view.Is3d ? Of(view, lights) : default);
		_uniforms.Upload(_device);

		if (_uniforms.Buffer == _bound)
			return;
		ReleaseGroup();
		if (_uniforms.Buffer.IsNull)
			return;
		_bound = _uniforms.Buffer;
		_group = _device.CreateBindGroup("lights", Layout, [new(0, _bound, size: LightsSize)]);
	}

	/// <summary>Sets <c>@group(3)</c> to the lights of a view. False when the GPU refused them, which was reported: nothing lit can be drawn.</summary>
	public bool TryBind(PassState pass, int view)
	{
		if (_group.IsNull)
			return false;
		pass.SetBindGroup(3, _group, (uint)(view * sizeof(Uniform)));
		return true;
	}

	public void Dispose()
	{
		ReleaseGroup();
		_uniforms.Dispose();
		_device.Release(Layout);
		Layout = default;
	}

	private Uniform Of(in ExtractedView view, ExtractedLights lights)
	{
		Uniform uniform = new() { Ambient = lights.AmbientOf(view.Camera) };
		foreach (ref readonly var light in CollectionsMarshal.AsSpan(lights.Directional))
		{
			if (!light.Layers.Intersects(view.Layers))
				continue;
			if (uniform.DirectionalCount == MaxDirectional)
			{
				if (_tooManyDirectional.Add(view.Camera))
					_device.Errors.Add("lights", $"Camera entity {view.Camera} has more than 4 directional lights: only 4 of them shine.");
				break;
			}
			uniform.Directional[uniform.DirectionalCount++] = new() { ToLight = light.ToLight, Color = light.Color };
		}

		var all = CollectionsMarshal.AsSpan(lights.Lights);
		if (!LightChoice.Choose(all, view, _chosen) && _tooManyPoints.Add(view.Camera))
			_device.Errors.Add("lights", $"Camera entity {view.Camera} has more than 64 point and spot lights that reach into its view: only the 64 nearest to it shine.");
		foreach (var index in _chosen)
		{
			ref readonly var light = ref all[index];
			uniform.Points[uniform.PointCount++] = new()
			{
				Position = light.Position,
				Radius = light.Radius,
				Color = light.Color,
				InverseSquareRange = 1 / (light.Range * light.Range),
				Direction = light.Direction,
				ConeScale = light.ConeScale,
				ConeOffset = light.ConeOffset,
			};
		}
		return uniform;
	}

	private void ReleaseGroup()
	{
		_device.Release(_group);
		_group = default;
		_bound = default;
	}
}

internal static class LightPlugin
{
	/// <summary>Gives each light what it needs, and brings the lights of the game to <see cref="LightUniforms"/>.</summary>
	public static void AddTo(App app)
	{
		app.RequireComponent<PointLight, Transform>(() => new Transform());
		app.RequireComponent<PointLight, Visibility>();
		app.RequireComponent<SpotLight, Transform>(() => new Transform());
		app.RequireComponent<SpotLight, Visibility>();
		app.RequireComponent<DirectionalLight, Transform>(() => new Transform());
		app.RequireComponent<DirectionalLight, Visibility>();
		if (!app.HasResource<GlobalAmbientLight>())
			app.AddResource(new GlobalAmbientLight());

		var render = app.GetResource<RenderApp>();
		render.App.AddResource(new ExtractedLights());
		render.Own(new LightUniforms(render));
		app.AddSystem((
			Query<View<PointLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> points,
			Query<View<SpotLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> spots,
			Query<View<DirectionalLight, GlobalTransform, InheritedVisibility, RenderLayers>, Optional<RenderLayers>> directional,
			Query<View<AmbientLight>> ambient, Res<GlobalAmbientLight> global,
			RenderRes<ExtractedLights> extracted) => extracted.Value.Extract(points, spots, directional, ambient, global.Value))
			.InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<ExtractedLights> lights, Res<ExtractedViews> views, Res<LightUniforms> uniforms) => uniforms.Value.Upload(lights.Value, views.Value.Views))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Upload).Build();
	}
}
