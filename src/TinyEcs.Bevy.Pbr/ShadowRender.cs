using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>The steps that 3D adds to those of <see cref="RenderSteps"/>.</summary>
internal static class PbrSteps
{
	/// <summary>Draws the shadow maps that serve all cameras. After <see cref="RenderSteps.Prepare"/>.</summary>
	public static readonly Stage Shadows = Stage.Custom("Shadows");
}

/// <summary>One shadow map to draw. The view of the same place in <see cref="ExtraViews"/> goes with it.</summary>
internal struct ShadowView
{
	public Matrix4x4 ClipFromWorld;
	/// <summary>Where casters are looked for.</summary>
	public Frustum Frustum;
	/// <summary>Of the light.</summary>
	public RenderLayers Layers;
	/// <summary>The view that it is for, by its index in <see cref="ExtractedViews"/>; -1 for all.</summary>
	public int Camera;
	/// <summary>Of the texture: of <see cref="ShadowMaps.Cubes"/> for a point light, else of <see cref="ShadowMaps.Flat"/>.</summary>
	public int Layer;
	/// <summary>Whether it is one of the six of a point light, which are neighbours.</summary>
	public bool IsOfCube;
	/// <summary>Of a point light: where it is, and how far it reaches.</summary>
	public Vector3 Position;
	public float Range;
	/// <summary>As <see cref="ExtraView.Mirrored"/>.</summary>
	public bool Mirrored;
	/// <summary>Width of a pixel: in metres, or for a spot light per metre of distance.</summary>
	public float TexelSize;
}

/// <summary>The maps of one directional light for one camera: neighbours in <see cref="ShadowMaps.Views"/>.</summary>
internal readonly record struct ShadowCascades(int Camera, int Light, int First, int Count);

/// <summary>
/// Resource of the render app: the shadow maps. Those of spot and directional lights are the layers of one texture: the spot lights come first, then
/// four layers for each directional light. The cameras share the latter: each draws them anew before its own pass. Those of point lights are another texture.
/// </summary>
internal sealed class ShadowMaps : IDisposable
{
	/// <summary>Of spot lights, and as many point lights.</summary>
	public const int Max = 8;

	/// <summary>Maps of a point light.</summary>
	public const int Sides = 6;

	private static readonly (Vector3 Ahead, Vector3 Up)[] s_sides =
	[
		// CUBE_MAP_FACES of Bevy: +X, -X, +Y, -Y, +Z, -Z of a cube, whose z goes the other way than that of the world.
		(Vector3.UnitX, Vector3.UnitY), (-Vector3.UnitX, Vector3.UnitY), (Vector3.UnitY, Vector3.UnitZ),
		(-Vector3.UnitY, -Vector3.UnitZ), (-Vector3.UnitZ, Vector3.UnitY), (Vector3.UnitZ, Vector3.UnitY),
	];

	private readonly RenderDevice _device;
	private readonly List<ShadowCascades> _cascades = [];
	// By their index in ExtractedLights.Lights: the layer or the cube, or -1.
	private readonly List<int> _places = [];
	private bool _tooManySpots, _tooManyPoints, _reportedCubes;

