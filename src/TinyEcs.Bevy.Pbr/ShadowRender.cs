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
	/// <summary>Of the texture.</summary>
	public int Layer;
	/// <summary>As <see cref="ExtraView.Mirrored"/>.</summary>
	public bool Mirrored;
	/// <summary>Width of a pixel: in metres, or for a spot light per metre of distance.</summary>
	public float TexelSize;
}

/// <summary>The maps of one directional light for one camera: neighbours in <see cref="ShadowMaps.Views"/>.</summary>
internal readonly record struct ShadowCascades(int Camera, int Light, int First, int Count);

/// <summary>
/// Resource of the render app: the shadow maps of spot and directional lights, all in one texture with layers. The spot lights come first, then
/// four layers for each directional light. The cameras share the latter: each draws them anew before its own pass.
/// </summary>
internal sealed class ShadowMaps : IDisposable
{
	public const int MaxSpots = 8;

	// So that lights that come and go do not make the texture anew each time.
	private const int FramesUntilFreed = 60;

	private readonly RenderDevice _device;
	private readonly List<TextureViewId> _layers = [];
	private readonly List<ShadowCascades> _cascades = [];
	// By their index in ExtractedLights: the layer, or -1.
	private readonly List<int> _spotLayers = [];
	private TextureId _texture;
	// For how many frames fewer layers were needed than there are, and the most of these.
	private int _fewer, _most;
	// As many layers as this, or more, are not to be had in this size.
	private (int Size, int Layers) _refused;
	private int? _reportedSize;
	private bool _tooManySpots;

