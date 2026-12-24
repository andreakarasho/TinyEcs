using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// The built-in 3D material, physically based. A colour or an image stands for one that has it as
/// <see cref="BaseColor"/> or <see cref="BaseColorTexture"/>. For each texture, <c>default</c> is none; while one is
/// missing, nothing is drawn.
/// </summary>
public struct StandardMaterial : IMaterial<StandardMaterial>
{
	[StructLayout(LayoutKind.Sequential)]
	private struct Uniform
	{
		public Vector4 BaseColor;
		public Vector3 Emissive;
		public float EmissiveExposureWeight;
		public Vector3 Reflectance;
		public float PerceptualRoughness;
		public Matrix3x2 UvTransform;
		public float Metallic;
		public Flags Flags;
	}

	// As in the shader.
	[Flags]
	private enum Flags : uint
	{
		Unlit = 1,
		DoubleSided = 2,
		NormalMap = 4,
		FlipNormalMapY = 8,
		Fog = 16,
	}

	/// <summary>Multiplies the texture and the colours of the mesh. White.</summary>
	public Color BaseColor;
	/// <summary>Laid over the mesh by its UVs.</summary>
	public Handle<Image> BaseColorTexture;
	/// <summary>From 0, a mirror, to 1. 0.5.</summary>
	public float PerceptualRoughness;
	/// <summary>1 for a metal, 0 for anything else.</summary>
	public float Metallic;
	/// <summary>Multiplies the roughness by its green and <see cref="Metallic"/> by its blue. A linear image.</summary>
	public Handle<Image> MetallicRoughnessTexture;
	/// <summary>How much light what is no metal reflects when seen from the front: 0.5, as most materials do.</summary>
	public float Reflectance;
	/// <summary>Colours the highlights of what is no metal. White.</summary>
	public Color SpecularTint;
	/// <summary>Light that it gives off by itself, linear: 1 is full brightness, and it may be more. It lights nothing else.</summary>
	public Vector3 Emissive;
	/// <summary>Multiplies <see cref="Emissive"/>.</summary>
	public Handle<Image> EmissiveTexture;
	/// <summary>How far the <see cref="Exposure"/> of the camera applies to <see cref="Emissive"/>: 0 not at all, 1 in full.</summary>
	public float EmissiveExposureWeight;
	/// <summary>Tilts the normals. A linear image, for a mesh with <see cref="Mesh.Tangents"/>.</summary>
	public Handle<Image> NormalMapTexture;
	/// <summary>For a normal map made for DirectX, whose green points down.</summary>
	public bool FlipNormalMapY;
	/// <summary>Its red darkens ambient light, as in creases. A linear image.</summary>
	public Handle<Image> OcclusionTexture;
	/// <summary>Whether the back is lit from its own side. It shows with <see cref="CullMode.None"/>.</summary>
	public bool DoubleSided;
	/// <summary>Whether it shows its base colour alone, whatever light there is. The <see cref="Tonemapping"/> of the camera still changes it, as in Bevy.</summary>
	public bool Unlit;
	/// <summary>Whether it is hidden by the <see cref="DistanceFog"/> of a camera, <see cref="Unlit"/> or not. True.</summary>
	public bool FogEnabled;
	/// <summary>Applied to the UVs of the mesh, for all textures.</summary>
	public Matrix3x2 UvTransform;

	/// <summary>What stands in for no texture. Only set in the render app.</summary>
	internal Handle<Image> White;

	/// <summary>Opaque white, half rough, no metal.</summary>
	public StandardMaterial()
	{
		BaseColor = SpecularTint = Color.White;
		PerceptualRoughness = Reflectance = 0.5f;
		CullMode = CullMode.Back;
		FogEnabled = true;
		UvTransform = Matrix3x2.Identity;
	}

	/// <inheritdoc/>
	public AlphaMode AlphaMode { readonly get; set; }

	/// <inheritdoc/>
	public CullMode CullMode { readonly get; set; }

	/// <inheritdoc/>
	public float DepthBias { readonly get; set; }

	/// <summary>One of this colour, blended when its alpha is below 1.</summary>
	public static implicit operator StandardMaterial(Color color) => new() { BaseColor = color, AlphaMode = color.A < 1 ? AlphaMode.Blend : AlphaMode.Opaque };

	/// <summary>One of this image.</summary>
	public static implicit operator StandardMaterial(Handle<Image> image) => new() { BaseColorTexture = image };

	readonly bool IMaterial<StandardMaterial>.NeedsTangents => !Unlit && NormalMapTexture != default;

	/// <inheritdoc/>
	public readonly void Bind(ref BindGroupBuilder builder)
	{
		builder.Uniform(0, new Uniform
		{
			BaseColor = BaseColor.ToLinear(),
			Emissive = Emissive,
			EmissiveExposureWeight = EmissiveExposureWeight,
			Reflectance = SpecularTint.ToLinear().AsVector3() * Reflectance,
			PerceptualRoughness = PerceptualRoughness,
			UvTransform = UvTransform,
			Metallic = Metallic,
			Flags = (Unlit ? Flags.Unlit : 0) | (DoubleSided ? Flags.DoubleSided : 0)
				| (NormalMapTexture != default ? Flags.NormalMap : 0) | (FlipNormalMapY ? Flags.FlipNormalMapY : 0) | (FogEnabled ? Flags.Fog : 0),
		});
		BindTexture(ref builder, 1, BaseColorTexture);
		BindTexture(ref builder, 3, MetallicRoughnessTexture);
		BindTexture(ref builder, 5, EmissiveTexture);
		BindTexture(ref builder, 7, OcclusionTexture);
		BindTexture(ref builder, 9, NormalMapTexture);
	}

	private readonly void BindTexture(ref BindGroupBuilder builder, uint binding, Handle<Image> image)
	{
		var texture = image == default ? White : image;
		builder.Texture(binding, texture);
		builder.Sampler(binding + 1, texture);
	}
}
