using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Resource of the render app: the colours of <see cref="Tonemapping.TonyMcMapface"/>, for <c>tinyecs_tone_mapping</c>. They go to the GPU when the first
/// camera wants them, and stay there.
/// </summary>
internal sealed class ToneTable : IDisposable
{
	/// <summary>Red, green and blue each have as many steps.</summary>
	private const int Side = 48;

	private readonly RenderDevice _device;
	private TextureId _texture;
	private bool _isAsked, _isRefused;

	public ToneTable(RenderDevice device)
	{
		_device = device;
		Sampler = device.CreateSampler("tone sampler", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false));
		TryCreate("no tone table", 1, 1); // black, as nothing is written
	}

	/// <summary>The slices of blue beside each other, red to the right and green down in each. One black pixel until a camera wants the table.</summary>
	public TextureViewId View { get; private set; }

	public SamplerId Sampler { get; private set; }

	/// <summary>One more for each <see cref="View"/>.</summary>
	public uint Version { get; private set; }

	/// <summary>Has the table ready when a camera of the frame applies it. Comes before all that binds <see cref="View"/>.</summary>
	public void Prepare(ReadOnlySpan<ExtractedView> views)
	{
		if (_isAsked)
			return;
		foreach (ref readonly var view in views)
			_isAsked |= view.Tonemapping == Tonemapping.TonyMcMapface && (view.Is3d || view.IsHdr);
		if (!_isAsked)
			return;
		_isRefused = !TryCreate("tone table", Side * Side, Side);
		if (_isRefused)
			return;

		using var file = Open();
		var colors = Decode(file);
		var pixels = new Half[colors.Length * 4];
		for (var i = 0; i < colors.Length; i++)
		{
			var (red, green, blue) = (i % Side, i / Side % Side, i / (Side * Side));
			var pixel = pixels.AsSpan((green * Side * Side + blue * Side + red) * 4);
			(pixel[0], pixel[1], pixel[2]) = ((Half)colors[i].X, (Half)colors[i].Y, (Half)colors[i].Z);
		}
		_device.WriteTexture(_texture, 0, 0, Side * Side, Side, MemoryMarshal.AsBytes<Half>(pixels), Side * Side * 4 * sizeof(short));
	}

	/// <summary>The number of a curve in the shader: another one stands in for a table that the GPU refused.</summary>
	public uint CurveOf(Tonemapping wanted) => (uint)(wanted switch
	{
		Tonemapping.TonyMcMapface when _isRefused => Tonemapping.ReinhardLuminance,
		Tonemapping.Linear => Tonemapping.None,
		_ => wanted,
	});

	/// <summary>The file of the table.</summary>
	public static Stream Open() => typeof(ToneTable).Assembly.GetManifestResourceStream("tony_mc_mapface.dds")!;

	/// <summary>The colours of the table: red goes fastest, then green, then blue.</summary>
	/// <exception cref="InvalidDataException">It is another file, or a part of it is missing.</exception>
	public static Vector3[] Decode(Stream dds)
	{
		const int header = 148, sharedExponent = 67; // DXGI_FORMAT_R9G9B9E5_SHAREDEXP
		var file = new byte[header + Side * Side * Side * sizeof(uint)];
		var length = dds.ReadAtLeast(file, file.Length, throwOnEndOfStream: false);
		uint At(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));
		if (length < file.Length || !file.AsSpan().StartsWith("DDS "u8) || !file.AsSpan(84).StartsWith("DX10"u8)
			|| At(12) != Side || At(16) != Side || At(24) != Side || At(128) != sharedExponent)
			throw new InvalidDataException("This is not the table of the tone curve: a DDS file of 48x48x48 pixels in R9G9B9E5.");

		var colors = new Vector3[Side * Side * Side];
		for (var i = 0; i < colors.Length; i++)
		{
			var pixel = At(header + i * sizeof(uint));
			colors[i] = new Vector3(pixel & 511, pixel >> 9 & 511, pixel >> 18 & 511) * MathF.ScaleB(1, (int)(pixel >> 27) - 24);
		}
		return colors;
	}

	public void Dispose()
	{
		Release();
		_device.Release(Sampler);
		Sampler = default;
	}

	// What there was stays when the GPU refuses the new one, which it reports.
	private bool TryCreate(string label, int width, int height)
	{
		var texture = _device.CreateTexture(label, new(width, height, TextureFormat.Rgba16Float, TextureUsage.Sampled | TextureUsage.CopyTarget));
		var view = _device.CreateView(label, texture, new(TextureFormat.Rgba16Float));
		if (view.IsNull)
		{
			_device.Release(texture);
			return false;
		}
		Release();
		(_texture, View) = (texture, view);
		Version++;
		return true;
	}

	private void Release()
	{
		_device.Release(View);
		_device.Release(_texture);
		(View, _texture) = (default, default);
	}
}