	public ShadowMaps(RenderApp render)
	{
		_device = render.Device;
		Flat = new(_device, "shadow map", ViewKind.Array);
		if (_device.CanReadCubeArrays)
			Cubes = new(_device, "point shadow map", ViewKind.CubeArray);
		if (!render.IsDisposed)
			Sampler = _device.CreateSampler("shadow maps", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false, Compares: true));
	}

	/// <summary>Of spot and directional lights.</summary>
	public ShadowTexture Flat { get; }

	/// <summary>Of point lights; null on a GPU that cannot read it.</summary>
	public ShadowTexture? Cubes { get; }

	public SamplerId Sampler { get; private set; }

	/// <summary>The maps of this frame: of spot lights, then of directional ones, then of point lights.</summary>
	public readonly List<ShadowView> Views = [];

	/// <summary>
	/// For a light by its index in <see cref="ExtractedLights.Lights"/>: the cube of a point light, or the layer of a spot light, whose view is the one of the same
	/// number in <see cref="Views"/>. Without a map -1.
	/// </summary>
	public int PlaceOf(int light) => _places[light];

	/// <summary>The maps of a directional light for a camera; none has a <see cref="ShadowCascades.Count"/> of 0.</summary>
	public ShadowCascades CascadesOf(int camera, int light)
	{
		foreach (var cascades in _cascades)
		{
			if (cascades.Camera == camera && cascades.Light == light)
				return cascades;
		}
		return default;
	}

	/// <summary>Decides which maps the frame needs, and adds their views.</summary>
	public void Place(ExtractedLights lights, LightChoices choices, List<ExtractedView> views, List<ExtraView> extra)
	{
		Views.Clear();
		_cascades.Clear();
		CollectionsMarshal.SetCount(_places, lights.Lights.Count);
		CollectionsMarshal.AsSpan(_places).Fill(-1);

		if (lights.HasFlatShadows && Flat.IsPossible(lights.ShadowMapSize, nameof(DirectionalLightShadowMap), "directional and spot"))
		{
			PlaceSpots(lights, choices, views, extra);
			PlaceCascades(lights, choices, views, extra);
		}
		var layers = 0;
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(Views))
			layers = Math.Max(layers, view.Layer + 1);
		if (!Flat.Reserve(lights.ShadowMapSize, layers))
		{
			extra.RemoveRange(extra.Count - Views.Count, Views.Count);
			Views.Clear();
			_cascades.Clear();
			CollectionsMarshal.AsSpan(_places).Fill(-1);
		}

		if (Cubes is not null)
		{
			PlacePoints(Cubes, lights, choices, views, extra);
		}
		else if (lights.HasPointShadows && !_reportedCubes)
		{
			_reportedCubes = true;
			_device.Errors.Add("lights", "This GPU has no cube array textures: point lights cast no shadows.");
		}
	}

	/// <summary>Draws the maps for one view, or with -1 those for all. Each is cleared first, also when nothing casts.</summary>
	public void Draw(int camera, ExtractedViews views, ExtraViews extra, ViewUniforms uniforms, RenderPhases phases, PassState state)
	{
		// The GPU refused the uniforms.
		if (extra.Views.Count == 0)
			return;
		for (var i = 0; i < Views.Count; i++)
		{
			if (Views[i].Camera != camera)
				continue;
			var view = views.Views.Count + i;
			var texture = Views[i].IsOfCube ? Cubes! : Flat;
			var pass = _device.BeginPass("shadow pass", new(default, LoadOp.Clear, Depth: texture[Views[i].Layer], KeepDepth: true));
			state.Begin(pass);
			uniforms.Bind(state, view);
			var renderPass = new RenderPass(state, TextureFormat.None, 1, clampsDepth: camera >= 0 && _device.CanClampDepth);
			phases.Draw(ref renderPass, view, _device.Errors);
			pass.End();
		}
	}

	public void Dispose()
	{
		Flat.Dispose();
		Cubes?.Dispose();
		_device.Release(Sampler);
		Sampler = default;
	}

	private void PlaceSpots(ExtractedLights lights, LightChoices choices, List<ExtractedView> views, List<ExtraView> extra)
	{
		Span<int> nearest = stackalloc int[Max];
		var count = Nearest(nearest, isPoint: false, ref _tooManySpots, lights, choices, views);
		for (var layer = 0; layer < count; layer++)
		{
			ref readonly var light = ref CollectionsMarshal.AsSpan(lights.Lights)[nearest[layer]];
			_places[nearest[layer]] = layer;
			var (x, y) = Cascade.AxesOf(-light.Direction);
			var tan = MathF.Tan(light.OuterAngle);
			Add(light, Cascade.LookingFrom(x, y, -light.Direction, light.Position), tan, new() { Layer = layer, TexelSize = 2 * tan / lights.ShadowMapSize }, extra);
		}
	}

	private void PlacePoints(ShadowTexture cubes, ExtractedLights lights, LightChoices choices, List<ExtractedView> views, List<ExtraView> extra)
	{
		Span<int> nearest = stackalloc int[Max];
		var count = lights.HasPointShadows && cubes.IsPossible(lights.PointShadowMapSize, nameof(PointLightShadowMap), "point")
			? Nearest(nearest, isPoint: true, ref _tooManyPoints, lights, choices, views) : 0;
		if (!cubes.Reserve(lights.PointShadowMapSize, count * Sides))
			return;
		for (var cube = 0; cube < count; cube++)
		{
			ref readonly var light = ref CollectionsMarshal.AsSpan(lights.Lights)[nearest[cube]];
			_places[nearest[cube]] = cube;
			for (var side = 0; side < Sides; side++)
			{
				var (ahead, up) = s_sides[side];
				Add(light, Cascade.LookingFrom(Vector3.Cross(ahead, up), up, -ahead, light.Position), 1, new() { Layer = cube * Sides + side, IsOfCube = true, Position = light.Position, Range = light.Range }, extra);
			}
		}
	}

	// Of the lights of one kind that cast shadows and shine in some view, those nearest to a camera, the nearest first.
	private int Nearest(Span<int> chosen, bool isPoint, ref bool tooMany, ExtractedLights lights, LightChoices choices, List<ExtractedView> views)
	{
		var all = CollectionsMarshal.AsSpan(lights.Lights);
		Span<(int Light, float Distance)> nearest = stackalloc (int, float)[Max + 1];
		var count = 0;
		for (var view = 0; view < views.Count; view++)
		{
			foreach (var light in choices.PointsOf(view))
			{
				if (!all[light].CastsShadows || all[light].IsPoint != isPoint)
					continue;
				var distance = Vector3.DistanceSquared(all[light].Position, views[view].WorldPosition);
				var place = 0;
				while (place < count && nearest[place].Light != light)
					place++;
				if (place < count && nearest[place].Distance <= distance)
					continue;
				if (place == count)
					count++;
				for (; place > 0 && nearest[place - 1].Distance > distance; place--)
					nearest[place] = nearest[place - 1];
				nearest[place] = (light, distance);
				if (count <= Max)
					continue;
				count = Max;
				if (!tooMany)
					_device.Errors.Add("lights", $"More than {Max} {(isPoint ? "point" : "spot")} lights in view have shadow maps: only the {Max} nearest to a camera cast shadows.");
				tooMany = true;
			}
		}
		for (var i = 0; i < count; i++)
			chosen[i] = nearest[i].Light;
		return count;
	}

	private void PlaceCascades(ExtractedLights lights, LightChoices choices, List<ExtractedView> views, List<ExtraView> extra)
	{
		var firstLayer = Views.Count;
		var all = CollectionsMarshal.AsSpan(lights.Directional);
		for (var view = 0; view < views.Count; view++)
		{
			var layer = firstLayer;
			foreach (var index in choices.DirectionalOf(view))
			{
				ref readonly var light = ref all[index];
				if (!light.CastsShadows)
					continue;
				var (first, count) = (Views.Count, Math.Min(light.Cascades.Bounds.Length, Cascade.Max));
				for (var i = 0; i < count; i++)
				{
					var cascade = Cascade.Of(CollectionsMarshal.AsSpan(views)[view], light.ToLight, light.Cascades, i, lights.ShadowMapSize, _device.CanClampDepth);
					if (!cascade.IsUsable)
						break;
					Add(new()
					{
						ClipFromWorld = cascade.ClipFromWorld,
						// What is nearer to the light than the box casts a shadow into it too.
						Frustum = Frustum.From(cascade.ClipFromWorld, cascade.WorldFromView, cascade.Depth, hasNear: false),
						Layers = light.Layers,
						Camera = view,
						Layer = layer + i,
						TexelSize = cascade.TexelSize,
					}, cascade.ViewFromWorld, cascade.WorldFromView.Translation, extra);
				}
				if (Views.Count == first)
					continue;
				_cascades.Add(new(view, index, first, Views.Count - first));
				layer += Cascade.Max;
			}
		}
	}

	// Of a point or spot light, that all cameras share. `tan` is of the angle from its middle to its sides.
	private void Add(in ExtractedLight light, in Matrix4x4 worldFromView, float tan, ShadowView view, List<ExtraView> extra)
	{
		var viewFromWorld = Matrix4x4.CreateTranslation(-light.Position) * Matrix4x4.Transpose(worldFromView with { Translation = Vector3.Zero });
		// Depth 1 at the near plane, and 0 infinitely far away.
		view.ClipFromWorld = viewFromWorld * new Matrix4x4(1 / tan, 0, 0, 0, 0, 1 / tan, 0, 0, 0, 0, 0, -1, 0, 0, light.ShadowMapNearZ, 0);
		view.Frustum = Frustum.From(view.ClipFromWorld, worldFromView, light.Range);
		view.Layers = light.Layers;
		view.Camera = -1;
		Add(view, viewFromWorld, light.Position, extra);
	}

	private void Add(ShadowView view, in Matrix4x4 viewFromWorld, Vector3 position, List<ExtraView> extra)
	{
		ExtraView seen = new() { ClipFromWorld = view.ClipFromWorld, ViewFromWorld = viewFromWorld, WorldPosition = position };
		view.Mirrored = seen.Mirrored;
		extra.Add(seen);
		Views.Add(view);
	}
}
