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

	// What is in the shaders only when it is used, as MoreOfIt there.
	[StructLayout(LayoutKind.Sequential)]
	private struct More
	{
		public float Clearcoat;
		public float ClearcoatPerceptualRoughness;
		public Vector2 AnisotropyDirection;
		public float AnisotropyStrength;
		public float ParallaxDepthScale;
		public float MaxParallaxLayerCount;
		public uint MaxReliefMappingSearchSteps;
	}

	// The bits of IMaterial.Features. Each defines its name in s_features.
	[Flags]
	private enum Features : uint
	{
		Clearcoat = 1,
		ClearcoatTexture = 2,
		ClearcoatRoughnessTexture = 4,
		ClearcoatNormalMap = 8,
		Anisotropy = 16,
		AnisotropyTexture = 32,
		DepthMap = 64,
		ReliefMapping = 128,
	}

	private static readonly string[] s_features = ["CLEARCOAT", "CLEARCOAT_TEXTURE", "CLEARCOAT_ROUGHNESS_TEXTURE", "CLEARCOAT_NORMAL_MAP", "ANISOTROPY", "ANISOTROPY_TEXTURE", "DEPTH_MAP", "RELIEF_MAPPING"];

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
	/// <summary>How strong a clear layer over the surface is, as of the paint of a car: from 0, for none, to 1. It mirrors by itself. 0.</summary>
	/// <remarks>What a clearcoat takes is in the shader only while this is above 0: do not let it get there while playing, as the shader is made anew then. So it is for <see cref="AnisotropyStrength"/>.</remarks>
	public float Clearcoat;
	/// <summary>Multiplies <see cref="Clearcoat"/> by its red. A linear image.</summary>
	public Handle<Image> ClearcoatTexture;
	/// <summary>Of the clearcoat, from 0 to 1. 0.5.</summary>
	public float ClearcoatPerceptualRoughness;
	/// <summary>Multiplies <see cref="ClearcoatPerceptualRoughness"/> by its green. A linear image.</summary>
	public Handle<Image> ClearcoatRoughnessTexture;
	/// <summary>Tilts the normals of the clearcoat, which <see cref="NormalMapTexture"/> does not. A linear image, for a mesh with <see cref="Mesh.Tangents"/>.</summary>
	public Handle<Image> ClearcoatNormalTexture;
	/// <summary>How far highlights are drawn out along the surface, as on brushed metal: from 0, for not at all, to 1. For a mesh with <see cref="Mesh.Tangents"/>. 0.</summary>
	public float AnisotropyStrength;
	/// <summary>To where they are drawn out, in radians from the tangent towards the bitangent. 0.</summary>
	public float AnisotropyRotation;
	/// <summary>Its red and green are that direction, from -1 to 1, which <see cref="AnisotropyRotation"/> turns, and its blue multiplies <see cref="AnisotropyStrength"/>. A linear image.</summary>
	public Handle<Image> AnisotropyTexture;
	/// <summary>
	/// How deep the surface lies under that of the mesh, in its red: black is on it, white as deep as <see cref="ParallaxDepthScale"/> says. All other textures are moved by it, so that a flat wall seems to
	/// have a relief. A linear image, for a mesh with <see cref="Mesh.Tangents"/>.
	/// </summary>
	public Handle<Image> DepthMap;
	/// <summary>How deep white is in <see cref="DepthMap"/>, where 1 is as deep as the texture is wide. 0.1, more than that looks wrong.</summary>
	public float ParallaxDepthScale;
	/// <summary>How the surface is found in <see cref="DepthMap"/>. <see cref="ParallaxMappingMethod.Occlusion"/>.</summary>
	public ParallaxMappingMethod ParallaxMappingMethod;
	/// <summary>Through how many layers of <see cref="DepthMap"/> a ray that runs along the surface goes at most: with too few for its depth they show. Below 1 there is no relief, and more than 256 are 256. 16.</summary>
	public float MaxParallaxLayerCount;
	/// <summary>Applied to the UVs of the mesh, for all textures.</summary>
	public Matrix3x2 UvTransform;

	/// <summary>What stands in for no texture. Only set in the render app.</summary>
	internal Handle<Image> White;

	/// <summary>Opaque white, half rough, no metal.</summary>
	public StandardMaterial()
	{
		BaseColor = SpecularTint = Color.White;
		PerceptualRoughness = Reflectance = ClearcoatPerceptualRoughness = 0.5f;
		ParallaxDepthScale = 0.1f;
		MaxParallaxLayerCount = 16;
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

	readonly bool IMaterial<StandardMaterial>.NeedsTangents => !Unlit && NormalMapTexture != default || (Used & (Features.ClearcoatNormalMap | Features.Anisotropy | Features.DepthMap)) != 0;

	readonly uint IMaterial<StandardMaterial>.Features => (uint)Used;

	static string[] IMaterial<StandardMaterial>.DefinesOf(uint features) => ["MORE_OF_IT", .. s_features.Where((_, i) => (features >> i & 1) != 0)];

	private readonly Features Used
	{
		get
		{
			// As in Bevy the base colour is moved without light too.
			var used = DepthMap == default ? 0 : ParallaxMappingMethod.IsRelief ? Features.DepthMap | Features.ReliefMapping : Features.DepthMap;
			if (Unlit)
				return used;
			if (Clearcoat > 0)
			{
				used |= Features.Clearcoat | (ClearcoatTexture != default ? Features.ClearcoatTexture : 0) | (ClearcoatRoughnessTexture != default ? Features.ClearcoatRoughnessTexture : 0)
					| (ClearcoatNormalTexture != default ? Features.ClearcoatNormalMap : 0);
			}
			if (AnisotropyStrength > 0)
				used |= Features.Anisotropy | (AnisotropyTexture != default ? Features.AnisotropyTexture : 0);
			return used;
		}
	}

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
		var used = Used;
		if (used == 0)
			return;
		builder.Uniform(11, new More
		{
			Clearcoat = Clearcoat,
			ClearcoatPerceptualRoughness = ClearcoatPerceptualRoughness,
			AnisotropyDirection = new(MathF.Cos(AnisotropyRotation), MathF.Sin(AnisotropyRotation)),
			AnisotropyStrength = AnisotropyStrength,
			ParallaxDepthScale = ParallaxDepthScale,
			// A shader that never ends would hang the GPU. What is no number is none.
			MaxParallaxLayerCount = MaxParallaxLayerCount >= 1 ? MathF.Min(MaxParallaxLayerCount, 256) : 0,
			MaxReliefMappingSearchSteps = Math.Min(ParallaxMappingMethod.MaxSteps, 32),
		});
		BindIf(ref builder, used, Features.ClearcoatTexture, 12, ClearcoatTexture);
		BindIf(ref builder, used, Features.ClearcoatRoughnessTexture, 14, ClearcoatRoughnessTexture);
		BindIf(ref builder, used, Features.ClearcoatNormalMap, 16, ClearcoatNormalTexture);
		BindIf(ref builder, used, Features.AnisotropyTexture, 18, AnisotropyTexture);
		BindIf(ref builder, used, Features.DepthMap, 20, DepthMap);
	}

	private readonly void BindIf(ref BindGroupBuilder builder, Features used, Features feature, uint binding, Handle<Image> image)
	{
		if ((used & feature) != 0)
			BindTexture(ref builder, binding, image);
	}

	private readonly void BindTexture(ref BindGroupBuilder builder, uint binding, Handle<Image> image)
	{
		var texture = image == default ? White : image;
		builder.Texture(binding, texture);
		builder.Sampler(binding + 1, texture);
	}
}

/// <summary>How a <see cref="StandardMaterial.DepthMap"/> is searched for the surface. The default is <see cref="Occlusion"/>.</summary>
public readonly record struct ParallaxMappingMethod
{
	internal bool IsRelief { get; init; }
	internal uint MaxSteps { get; init; }

	/// <summary>As if the surface were straight between the two layers around it: fast, and smooth.</summary>
	public static ParallaxMappingMethod Occlusion => default;

	/// <summary>Halves the last layer again and again: slower, and right for deep reliefs with few layers.</summary>
	/// <param name="maxSteps">How often. 5 is the default of Bevy, and more than 32 are 32.</param>
	public static ParallaxMappingMethod Relief(uint maxSteps = 5) => new() { IsRelief = true, MaxSteps = maxSteps };
}