	public ShadowMaps(RenderApp render)
	{
		_device = render.Device;
		if (!render.IsDisposed)
			Sampler = _device.CreateSampler("shadow maps", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false, Compares: true));
	}

	/// <summary>All layers of the texture. While there is no shadow it is 1x1; none when the GPU refused even that.</summary>
	public TextureViewId Texture { get; private set; }

	/// <summary>Another number for each <see cref="Texture"/>.</summary>
	public int Version { get; private set; }

	public SamplerId Sampler { get; private set; }

	/// <summary>Width and height in pixels.</summary>
	public int Size { get; private set; }

	/// <summary>The maps of this frame.</summary>
	public readonly List<ShadowView> Views = [];

	/// <summary>The layer of a spot light, by its index in <see cref="ExtractedLights.Lights"/>, or -1. The view of the same number in <see cref="Views"/> is its.</summary>
	public int LayerOf(int light) => light < _spotLayers.Count ? _spotLayers[light] : -1;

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
		_spotLayers.Clear();
		if (lights.HasShadows && IsPossible(lights.ShadowMapSize))
		{
			PlaceSpots(lights, choices, views, extra);
			PlaceCascades(lights, choices, views, extra);
		}
		var layers = 0;
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(Views))
			layers = Math.Max(layers, view.Layer + 1);
		if (Reserve(lights.ShadowMapSize, layers))
			return;
		extra.RemoveRange(extra.Count - Views.Count, Views.Count);
		Views.Clear();
		_cascades.Clear();
		_spotLayers.Clear();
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
			var pass = _device.BeginPass("shadow pass", new(default, LoadOp.Clear, Depth: _layers[Views[i].Layer], KeepDepth: true));
			state.Begin(pass);
			uniforms.Bind(state, view);
			var renderPass = new RenderPass(state, TextureFormat.None, 1, clampsDepth: camera >= 0 && _device.CanClampDepth);
			phases.Draw(ref renderPass, view, _device.Errors);
			pass.End();
		}
	}

	public void Dispose()
	{
		Release();
		_device.Release(Sampler);
		Sampler = default;
	}

	private bool IsPossible(int size)
	{
		if (size > 0 && size <= _device.MaxTextureSize)
		{
			_reportedSize = null;
			return true;
		}
		if (_reportedSize != size)
			_device.Errors.Add("shadow maps", $"{nameof(DirectionalLightShadowMap)}.{nameof(DirectionalLightShadowMap.Size)} is {size}, not one from 1 to {_device.MaxTextureSize}: there are no shadows.");
		_reportedSize = size;
		return false;
	}

	// The nearest of those that shine in some view.
	private void PlaceSpots(ExtractedLights lights, LightChoices choices, List<ExtractedView> views, List<ExtraView> extra)
	{
		var all = CollectionsMarshal.AsSpan(lights.Lights);
		Span<(int Light, float Distance)> nearest = stackalloc (int, float)[MaxSpots + 1];
		var count = 0;
		for (var view = 0; view < views.Count; view++)
		{
			foreach (var light in choices.PointsOf(view))
			{
				if (!all[light].CastsShadows)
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
				if (count <= MaxSpots)
					continue;
				count = MaxSpots;
				if (!_tooManySpots)
					_device.Errors.Add("lights", $"More than {MaxSpots} spot lights in view have shadow maps: only the {MaxSpots} nearest to a camera cast shadows.");
				_tooManySpots = true;
			}
		}

		CollectionsMarshal.SetCount(_spotLayers, all.Length);
		CollectionsMarshal.AsSpan(_spotLayers).Fill(-1);
		for (var layer = 0; layer < count; layer++)
		{
			ref readonly var light = ref all[nearest[layer].Light];
			_spotLayers[nearest[layer].Light] = layer;
			var (x, y) = Cascade.AxesOf(-light.Direction);
			var turned = Cascade.LookingFrom(x, y, -light.Direction, Vector3.Zero);
			var (worldFromView, viewFromWorld) = (turned with { Translation = light.Position }, Matrix4x4.CreateTranslation(-light.Position) * Matrix4x4.Transpose(turned));
			var tan = MathF.Tan(light.OuterAngle);
			// Depth 1 at the near plane, and 0 infinitely far away.
			var clipFromWorld = viewFromWorld * new Matrix4x4(1 / tan, 0, 0, 0, 0, 1 / tan, 0, 0, 0, 0, 0, -1, 0, 0, light.ShadowMapNearZ, 0);
			Add(new()
			{
				ClipFromWorld = clipFromWorld,
				Frustum = Frustum.From(clipFromWorld, worldFromView, light.Range),
				Layers = light.Layers,
				Camera = -1,
				Layer = layer,
				TexelSize = 2 * tan / lights.ShadowMapSize,
			}, viewFromWorld, light.Position, extra);
		}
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

	private void Add(ShadowView view, in Matrix4x4 viewFromWorld, Vector3 position, List<ExtraView> extra)
	{
		ExtraView seen = new() { ClipFromWorld = view.ClipFromWorld, ViewFromWorld = viewFromWorld, WorldPosition = position };
		view.Mirrored = seen.Mirrored;
		extra.Add(seen);
		Views.Add(view);
	}

	// Has the texture ready. False when it has no layers to draw into: none is needed, or the GPU refused them, which was reported.
	private bool Reserve(int size, int layers)
	{
		if (layers > 0 && size != _refused.Size)
			_refused = (size, int.MaxValue);
		if (layers >= _refused.Layers)
			layers = 0;
		_fewer = layers < _layers.Count ? _fewer + 1 : 0;
		_most = _fewer > 1 ? Math.Max(_most, layers) : layers;
		// The first time there is nothing to bind yet.
		if (Version > 0 && _fewer < FramesUntilFreed && layers <= _layers.Count && (layers == 0 || size == Size))
			return layers > 0;

		_fewer = 0;
		if (_most > 0)
		{
			// Without a light that casts, the size may be any.
			size = layers > 0 ? size : Size;
			if (Create("shadow maps", size, _most))
				return layers > 0;
			_refused = (size, _most);
		}
		Create("no shadow maps", 1, 0);
		return false;
	}

	// Without layers it is something to bind.
	private bool Create(string label, int size, int layers)
	{
		Release();
		_texture = _device.CreateTexture(label, new(size, size, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled, Layers: Math.Max(layers, 1)));
		Texture = _device.CreateView(label, _texture, new(TextureFormat.Depth32Float, Kind: ViewKind.Array));
		var isGood = Texture.IsNotNull;
		for (var i = 0; i < layers && isGood; i++)
		{
			_layers.Add(_device.CreateView("shadow map", _texture, new(TextureFormat.Depth32Float, Level: 0, Layer: i)));
			isGood = _layers[i].IsNotNull;
		}
		if (isGood)
			Size = size;
		else
			Release();
		return isGood;
	}

	private void Release()
	{
		Version++;
		foreach (var layer in _layers)
			_device.Release(layer);
		_layers.Clear();
		_device.Release(Texture);
		_device.Release(_texture);
		(Texture, _texture, Size) = (default, default, 0);
	}
}
