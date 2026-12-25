using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// What a .gltf or .glb file holds, as plain data. All indices are checked: they point into the lists here, the nodes
/// form trees, and every index of a primitive has its vertex.
/// </summary>
internal sealed class GltfFile
{
	public List<SceneData> Scenes = [];
	public int DefaultScene;
	public List<NodeData> Nodes = [];
	public List<MeshData> Meshes = [];
	public List<SkinData> Skins = [];
	public List<AnimationData> Animations = [];
	public List<MaterialData> Materials = [];
	public List<TextureData> Textures = [];
	public List<ImageData> Images = [];
	public List<CameraData> Cameras = [];
	public List<LightData> Lights = [];
	/// <summary>What the file asks for and is not read.</summary>
	public List<string> Warnings = [];
	/// <summary>Those of them that are about the animations, each once, also when something else was warned of in the same words.</summary>
	public HashSet<string> AnimationWarnings = [];

	/// <summary>
	/// Reads a file, and the buffers and images it names, which must lie in its folder or below. Links in there are not
	/// checked: one that leads out of the folder is followed.
	/// </summary>
	/// <exception cref="InvalidDataException">The file is damaged or needs what is not read; the message names file and place.</exception>
	/// <exception cref="IOException">The file, or one it names, cannot be read.</exception>
	/// <param name="path">The file.</param>
	/// <param name="reading">Gets the full path of each file that it names before that is read.</param>
	public static GltfFile Read(string path, Action<string>? reading = null) => Read(path, GltfResources.ReadFile(path), reading);

	/// <summary>As the other, for a file whose bytes are read already.</summary>
	public static GltfFile Read(string path, byte[] bytes, Action<string>? reading = null)
	{
		var name = Path.GetFileName(path);
		try
		{
			return new GltfReader(new(path, reading: reading)).Read(bytes);
		}
		catch (InvalidDataException e)
		{
			throw new InvalidDataException($"{name}: {e.Message}", e);
		}
		catch (IOException e)
		{
			throw new IOException($"{name}: {e.Message}", e);
		}
	}

	/// <summary>All nodes, as groups of sisters after the group of their parent. The first are the roots of the file, with the parent -1.</summary>
	public IEnumerable<(int Parent, int[] Nodes)> Sisters()
	{
		var isChild = new bool[Nodes.Count];
		foreach (var node in Nodes)
			foreach (var child in node.Children)
				isChild[child] = true;
		var open = new Stack<(int, int[])>();
		open.Push((-1, [.. Enumerable.Range(0, isChild.Length).Where(node => !isChild[node])]));
		while (open.TryPop(out var next))
		{
			yield return next;
			foreach (var node in next.Item2)
				if (Nodes[node].Children is { Length: > 0 } children)
					open.Push((node, children));
		}
	}
}

internal sealed class SceneData
{
	public string? Name;
	/// <summary>The roots.</summary>
	public int[] Nodes = [];
}

internal sealed class NodeData
{
	public string? Name;
	public Vector3 Translation;
	public Quaternion Rotation = Quaternion.Identity;
	public Vector3 Scale = Vector3.One;
	public int[] Children = [];
	public int? Mesh, Skin, Camera, Light;
	/// <summary>One for each morph target of its mesh; null for those of the mesh.</summary>
	public float[]? Weights;
}

internal sealed class SkinData
{
	public string? Name;
	/// <summary>The nodes that are the joints: one at least, and <see cref="MaxJoints"/> at most.</summary>
	public int[] Joints = [];
	/// <summary>One for each joint.</summary>
	public Matrix4x4[] InverseBindposes = [];

	/// <summary>As many as <see cref="VertexJoints"/> can name.</summary>
	public const int MaxJoints = 65_536;
}

internal sealed class AnimationData
{
	public string? Name;
	/// <summary>No two for the same property of a node.</summary>
	public List<(int Node, AnimationCurve Curve)> Channels = [];
}

internal sealed class MeshData
{
	public string? Name;
	/// <summary>Only those of triangles: empty when the mesh is all lines or points.</summary>
	public List<PrimitiveData> Primitives = [];
	/// <summary>One for each morph target. Each primitive has as many targets, or none.</summary>
	public float[] Weights = [];
	/// <summary>One for each morph target, or none at all.</summary>
	public string[] TargetNames = [];
}

/// <summary>What a morph target moves, as differences: one for each vertex, or null. Two are equal when they have the same arrays.</summary>
internal readonly record struct TargetData(Vector3[]? Positions, Vector3[]? Normals, Vector3[]? Tangents);

/// <summary>Triangles of one material. Primitives that use the same accessor share its array.</summary>
internal sealed class PrimitiveData
{
	public required Vector3[] Positions;
	public Vector3[]? Normals;
	public Vector4[]? Tangents, Colors;
	public Vector2[]? Uvs, Uvs1;
	/// <summary>Both or none.</summary>
	public VertexJoints[]? Joints;
	public Vector4[]? JointWeights;
	public TargetData[] Targets = [];
	/// <summary>A list of triangles; null when the positions are one already.</summary>
	public uint[]? Indices;
	/// <summary>Null for the material that the format calls default: a <see cref="MaterialData"/> as it is made.</summary>
	public int? Material;
}

