using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The materials of a file, and the pictures that they show, decoded.</summary>
internal sealed class GltfMaterials
{
	/// <summary>What makes one <see cref="Image"/> of a picture of the file.</summary>
	private readonly record struct Use(int Picture, ImageFormat Format, ImageFilter Filter, ImageAddressMode U, ImageAddressMode V);

	private readonly GltfFile _file;
	/// <summary>Null for what is left out.</summary>
	private readonly Dictionary<Use, Image?> _images = [];
	private readonly Dictionary<Use, Handle<Image>> _handles = [];
	/// <summary>Two pictures may have the same bytes, which are decoded once; null when they cannot be.</summary>
	private readonly Dictionary<ReadOnlyMemory<byte>, Image?> _decoded = [];
	private readonly HashSet<int> _leftOut = [];
	/// <summary>What the textures are called as parts of the file. One that is a colour and data too is two images, and the second has its format in the label.</summary>
	private readonly Dictionary<string, Use> _labels = [];

	/// <param name="file">The file, which gets the warnings.</param>
	/// <param name="room">The bytes that the pictures may take, which are taken off. What finds no room is left out.</param>
	public GltfMaterials(GltfFile file, ref long room)
	{
		_file = file;
		for (var i = 0; i < file.Materials.Count; i++)
		{
			var material = file.Materials[i];
			var moved = UvTransformOf(material.BaseColorTexture);
			Prepare("pbrMetallicRoughness.baseColorTexture", material.BaseColorTexture, ImageFormat.Rgba8UnormSrgb, ref room);
			Prepare("pbrMetallicRoughness.metallicRoughnessTexture", material.MetallicRoughnessTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("emissiveTexture", material.EmissiveTexture, ImageFormat.Rgba8UnormSrgb, ref room);
			Prepare("normalTexture", material.NormalTexture, ImageFormat.Rgba8Unorm, ref room);
			if (material.NormalTexture is not null && material.NormalScale != 1)
				file.Warnings.Add(FormattableString.Invariant($"materials[{i}].normalTexture: its scale {material.NormalScale} is not used, only 1"));
			Prepare("occlusionTexture", material.OcclusionTexture, ImageFormat.Rgba8Unorm, ref room);
			if (material.OcclusionTexture is not null && material.OcclusionStrength != 1)
				file.Warnings.Add(FormattableString.Invariant($"materials[{i}].occlusionTexture: its strength {material.OcclusionStrength} is not used, only 1"));
			Prepare("extensions.KHR_materials_clearcoat.clearcoatTexture", material.ClearcoatTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_clearcoat.clearcoatRoughnessTexture", material.ClearcoatRoughnessTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_clearcoat.clearcoatNormalTexture", material.ClearcoatNormalTexture, ImageFormat.Rgba8Unorm, ref room);
			if (material.ClearcoatNormalTexture is not null && material.ClearcoatNormalScale != 1)
				file.Warnings.Add(FormattableString.Invariant($"materials[{i}].extensions.KHR_materials_clearcoat.clearcoatNormalTexture: its scale {material.ClearcoatNormalScale} is not used, only 1"));
			Prepare("extensions.KHR_materials_anisotropy.anisotropyTexture", material.AnisotropyTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_transmission.transmissionTexture", material.TransmissionTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_diffuse_transmission.diffuseTransmissionTexture", material.DiffuseTransmissionTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_volume.thicknessTexture", material.ThicknessTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_specular.specularTexture", material.SpecularTexture, ImageFormat.Rgba8Unorm, ref room);
			Prepare("extensions.KHR_materials_specular.specularColorTexture", material.SpecularColorTexture, ImageFormat.Rgba8UnormSrgb, ref room);

			void Prepare(string name, TextureSlot? slot, ImageFormat format, ref long room)
			{
				if (slot is null)
					return;
				if (UvTransformOf(slot) != moved)
					file.Warnings.Add($"materials[{i}].{name}: is shown with the KHR_texture_transform of the base colour, as only that is used");
				if (UseOf(slot, format) is not { } use)
					return;
				if (!_images.ContainsKey(use))
					_images[use] = Make(use, ref room);
				var label = GltfAssetLabel.Texture(slot.Texture).ToString();
				if (!_labels.TryAdd(label, use) && _labels[label] != use)
					_labels.TryAdd($"{label}/{format}", use);
			}
		}
	}

	/// <summary>Adds the images; before <see cref="AddMaterials"/>.</summary>
	public List<GltfImage> AddImages(Assets<Image> images, LoadContext? context)
	{
		List<GltfImage> result = [];
		foreach (var (label, use) in _labels)
		{
			if (_images[use] is not { } image)
				continue;
			if (_handles.ContainsKey(use))
			{
				context?.AddLabeledAsset(label, image);
				continue;
			}
			_handles[use] = images.Add(context, label, image);
			result.Add(new(_file.Images[use.Picture].Name, _handles[use]));
		}
		return result;
	}

	/// <summary>Adds the materials, and the default one of the format after them if <paramref name="withDefault"/>.</summary>
	public List<GltfMaterial> AddMaterials(Assets<StandardMaterial> materials, bool withDefault, LoadContext? context)
	{
		List<GltfMaterial> result = [];
		foreach (var material in _file.Materials)
			result.Add(new(material.Name, materials.Add(context, GltfAssetLabel.Material(result.Count).ToString(), Convert(material))));
		if (withDefault)
			result.Add(new(null, materials.Add(context, GltfAssetLabel.DefaultMaterial.ToString(), Convert(new()))));
		return result;
	}

	private StandardMaterial Convert(MaterialData from)
	{
		var material = ConvertUsual(from) with
		{
			Clearcoat = from.Clearcoat,
			ClearcoatTexture = HandleOf(from.ClearcoatTexture, ImageFormat.Rgba8Unorm),
			ClearcoatPerceptualRoughness = from.ClearcoatRoughness,
			ClearcoatRoughnessTexture = HandleOf(from.ClearcoatRoughnessTexture, ImageFormat.Rgba8Unorm),
			ClearcoatNormalTexture = HandleOf(from.ClearcoatNormalTexture, ImageFormat.Rgba8Unorm),
			AnisotropyStrength = from.AnisotropyStrength,
			AnisotropyRotation = from.AnisotropyRotation,
			AnisotropyTexture = HandleOf(from.AnisotropyTexture, ImageFormat.Rgba8Unorm),
			SpecularTransmission = from.Transmission,
			SpecularTransmissionTexture = HandleOf(from.TransmissionTexture, ImageFormat.Rgba8Unorm),
			DiffuseTransmission = from.DiffuseTransmission,
			DiffuseTransmissionTexture = HandleOf(from.DiffuseTransmissionTexture, ImageFormat.Rgba8Unorm),
			Thickness = from.Thickness,
			ThicknessTexture = HandleOf(from.ThicknessTexture, ImageFormat.Rgba8Unorm),
			AttenuationDistance = from.AttenuationDistance,
			AttenuationColor = FromLinear(new(from.AttenuationColor, 1)),
			Ior = from.Ior,
			SpecularTexture = HandleOf(from.SpecularTexture, ImageFormat.Rgba8Unorm),
			SpecularTintTexture = HandleOf(from.SpecularColorTexture, ImageFormat.Rgba8UnormSrgb),
		};
		if ((from.Ior, from.Specular, from.SpecularColor) != (1.5f, 1, Vector3.One))
			(material.Reflectance, material.SpecularTint) = ReflectanceOf(from);
		return material;
	}

	/// <summary>What reflects as much from the front as the format says. Bevy leaves the index of refraction out.</summary>
	private static (float Reflectance, Color Tint) ReflectanceOf(MaterialData from)
	{
		var ratio = (from.Ior - 1) / (from.Ior + 1);
		// The shader squares it, times 0.16.
		var reflectance = Vector3.SquareRoot(Vector3.Clamp(ratio * ratio * from.SpecularColor, Vector3.Zero, Vector3.One) * MathF.Max(from.Specular, 0) / 0.16f);
		var most = MathF.Max(reflectance.X, MathF.Max(reflectance.Y, reflectance.Z));
		return most > 0 ? (most, FromLinear(new(reflectance / most, 1))) : (0, Color.White);
	}

	private StandardMaterial ConvertUsual(MaterialData from) => new()
	{
		BaseColor = FromLinear(from.BaseColor),
		BaseColorTexture = HandleOf(from.BaseColorTexture, ImageFormat.Rgba8UnormSrgb),
		Metallic = from.Metallic,
		PerceptualRoughness = from.Roughness,
		MetallicRoughnessTexture = HandleOf(from.MetallicRoughnessTexture, ImageFormat.Rgba8Unorm),
		Emissive = from.Emissive * from.EmissiveStrength,
		EmissiveTexture = HandleOf(from.EmissiveTexture, ImageFormat.Rgba8UnormSrgb),
		NormalMapTexture = HandleOf(from.NormalTexture, ImageFormat.Rgba8Unorm),
		OcclusionTexture = HandleOf(from.OcclusionTexture, ImageFormat.Rgba8Unorm),
		AlphaMode = from.AlphaMode switch
		{
			GltfAlphaMode.Mask => AlphaMode.Mask(from.AlphaCutoff),
			GltfAlphaMode.Blend => AlphaMode.Blend,
			_ => AlphaMode.Opaque,
		},
		DoubleSided = from.DoubleSided,
		CullMode = from.DoubleSided ? CullMode.None : CullMode.Back,
		Unlit = from.Unlit,
		UvTransform = UvTransformOf(from.BaseColorTexture),
	};

	/// <summary>The colour that <see cref="Color.ToLinear"/> turns into this one.</summary>
	public static Color FromLinear(Vector4 linear)
	{
		return Color.Srgb(Encode(linear.X), Encode(linear.Y), Encode(linear.Z), linear.W);

		static float Encode(float c) => c <= 0.0031308f ? c * 12.92f : (float)(1.055 * Math.Pow(c, 1 / 2.4) - 0.055);
	}

	// Counter-clockwise with V down, as three.js, Bevy and the extension's own example. The GLSL in its text turns the other way.
	private static Matrix3x2 UvTransformOf(TextureSlot? slot) => slot is null ? Matrix3x2.Identity
		: Matrix3x2.CreateScale(slot.Scale) * Matrix3x2.CreateRotation(-slot.Rotation) * Matrix3x2.CreateTranslation(slot.Offset);

	private Handle<Image> HandleOf(TextureSlot? slot, ImageFormat format)
		=> slot is not null && UseOf(slot, format) is { } use ? _handles.GetValueOrDefault(use) : default;

	/// <summary>Null when the file has no picture for it, of which the reader warned.</summary>
	private Use? UseOf(TextureSlot slot, ImageFormat format)
	{
		var texture = _file.Textures[slot.Texture];
		if (texture.Image is not { } picture)
			return null;
		// An image has one filter: that of what is seen from near. Smaller it is always smooth, between mipmaps too.
		var isBlocky = texture.MagFilter == GltfFilter.Nearest;
		return new(picture, format, isBlocky ? ImageFilter.Nearest : ImageFilter.Linear, AddressOf(texture.WrapS), AddressOf(texture.WrapT));
	}

	private static ImageAddressMode AddressOf(GltfWrap wrap) => wrap switch
	{
		GltfWrap.ClampToEdge => ImageAddressMode.ClampToEdge,
		GltfWrap.MirroredRepeat => ImageAddressMode.MirrorRepeat,
		_ => ImageAddressMode.Repeat,
	};

	private Image? Make(Use use, ref long room)
	{
		if (_leftOut.Contains(use.Picture))
			return null;
		var problem = Decode(_file.Images[use.Picture].Bytes, ref room, out var picture);
		if (problem is not null)
		{
			_leftOut.Add(use.Picture);
			_file.Warnings.Add($"images[{use.Picture}]: is left out: {problem}");
			return null;
		}
		return new()
		{
			Width = picture!.Width,
			Height = picture.Height,
			Data = picture.Data, // shared by the uses of one picture
			Format = use.Format,
			Filter = use.Filter,
			AddressMode = use.U,
			AddressModeV = use.V,
			Mipmaps = true,
		};
	}

	/// <returns>Why there is no picture; null when there is one.</returns>
	private string? Decode(ReadOnlyMemory<byte> bytes, ref long room, out Image? picture)
	{
		const string Damaged = "it is damaged", TooMuch = "the meshes and pictures of the file would take too much memory together";
		if (_decoded.TryGetValue(bytes, out picture) && picture is null)
			return Damaged;
		if (picture is null && !(bytes.Span.StartsWith((ReadOnlySpan<byte>)[0x89, .. "PNG\r\n\x1a\n"u8]) || bytes.Span.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])))
			return "it is neither PNG nor JPEG";

		// First, and for all of its bytes: any number of pictures could name the same ones, a little shifted.
		if (bytes.Length > room)
			return TooMuch;
		room -= bytes.Length;
		var (width, height) = picture is null ? SizeOf(bytes) : (picture.Width, picture.Height);
		if (width <= 0 || height <= 0)
			return "it is damaged, or says that it is too large";
		var size = (long)width * height * 4;
		if (size > Array.MaxLength)
			return $"{width}x{height} pixels are more than an Image can hold";
		var more = Math.Max(size - bytes.Length, 0);
		if (more > room)
			return TooMuch;
		room -= more;
		if (picture is not null)
			return null;

		try
		{
			picture = Image.FromEncoded(bytes.ToArray());
		}
		catch (InvalidDataException)
		{
		}
		_decoded[bytes] = picture;
		return picture is null ? Damaged : null;
	}

	/// <summary>What the header says, before anything is decoded; none when it cannot be read.</summary>
	private static (int Width, int Height) SizeOf(ReadOnlyMemory<byte> bytes)
	{
		MemoryMarshal.TryGetArray(bytes, out var array);
		try
		{
			return Image.SizeOf(array);
		}
		catch (InvalidDataException)
		{
			return default;
		}
	}
}
