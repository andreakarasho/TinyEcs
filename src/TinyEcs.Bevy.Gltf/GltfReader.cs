using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Gltf;

/// <summary>Turns the JSON of one file into a <see cref="GltfFile"/>.</summary>
internal sealed class GltfReader(GltfResources resources)
{
	private const string Lights = "KHR_lights_punctual", Unlit = "KHR_materials_unlit", EmissiveStrength = "KHR_materials_emissive_strength", TextureTransform = "KHR_texture_transform",
		Clearcoat = "KHR_materials_clearcoat", Anisotropy = "KHR_materials_anisotropy", Transmission = "KHR_materials_transmission", DiffuseTransmission = "KHR_materials_diffuse_transmission",
		Volume = "KHR_materials_volume", Ior = "KHR_materials_ior", Specular = "KHR_materials_specular";
	// Of one scene. Many nodes can name one mesh of many parts: 46 KB of file could ask for a million.
	private const int MaxEntities = 200_000;

	private static readonly string[] s_targetNames = ["POSITION", "NORMAL", "TANGENT"];

	private readonly GltfFile _file = new();
	private readonly HashSet<string> _warned = [];
	/// <summary>Whether what is warned of is about the animations.</summary>
	private bool _isAtAnimations;

	public GltfFile Read(byte[] bytes)
	{
		var (json, binary) = Split(bytes);
		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(json);
		}
		catch (JsonException e)
		{
			throw new InvalidDataException($"neither GLB nor JSON: {e.Message}", e);
		}
		using (document)
			Read(new GltfJson(document.RootElement, ""), binary, bytes.Length);
		return _file;
	}

	/// <summary>The JSON, and the data that comes with it in a GLB.</summary>
	private static (ReadOnlyMemory<byte> Json, ReadOnlyMemory<byte>? Binary) Split(byte[] bytes)
	{
		if (!bytes.AsSpan().StartsWith("glTF"u8))
			return (bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsMemory(3) : bytes, null);

		uint At(long at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at));
		if (bytes.Length < 20)
			throw new InvalidDataException("the GLB ends in its header");
		if (At(4) != 2)
			throw new InvalidDataException($"GLB version {At(4)} is not read, only 2");
		var length = At(8);
		if (length > bytes.Length)
			throw new InvalidDataException($"the GLB has {bytes.Length} bytes of its {length}");

		ReadOnlyMemory<byte> json = default;
		ReadOnlyMemory<byte>? binary = null;
		var at = 12L;
		for (var chunk = 0; at + 8 <= length; chunk++)
		{
			var size = At(at);
			var type = At(at + 4);
			at += 8;
			if (size > length - at)
				throw new InvalidDataException($"GLB chunk {chunk} has {size} bytes, and the file {length - at} more");
			var data = bytes.AsMemory((int)at, (int)size);
			at += size;
			if (chunk == 0)
				json = type == 0x4E4F534A ? data : throw new InvalidDataException("GLB chunk 0 is not the JSON");
			else if (chunk == 1 && type == 0x004E4942)
				binary = data;
		}
		return (json, binary);
	}

	private void Read(GltfJson root, ReadOnlyMemory<byte>? binary, int size)
	{
		var asset = root.RequiredObject("asset");
		var (version, minVersion) = (asset.RequiredText("version"), asset.Text("minVersion"));
		if (!version.StartsWith("2.", StringComparison.Ordinal) || minVersion is not (null or "2.0"))
			throw asset.Fail($"glTF {minVersion ?? version} is not read, only 2.0");

		foreach (var extension in root.Items("extensionsRequired"))
			if (!IsRead(extension.Text()))
				throw extension.Fail($"the extension {extension.Text()} is not read");
		foreach (var extension in root.Items("extensionsUsed"))
			if (!IsRead(extension.Text()))
			{
				// This one says what the channels without a node move.
				_isAtAnimations = extension.Text() == "KHR_animation_pointer";
				Warn($"the extension {extension.Text()} is not read");
				_isAtAnimations = false;
			}

		var buffers = ReadBuffers(root, binary);
		var accessors = new GltfAccessors(root, buffers, size + resources.Size, Warn);

		foreach (var item in root.Items("images"))
			_file.Images.Add(new()
			{
				Name = item.Text("name"),
				MimeType = item.Text("mimeType"),
				Bytes = item.Text("uri") is { } uri ? resources.Read(item, uri) : accessors.ViewData(item),
			});
		ReadTextures(root);
		foreach (var item in root.Items("materials"))
			_file.Materials.Add(ReadMaterial(item));
		AllowTargets(root, accessors);
		foreach (var item in root.Items("meshes"))
			_file.Meshes.Add(ReadMesh(item, accessors));
		foreach (var item in root.Items("cameras"))
			_file.Cameras.Add(ReadCamera(item));
		if (root.Extension(Lights) is { } lights)
			foreach (var item in lights.Items("lights"))
				_file.Lights.Add(ReadLight(item));

		var nodes = root.Count("nodes");
		foreach (var item in root.Items("skins"))
			_file.Skins.Add(ReadSkin(item, nodes, accessors));
		foreach (var item in root.Items("nodes"))
			_file.Nodes.Add(ReadNode(item, nodes));
		_isAtAnimations = true;
		foreach (var item in root.Items("animations"))
			_file.Animations.Add(ReadAnimation(item, nodes, accessors));
		_isAtAnimations = false;
		ReadScenes(root, CheckTree());
	}

	private static bool IsRead(string extension) => extension is Lights or Unlit or EmissiveStrength or TextureTransform
		or Clearcoat or Anisotropy or Transmission or DiffuseTransmission or Volume or Ior or Specular;

	private void Warn(string message)
	{
		if (_warned.Add(message))
			_file.Warnings.Add(message);
		if (_isAtAnimations)
			_file.AnimationWarnings.Add(message);
	}

	private List<ReadOnlyMemory<byte>> ReadBuffers(GltfJson root, ReadOnlyMemory<byte>? binary)
	{
		List<ReadOnlyMemory<byte>> buffers = [];
		foreach (var item in root.Items("buffers"))
		{
			var length = item.RequiredInt("byteLength");
			var data = item.Text("uri") is { } uri ? resources.Read(item, uri)
				: buffers.Count == 0 && binary is { } chunk ? chunk
				: throw item.Fail("has no data");
			if (data.Length < length)
				throw item.Fail($"has {data.Length} bytes of its {length}");
			buffers.Add(data[..length]);
		}
		return buffers;
	}

	private void ReadTextures(GltfJson root)
	{
		List<(GltfFilter? Mag, GltfFilter? Min, GltfWrap S, GltfWrap T)> samplers = [];
		foreach (var item in root.Items("samplers"))
			samplers.Add((
				(GltfFilter?)Code(item, "magFilter", 9728, 9729),
				(GltfFilter?)Code(item, "minFilter", 9728, 9729, 9984, 9985, 9986, 9987),
				(GltfWrap?)Code(item, "wrapS", 10497, 33071, 33648) ?? GltfWrap.Repeat,
				(GltfWrap?)Code(item, "wrapT", 10497, 33071, 33648) ?? GltfWrap.Repeat));
		foreach (var item in root.Items("textures"))
		{
			var texture = new TextureData { Name = item.Text("name"), Image = item.Index("source", _file.Images.Count) };
			if (item.Index("sampler", samplers.Count) is { } index)
				(texture.MagFilter, texture.MinFilter, texture.WrapS, texture.WrapT) = samplers[index];
			_file.Textures.Add(texture);
		}
	}

	private static int? Code(GltfJson owner, string name, params ReadOnlySpan<int> allowed)
	{
		var code = owner.Int(name);
		return code is null || allowed.Contains(code.Value) ? code : throw owner.Fail($"has the unknown {name} {code}");
	}

	private MaterialData ReadMaterial(GltfJson item)
	{
		var material = new MaterialData
		{
			Name = item.Text("name"),
			AlphaMode = item.Text("alphaMode") switch
			{
				null or "OPAQUE" => GltfAlphaMode.Opaque,
				"MASK" => GltfAlphaMode.Mask,
				"BLEND" => GltfAlphaMode.Blend,
				var other => throw item.Fail($"has the unknown alphaMode '{other}'"),
			},
			AlphaCutoff = item.Float("alphaCutoff") ?? .5f,
			DoubleSided = item.Bool("doubleSided"),
			Unlit = item.Extension(Unlit) is not null,
			EmissiveStrength = item.Extension(EmissiveStrength)?.Float("emissiveStrength") ?? 1,
			NormalTexture = ReadSlot(item, "normalTexture"),
			NormalScale = item.Object("normalTexture")?.Float("scale") ?? 1,
			OcclusionTexture = ReadSlot(item, "occlusionTexture"),
			OcclusionStrength = item.Object("occlusionTexture")?.Float("strength") ?? 1,
			EmissiveTexture = ReadSlot(item, "emissiveTexture"),
		};
		Fill(item, "emissiveFactor", ref material.Emissive);
		if (item.Object("pbrMetallicRoughness") is { } pbr)
		{
			Fill(pbr, "baseColorFactor", ref material.BaseColor);
			material.Metallic = pbr.Float("metallicFactor") ?? 1;
			material.Roughness = pbr.Float("roughnessFactor") ?? 1;
			material.BaseColorTexture = ReadSlot(pbr, "baseColorTexture");
			material.MetallicRoughnessTexture = ReadSlot(pbr, "metallicRoughnessTexture");
		}
		if (item.Extension(Clearcoat) is { } coat)
		{
			material.Clearcoat = coat.Float("clearcoatFactor") ?? 0;
			material.ClearcoatTexture = ReadSlot(coat, "clearcoatTexture");
			material.ClearcoatRoughness = coat.Float("clearcoatRoughnessFactor") ?? 0;
			material.ClearcoatRoughnessTexture = ReadSlot(coat, "clearcoatRoughnessTexture");
			material.ClearcoatNormalTexture = ReadSlot(coat, "clearcoatNormalTexture");
			material.ClearcoatNormalScale = coat.Object("clearcoatNormalTexture")?.Float("scale") ?? 1;
		}
		if (item.Extension(Anisotropy) is { } anisotropy)
		{
			material.AnisotropyStrength = anisotropy.Float("anisotropyStrength") ?? 0;
			material.AnisotropyRotation = anisotropy.Float("anisotropyRotation") ?? 0;
			material.AnisotropyTexture = ReadSlot(anisotropy, "anisotropyTexture");
		}
		if (item.Extension(Transmission) is { } transmission)
		{
			material.Transmission = transmission.Float("transmissionFactor") ?? 0;
			material.TransmissionTexture = ReadSlot(transmission, "transmissionTexture");
		}
		if (item.Extension(DiffuseTransmission) is { } diffuse)
		{
			material.DiffuseTransmission = diffuse.Float("diffuseTransmissionFactor") ?? 0;
			material.DiffuseTransmissionTexture = ReadSlot(diffuse, "diffuseTransmissionTexture");
			if (diffuse.Has("diffuseTransmissionColorFactor") || diffuse.Has("diffuseTransmissionColorTexture"))
				Warn($"{diffuse.Place}: its colour is not used, only the base colour");
		}
		if (item.Extension(Volume) is { } volume)
		{
			material.Thickness = volume.Float("thicknessFactor") ?? 0;
			material.ThicknessTexture = ReadSlot(volume, "thicknessTexture");
			material.AttenuationDistance = volume.Float("attenuationDistance") ?? float.PositiveInfinity;
			Fill(volume, "attenuationColor", ref material.AttenuationColor);
		}
		material.Ior = item.Extension(Ior)?.Float("ior") ?? 1.5f;
		if (item.Extension(Specular) is { } specular)
		{
			material.Specular = specular.Float("specularFactor") ?? 1;
			material.SpecularTexture = ReadSlot(specular, "specularTexture");
			Fill(specular, "specularColorFactor", ref material.SpecularColor);
			material.SpecularColorTexture = ReadSlot(specular, "specularColorTexture");
		}
		return material;
	}

	private TextureSlot? ReadSlot(GltfJson owner, string name)
	{
		if (owner.Object(name) is not { } item)
			return null;
		var slot = new TextureSlot { Texture = item.RequiredIndex("index", _file.Textures.Count) };
		var uvs = item.Int("texCoord") ?? 0;
		if (item.Extension(TextureTransform) is { } transform)
		{
			uvs = transform.Int("texCoord") ?? uvs;
			Fill(transform, "offset", ref slot.Offset);
			slot.Rotation = transform.Float("rotation") ?? 0;
			Fill(transform, "scale", ref slot.Scale);
		}
		if (uvs == 0)
			return slot;
		Warn($"{item.Place}: is left out, as it uses TEXCOORD_{uvs}, and textures only use TEXCOORD_0");
		return null;
	}

	/// <summary>Overwrites a vector or matrix when the file has one.</summary>
	private static bool Fill<T>(GltfJson owner, string name, ref T value) where T : unmanaged =>
		owner.Floats(name, MemoryMarshal.Cast<T, float>(new Span<T>(ref value)));

	/// <summary>For the targets that <see cref="ReadMesh"/> reads.</summary>
	private static void AllowTargets(GltfJson root, GltfAccessors accessors)
	{
		foreach (var mesh in root.Items("meshes"))
			foreach (var primitive in mesh.Items("primitives"))
				if (primitive.Int("mode", 0, 6) is null or >= 4)
					foreach (var target in primitive.Items("targets"))
						foreach (var name in s_targetNames)
							accessors.AllowTarget(target, name);
	}

	private MeshData ReadMesh(GltfJson item, GltfAccessors accessors)
	{
		var mesh = new MeshData { Name = item.Text("name") };
		var targets = 0;
		foreach (var primitive in item.Items("primitives"))
		{
			// One without any is not moved by the weights. Those that are left out below count, as the weights are for them too.
			var own = primitive.Count("targets");
			if (own > 0 && targets > 0 && own != targets)
				throw primitive.Fail($"has {own} morph targets, and one before it has {targets}");
			targets = Math.Max(targets, own);
			var mode = primitive.Int("mode", 0, 6) ?? 4;
			if (mode < 4)
			{
				Warn($"{primitive.Place}: is left out, as lines and points are not read");
				continue;
			}

			var attributes = primitive.RequiredObject("attributes");
			foreach (var name in attributes.Names())
				if (name.StartsWith("TEXCOORD_", StringComparison.Ordinal) && name is not ("TEXCOORD_0" or "TEXCOORD_1"))
					Warn($"{name} is not read, only TEXCOORD_0 and TEXCOORD_1");
				else if (name.StartsWith("COLOR_", StringComparison.Ordinal) && name != "COLOR_0")
					Warn($"{name} is not read, only COLOR_0");
				else if (name.StartsWith("JOINTS_", StringComparison.Ordinal) && name != "JOINTS_0")
					Warn($"{name} is not read, only JOINTS_0");
			var positions = accessors.Vectors3(attributes, "POSITION") ?? throw attributes.Fail("has no POSITION");
			T[]? Checked<T>(T[]? values, string name) => values is null || values.Length == positions.Length ? values
				: throw attributes.Fail($"has {positions.Length} POSITION and {values.Length} {name}");
			var joints = Checked(accessors.Joints(attributes, "JOINTS_0"), "JOINTS_0");
			var weights = Checked(accessors.Vectors4(attributes, "WEIGHTS_0"), "WEIGHTS_0");
			if (joints is null != weights is null)
				throw attributes.Fail(joints is null ? "has WEIGHTS_0 without JOINTS_0" : "has JOINTS_0 without WEIGHTS_0");

			mesh.Primitives.Add(new()
			{
				Positions = positions,
				Normals = Checked(accessors.Vectors3(attributes, "NORMAL"), "NORMAL"),
				Tangents = Checked(accessors.Vectors4(attributes, "TANGENT"), "TANGENT"),
				Colors = Checked(accessors.Colors(attributes, "COLOR_0"), "COLOR_0"),
				Uvs = Checked(accessors.Vectors2(attributes, "TEXCOORD_0"), "TEXCOORD_0"),
				Uvs1 = Checked(accessors.Vectors2(attributes, "TEXCOORD_1"), "TEXCOORD_1"),
				Joints = joints,
				JointWeights = weights,
				Targets = ReadTargets(primitive, positions.Length, accessors),
				Indices = ToTriangles(primitive, mode, accessors.Indices(primitive, positions.Length), positions.Length, accessors),
				Material = primitive.Index("material", _file.Materials.Count),
			});
		}
		mesh.Weights = ReadWeights(item, targets) ?? new float[targets];
		if (targets > 0 && !item.TryExtraTexts("targetNames", targets, out mesh.TargetNames))
			Warn($"{item.Place}.extras.targetNames: is left out, as it is no list of {targets} names");
		return mesh;
	}

	/// <summary>Of a mesh or a node; null when it has none. Those of a mesh without targets say nothing, and the model is whole without them.</summary>
	private float[]? ReadWeights(GltfJson item, int targets)
	{
		if (!item.Has("weights"))
			return null;
		if (targets == 0)
		{
			Warn($"{item.Place}.weights: is left out, as the mesh has no morph targets");
			return null;
		}
		var weights = new float[targets];
		item.Floats("weights", weights);
		return weights;
	}

	private TargetData[] ReadTargets(GltfJson primitive, int vertices, GltfAccessors accessors)
	{
		List<TargetData> targets = [];
		foreach (var target in primitive.Items("targets"))
		{
			Vector3[]? Differences(string name)
			{
				var values = accessors.Vectors3(target, name);
				return values is null || values.Length == vertices ? values : throw target.Fail($"has {values.Length} {name}, and the mesh {vertices} POSITION");
			}
			targets.Add(new(Differences("POSITION"), Differences("NORMAL"), Differences("TANGENT")));
			foreach (var name in target.Names())
				if (name.StartsWith("TEXCOORD_", StringComparison.Ordinal) || name.StartsWith("COLOR_", StringComparison.Ordinal))
					Warn($"{name} of morph targets is not read");
		}
		return [.. targets];
	}

	/// <summary>The indices of a list of triangles, made from those of a list (4), strip (5) or fan (6).</summary>
	private static uint[]? ToTriangles(GltfJson primitive, int mode, uint[]? indices, int vertices, GltfAccessors accessors)
	{
		var count = indices?.Length ?? vertices;
		if (mode == 4 ? count % 3 != 0 : count < 3)
			throw primitive.Fail($"has {count} corners, which make no whole triangles");
		if (mode == 4)
			return indices;

		uint Corner(int i) => indices is null ? (uint)i : indices[i];
		accessors.Allow(primitive, (count - 2) * 12L);
		var triangles = new uint[(count - 2) * 3];
		for (var i = 0; i < count - 2; i++)
		{
			// Every second triangle of a strip runs the other way round.
			var (a, b, c) = mode == 6 ? (i + 1, i + 2, 0) : i % 2 == 0 ? (i, i + 1, i + 2) : (i, i + 2, i + 1);
			(triangles[i * 3], triangles[i * 3 + 1], triangles[i * 3 + 2]) = (Corner(a), Corner(b), Corner(c));
		}
		return triangles;
	}

	private static SkinData ReadSkin(GltfJson item, int nodes, GltfAccessors accessors)
	{
		var joints = item.Indices("joints", nodes);
		if (joints.Length is 0 or > SkinData.MaxJoints)
			throw item.Fail($"has {joints.Length} joints, and 1 to {SkinData.MaxJoints} are allowed");
		var matrices = accessors.Matrices(item, "inverseBindMatrices");
		if (matrices?.Length < joints.Length)
			throw item.Fail($"has {joints.Length} joints and {matrices.Length} inverseBindMatrices");
		if (matrices?.Length != joints.Length)
		{
			accessors.Allow(item, joints.Length * (long)Unsafe.SizeOf<Matrix4x4>());
			var own = new Matrix4x4[joints.Length];
			if (matrices is null)
				Array.Fill(own, Matrix4x4.Identity);
			else
				matrices.AsSpan(0, own.Length).CopyTo(own);
			matrices = own;
		}
		return new() { Name = item.Text("name"), Joints = joints, InverseBindposes = matrices };
	}

	private AnimationData ReadAnimation(GltfJson item, int nodes, GltfAccessors accessors)
	{
		var animation = new AnimationData { Name = item.Text("name") };
		// For each sampler the curves made of it, by property.
		List<(GltfJson Json, AnimationCurve?[] Curves)> samplers = [.. item.Items("samplers").Select(sampler => (sampler, new AnimationCurve?[4]))];
		var moved = new HashSet<(int, AnimatedProperty)>();
		foreach (var channel in item.Items("channels"))
		{
			var (json, curves) = samplers[channel.RequiredIndex("sampler", samplers.Count)];
			var target = channel.RequiredObject("target");
			// The format: without a node the channel is ignored. An extension may say what it moves.
			if (target.Index("node", nodes) is not { } node)
				continue;
			// Null without a mesh: files with animations alone have the nodes without them.
			var targets = _file.Nodes[node].Mesh is { } mesh ? _file.Meshes[mesh].Weights.Length : (int?)null;
			AnimatedProperty property;
			switch (target.RequiredText("path"))
			{
				case "translation":
					property = AnimatedProperty.Translation;
					break;
				case "rotation":
					property = AnimatedProperty.Rotation;
					break;
				case "scale":
					property = AnimatedProperty.Scale;
					break;
				case "weights" when targets == 0:
					Warn($"{channel.Place}: is left out, as the mesh of nodes[{node}] has no morph targets");
					continue;
				case "weights":
					property = AnimatedProperty.Weights;
					break;
				case var other:
					throw target.Fail($"has the unknown path '{other}'");
			}
			if (!moved.Add((node, property)))
				throw target.Fail("is moved by another channel already");
			var curve = curves[(int)property] ??= ReadCurve(json, property, accessors);
			if (property == AnimatedProperty.Weights)
			{
				if (targets is { } count && curve.Count != count)
					throw channel.Fail($"moves {curve.Count} weights, and the mesh of nodes[{node}] has {count} morph targets");
				// The clip keeps those of the first key, for each node that shares the curve.
				accessors.Allow(channel, curve.Count * 4L);
			}
			animation.Channels.Add((node, curve));
		}
		return animation;
	}

	private static AnimationCurve ReadCurve(GltfJson sampler, AnimatedProperty property, GltfAccessors accessors)
	{
		var interpolation = sampler.Text("interpolation") switch
		{
			null or "LINEAR" => Interpolation.Linear,
			"STEP" => Interpolation.Step,
			"CUBICSPLINE" => Interpolation.CubicSpline,
			var other => throw sampler.Fail($"has the unknown interpolation '{other}'"),
		};
		var times = accessors.Floats(sampler, "input") ?? throw sampler.Fail("has no input");
		// Not for memory, as curves share the arrays: many samplers may name the same keys, and each curve looks at all of its own.
		accessors.Allow(sampler, times.Length * 4L);
		Vector3[] Vectors() => accessors.Vectors3(sampler, "output") ?? throw sampler.Fail("has no output");
		AnimationCurve Weights()
		{
			var values = accessors.Floats(sampler, "output") ?? throw sampler.Fail("has no output");
			// As for the keys, of which there may be few here.
			accessors.Allow(sampler, values.Length * 4L);
			var each = times.Length * (interpolation == Interpolation.CubicSpline ? 3L : 1);
			return values.Length % each == 0 ? AnimationCurve.Weights(times, values, (int)(values.Length / each), interpolation)
				: throw sampler.Fail($"has {values.Length} weights, which is no multiple of {each}");
		}
		try
		{
			return property switch
			{
				AnimatedProperty.Rotation => AnimationCurve.Rotation(times, accessors.Rotations(sampler, "output") ?? throw sampler.Fail("has no output"), interpolation),
				AnimatedProperty.Scale => AnimationCurve.Scale(times, Vectors(), interpolation),
				AnimatedProperty.Weights => Weights(),
				_ => AnimationCurve.Translation(times, Vectors(), interpolation),
			};
		}
		catch (ArgumentException e)
		{
			throw sampler.Fail(e.Message);
		}
	}

	private static CameraData ReadCamera(GltfJson item)
	{
		var type = item.RequiredText("type");
		if (type is not ("perspective" or "orthographic"))
			throw item.Fail($"has the unknown type '{type}'");
		var lens = item.RequiredObject(type);
		var camera = new CameraData
		{
			Name = item.Text("name"),
			Orthographic = type == "orthographic",
			ZNear = lens.RequiredFloat("znear"),
			ZFar = lens.Float("zfar"),
		};
		bool good;
		if (camera.Orthographic)
		{
			(camera.XMag, camera.YMag) = (lens.RequiredFloat("xmag"), lens.RequiredFloat("ymag"));
			good = camera is { XMag: not 0, YMag: not 0, ZNear: >= 0, ZFar: not null };
		}
		else
		{
			(camera.YFov, camera.AspectRatio) = (lens.RequiredFloat("yfov"), lens.Float("aspectRatio"));
			good = camera is { YFov: > 0 and < MathF.PI, AspectRatio: null or > 0, ZNear: > 0 };
		}
		return good && !(camera.ZFar <= camera.ZNear) ? camera : throw lens.Fail("has numbers that make no picture");
	}

	private static LightData ReadLight(GltfJson item)
	{
		var light = new LightData
		{
			Name = item.Text("name"),
			Type = item.RequiredText("type") switch
			{
				"directional" => GltfLightType.Directional,
				"point" => GltfLightType.Point,
				"spot" => GltfLightType.Spot,
				var other => throw item.Fail($"has the unknown type '{other}'"),
			},
			Intensity = item.Float("intensity") ?? 1,
			Range = item.Float("range"),
		};
		Fill(item, "color", ref light.Color);
		if (light.Type == GltfLightType.Spot && item.Object("spot") is { } spot)
		{
			light.InnerConeAngle = spot.Float("innerConeAngle") ?? 0;
			light.OuterConeAngle = spot.Float("outerConeAngle") ?? MathF.PI / 4;
		}
		// Tools round a quarter turn up, and give both angles as the same for a hard edge.
		if (light.InnerConeAngle < 0 || light.InnerConeAngle > light.OuterConeAngle || light.OuterConeAngle > MathF.PI / 2 + 1e-3f)
			throw item.Fail("has angles that make no cone");
		if (light.Intensity < 0 || light.Range <= 0)
			throw item.Fail("has a negative intensity or no range");
		return light;
	}

	private NodeData ReadNode(GltfJson item, int nodes)
	{
		var node = new NodeData
		{
			Name = item.Text("name"),
			Children = item.Indices("children", nodes),
			Mesh = item.Index("mesh", _file.Meshes.Count),
			Skin = item.Index("skin", _file.Skins.Count),
			Camera = item.Index("camera", _file.Cameras.Count),
			Light = item.Extension(Lights)?.Index("light", _file.Lights.Count),
		};
		if (node.Mesh is { } mesh)
			node.Weights = ReadWeights(item, _file.Meshes[mesh].Weights.Length);
		// By columns for vectors that are columns: the same order as by rows for vectors that are rows.
		var matrix = Matrix4x4.Identity;
		if (Fill(item, "matrix", ref matrix))
			TakeApart(item, matrix, node);
		else
		{
			Fill(item, "translation", ref node.Translation);
			Fill(item, "scale", ref node.Scale);
			if (Fill(item, "rotation", ref node.Rotation))
				node.Rotation = Quaternion.Normalize(node.Rotation);
		}
		// Normalising numbers that are too large or small gives 0 or no number.
		if (!(MathF.Abs(node.Rotation.Length() - 1) < 1e-3f) || !float.IsFinite(node.Scale.LengthSquared()))
			throw item.Fail("has a rotation or scale that is none");
		return node;
	}

	/// <summary>
	/// As Matrix4x4.Decompose, which takes a scale below 0.0001 for none and, in .NET 11, fails when one axis has none.
	/// A mirrored matrix gets a negative scale along X, as in Bevy.
	/// </summary>
	private void TakeApart(GltfJson item, Matrix4x4 matrix, NodeData node)
	{
		Span<Vector3> axes = [matrix.X.AsVector3(), matrix.Y.AsVector3(), matrix.Z.AsVector3()];
		node.Translation = matrix.Translation;
		node.Scale = new(axes[0].Length(), axes[1].Length(), axes[2].Length());
		if (MathF.Abs(matrix.M14) + MathF.Abs(matrix.M24) + MathF.Abs(matrix.M34) + MathF.Abs(matrix.M44 - 1) > 1e-3f)
			Warn($"{item.Place}: has a matrix with a last row other than 0, 0, 0, 1, which is not read");
		var size = MathF.Max(node.Scale.X, MathF.Max(node.Scale.Y, node.Scale.Z));
		if (size == 0)
			return;

		for (var i = 0; i < 3; i++)
			axes[i] = node.Scale[i] <= size * 1e-6f ? default : axes[i] / node.Scale[i];
		// An axis without length gets a direction that makes a rotation with the others.
		for (var i = 0; i < 3; i++)
		{
			var (next, last) = (axes[(i + 1) % 3], axes[(i + 2) % 3]);
			if (axes[i] != default)
				continue;
			var other = next == default ? last : last == default ? next : default;
			axes[i] = Vector3.Normalize(other == default ? Vector3.Cross(next, last) : Vector3.Cross(other, MathF.Abs(other.X) < .9f ? Vector3.UnitX : Vector3.UnitY));
		}
		if (Vector3.Dot(Vector3.Cross(axes[0], axes[1]), axes[2]) < 0)
			(axes[0], node.Scale.X) = (-axes[0], -node.Scale.X);
		if (MathF.Abs(Vector3.Dot(axes[0], axes[1])) + MathF.Abs(Vector3.Dot(axes[1], axes[2])) + MathF.Abs(Vector3.Dot(axes[2], axes[0])) > 1e-3f)
			Warn($"{item.Place}: has a slanted matrix, of which only translation, rotation and scale are read");

		node.Rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(
			axes[0].X, axes[0].Y, axes[0].Z, 0,
			axes[1].X, axes[1].Y, axes[1].Z, 0,
			axes[2].X, axes[2].Y, axes[2].Z, 0,
			0, 0, 0, 1)));
	}

	/// <summary>Checks that the nodes form trees.</summary>
	/// <returns>For each root, the entities that <see cref="Gltf.Spawn"/> makes of its tree; 0 for a node that is a child.</returns>
	private long[] CheckTree()
	{
		var nodes = _file.Nodes;
		var isChild = new bool[nodes.Count];
		foreach (var node in nodes)
			foreach (var child in node.Children)
			{
				if (isChild[child])
					throw new InvalidDataException($"nodes[{child}]: is a child twice");
				isChild[child] = true;
			}

		// With one parent each, only a cycle cannot be reached from a root.
		var reached = new bool[nodes.Count];
		var entities = new long[nodes.Count];
		var open = new Stack<int>();
		for (var root = 0; root < nodes.Count; root++)
		{
			if (isChild[root])
				continue;
			open.Push(root);
			while (open.TryPop(out var node))
			{
				reached[node] = true;
				entities[root] += 1 + (nodes[node].Mesh is { } mesh ? _file.Meshes[mesh].Primitives.Count : 0);
				foreach (var child in nodes[node].Children)
					open.Push(child);
			}
		}
		var lost = Array.IndexOf(reached, false);
		return lost < 0 ? entities : throw new InvalidDataException($"nodes[{lost}]: is below itself");
	}

	private void ReadScenes(GltfJson root, long[] entities)
	{
		foreach (var item in root.Items("scenes"))
		{
			var scene = new SceneData { Name = item.Text("name"), Nodes = item.Indices("nodes", entities.Length) };
			var seen = new HashSet<int>();
			foreach (var node in scene.Nodes)
				if (entities[node] == 0 || !seen.Add(node))
					throw item.Fail($"nodes[{node}] is a child of another node, or is named twice");
			_file.Scenes.Add(scene);
		}
		if (_file.Scenes.Count == 0)
			_file.Scenes.Add(new() { Nodes = [.. Enumerable.Range(0, entities.Length).Where(i => entities[i] > 0)] });
		for (var i = 0; i < _file.Scenes.Count; i++)
		{
			// The first is the root over all.
			var count = 1 + _file.Scenes[i].Nodes.Sum(node => entities[node]);
			if (count > MaxEntities)
				throw new InvalidDataException($"scenes[{i}]: would spawn {count} entities, and {MaxEntities} are the most");
		}
		_file.DefaultScene = root.Index("scene", _file.Scenes.Count) ?? 0;
	}
}