internal enum GltfAlphaMode { Opaque, Mask, Blend }

internal sealed class MaterialData
{
	public string? Name;
	/// <summary>Linear.</summary>
	public Vector4 BaseColor = Vector4.One;
	public float Metallic = 1, Roughness = 1;
	public Vector3 Emissive;
	/// <summary>Of KHR_materials_emissive_strength.</summary>
	public float EmissiveStrength = 1;
	public float NormalScale = 1, OcclusionStrength = 1;
	public GltfAlphaMode AlphaMode;
	public float AlphaCutoff = .5f;
	public bool DoubleSided;
	/// <summary>Of KHR_materials_unlit.</summary>
	public bool Unlit;
	public TextureSlot? BaseColorTexture, MetallicRoughnessTexture, NormalTexture, OcclusionTexture, EmissiveTexture;
	/// <summary>Of KHR_materials_clearcoat.</summary>
	public float Clearcoat, ClearcoatRoughness = .5f, ClearcoatNormalScale = 1;
	public TextureSlot? ClearcoatTexture, ClearcoatRoughnessTexture, ClearcoatNormalTexture;
	/// <summary>Of KHR_materials_anisotropy.</summary>
	public float AnisotropyStrength, AnisotropyRotation;
	public TextureSlot? AnisotropyTexture;
	/// <summary>Of KHR_materials_transmission and KHR_materials_diffuse_transmission.</summary>
	public float Transmission, DiffuseTransmission;
	public TextureSlot? TransmissionTexture, DiffuseTransmissionTexture;
	/// <summary>Of KHR_materials_volume; the colour is linear.</summary>
	public float Thickness, AttenuationDistance = float.PositiveInfinity;
	public Vector3 AttenuationColor = Vector3.One;
	public TextureSlot? ThicknessTexture;
	/// <summary>Of KHR_materials_ior.</summary>
	public float Ior = 1.5f;
	/// <summary>Of KHR_materials_specular; the colour is linear, and may be more than 1.</summary>
	public float Specular = 1;
	public Vector3 SpecularColor = Vector3.One;
	public TextureSlot? SpecularTexture, SpecularColorTexture;
}

/// <summary>A texture where a material uses it, with its KHR_texture_transform: scaled, then rotated, then moved.</summary>
internal sealed class TextureSlot
{
	public int Texture;
	public Vector2 Offset;
	/// <summary>Radians, counter-clockwise.</summary>
	public float Rotation;
	public Vector2 Scale = Vector2.One;
}

/// <summary>The values are those of the format.</summary>
internal enum GltfFilter
{
	Nearest = 9728,
	Linear = 9729,
	NearestMipmapNearest = 9984,
	LinearMipmapNearest = 9985,
	NearestMipmapLinear = 9986,
	LinearMipmapLinear = 9987,
}

/// <summary>The values are those of the format.</summary>
internal enum GltfWrap
{
	Repeat = 10497,
	ClampToEdge = 33071,
	MirroredRepeat = 33648,
}

/// <summary>An image with its sampler.</summary>
internal sealed class TextureData
{
	public string? Name;
	/// <summary>Null when only an extension that is not read has it.</summary>
	public int? Image;
	public GltfFilter? MagFilter, MinFilter;
	public GltfWrap WrapS = GltfWrap.Repeat, WrapT = GltfWrap.Repeat;
}

/// <summary>A picture as it is in the file: not decoded, not checked.</summary>
internal sealed class ImageData
{
	public string? Name, MimeType;
	public ReadOnlyMemory<byte> Bytes;
}

internal sealed class CameraData
{
	public string? Name;
	public bool Orthographic;
	/// <summary>Radians, of a perspective camera.</summary>
	public float YFov;
	/// <summary>Null for that of the viewport.</summary>
	public float? AspectRatio;
	/// <summary>Half the width and height that an orthographic camera shows.</summary>
	public float XMag, YMag;
	public float ZNear;
	/// <summary>Null for no end.</summary>
	public float? ZFar;
}

internal enum GltfLightType { Directional, Point, Spot }

/// <summary>A light of KHR_lights_punctual, shining along -Z of its node.</summary>
internal sealed class LightData
{
	public string? Name;
	public GltfLightType Type;
	/// <summary>Linear.</summary>
	public Vector3 Color = Vector3.One;
	/// <summary>Lux for a directional light, candela for the others.</summary>
	public float Intensity = 1;
	/// <summary>Null for no end.</summary>
	public float? Range;
	/// <summary>Radians from the middle of the cone.</summary>
	public float InnerConeAngle, OuterConeAngle = MathF.PI / 4;
}
