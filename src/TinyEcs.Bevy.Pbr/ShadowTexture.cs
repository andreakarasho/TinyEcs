using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>A depth texture with a layer for each shadow map of a frame, as many as are needed. While none is, it is 1x1.</summary>
/// <param name="device">Makes it.</param>
/// <param name="name">Names one map in errors.</param>
/// <param name="kind"><see cref="ViewKind.Array"/> or <see cref="ViewKind.CubeArray"/>, which has six maps for each cube.</param>
internal sealed class ShadowTexture(RenderDevice device, string name, ViewKind kind) : IDisposable
{
	// So that lights that come and go do not make the texture anew each time.
	private const int FramesUntilFreed = 60;

	private readonly List<TextureViewId> _layers = [];
	private TextureId _texture;
	// For how many frames fewer layers were needed than there are, or there is no texture at all, and the most of these.
	private int _fewer, _most;
	// For how many frames in a row none was wanted.
	private int _unwanted;
	// As many layers as this, or more, are not to be had in this size.
	private (int Size, int Layers) _refused;
	private int? _reportedSize;

	/// <summary>All layers of it. None when the GPU refused even one of 1x1.</summary>
	public TextureViewId All { get; private set; }

	/// <summary>One more for each <see cref="All"/>.</summary>
	public int Version { get; private set; }

	/// <summary>Width and height in pixels.</summary>
	public int Size { get; private set; }

	/// <summary>One layer, to draw into.</summary>
	public TextureViewId this[int layer] => _layers[layer];

	/// <summary>Whether the GPU can have maps of that size. If not, that is reported, once.</summary>
	/// <param name="size">In pixels.</param>
	/// <param name="setting">The resource that says so.</param>
	/// <param name="lights">Which ones are without shadows then.</param>
	public bool IsPossible(int size, string setting, string lights)
	{
		if (size > 0 && size <= device.MaxTextureSize)
		{
			_reportedSize = null;
			return true;
		}
		if (_reportedSize != size)
			device.Errors.Add("shadow maps", $"{setting}.Size is {size}, not one from 1 to {device.MaxTextureSize}: {lights} lights cast no shadows.");
		_reportedSize = size;
		return false;
	}

	/// <summary>Has it ready for a frame. False when it has no layers to draw into: none is needed, or the GPU refused them, which was reported.</summary>
	public bool Reserve(int size, int layers)
	{
		_unwanted = layers == 0 ? _unwanted + 1 : 0;
		// By now there may be room for them.
		if (_unwanted == FramesUntilFreed)
			_refused = default;
		if (layers > 0 && size != _refused.Size)
			_refused = (size, int.MaxValue);
		if (layers >= _refused.Layers)
			layers = 0;
		_fewer = layers < _layers.Count || All.IsNull ? _fewer + 1 : 0;
		_most = _fewer > 1 ? Math.Max(_most, layers) : layers;
		// Although some may have been needed shortly before that.
		if (_unwanted == FramesUntilFreed && _layers.Count > 0)
			(_fewer, _most) = (FramesUntilFreed, 0);
		// The first time there is nothing to bind yet.
		if (Version > 0 && _fewer < FramesUntilFreed && layers <= _layers.Count && (layers == 0 || size == Size))
			return layers > 0;

		_fewer = 0;
		if (_most > 0)
		{
			// Without a light that casts, the size may be any.
			size = layers > 0 ? size : Size;
			if (Create($"{name}s", size, _most))
				return layers > 0;
			_refused = (size, _most);
		}
		Create($"no {name}s", 1, 0);
		return false;
	}

	public void Dispose() => Release();

	// Without layers it is something to bind.
	private bool Create(string label, int size, int layers)
	{
		Release();
		_texture = device.CreateTexture(label, new(size, size, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled, Layers: Math.Max(layers, kind == ViewKind.CubeArray ? 6 : 1)));
		All = device.CreateView(label, _texture, new(TextureFormat.Depth32Float, Kind: kind));
		var isGood = All.IsNotNull;
		for (var i = 0; i < layers && isGood; i++)
		{
			_layers.Add(device.CreateView(name, _texture, new(TextureFormat.Depth32Float, Level: 0, Layer: i)));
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
			device.Release(layer);
		_layers.Clear();
		device.Release(All);
		device.Release(_texture);
		(All, _texture, Size) = (default, default, 0);
	}
}
