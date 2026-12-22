using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Gltf;

namespace TinyEcs.Bevy.Render.Tests;

public sealed class GltfFileTests : IDisposable
{
	private static readonly Vector3[] Corners = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];

	private readonly GltfBuilder _gltf = new();

	public void Dispose() => _gltf.Dispose();

	private GltfFile Read() => GltfFile.Read(_gltf.WriteGlb());

	/// <summary>Reads a file whose only primitive has these attributes.</summary>
	private PrimitiveData ReadPrimitive(string attributes, string more = "")
	{
		_gltf.Mesh(attributes, more);
		return Assert.Single(Assert.Single(Read().Meshes).Primitives);
	}

	private void AddTexturedTriangle()
	{
		var (position, uv, index) = (_gltf.Floats(Corners), _gltf.Floats<Vector2>(new(0, 0), new(1, 0), new(0, 1)), _gltf.Indices(0, 1, 2));
		_gltf.Images.Add($$"""{"name":"picture","mimeType":"image/png","bufferView":{{_gltf.View([1, 2, 3, 4, 5])}}}""");
		_gltf.Textures.Add("""{"source":0}""");
		_gltf.Materials.Add("""{"name":"paint","pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}""");
		_gltf.Mesh($"\"POSITION\":{position},\"TEXCOORD_0\":{uv}", $",\"indices\":{index},\"material\":0");
		_gltf.Nodes.Add("""{"name":"thing","mesh":0}""");
		_gltf.Scenes.Add("""{"name":"all","nodes":[0]}""");
	}

	private static void CheckTexturedTriangle(GltfFile file)
	{
		Assert.Empty(file.Warnings);
		Assert.Equal("all", Assert.Single(file.Scenes).Name);
		Assert.Equal([0], file.Scenes[0].Nodes);
		var node = Assert.Single(file.Nodes);
		Assert.Equal(("thing", 0), (node.Name, node.Mesh));
		var primitive = Assert.Single(Assert.Single(file.Meshes).Primitives);
		Assert.Equal(Corners, primitive.Positions);
		Assert.Equal([new(0, 0), new(1, 0), new(0, 1)], primitive.Uvs);
		Assert.Equal([0u, 1, 2], primitive.Indices);
		Assert.Equal(0, primitive.Material);
		Assert.Null(primitive.Normals);
		Assert.Null(primitive.Tangents);
		Assert.Null(primitive.Colors);
		Assert.Equal("paint", Assert.Single(file.Materials).Name);
		Assert.Equal(0, file.Materials[0].BaseColorTexture!.Texture);
		Assert.Equal(0, Assert.Single(file.Textures).Image);
		var image = Assert.Single(file.Images);
		Assert.Equal(("picture", "image/png"), (image.Name, image.MimeType));
		Assert.Equal([1, 2, 3, 4, 5], image.Bytes.ToArray());
	}

	[Fact]
	public void GlbAndGltfReadTheSame()
	{
		AddTexturedTriangle();
		CheckTexturedTriangle(GltfFile.Read(_gltf.WriteGlb()));
		CheckTexturedTriangle(GltfFile.Read(_gltf.WriteGltf()));
	}

	[Fact]
	public void BufferBesideTheFile()
	{
		AddTexturedTriangle();
		Directory.CreateDirectory(Path.Combine(_gltf.Folder, "data"));
		CheckTexturedTriangle(GltfFile.Read(_gltf.WriteGltf("data/mesh.bin")));

		File.Delete(Path.Combine(_gltf.Folder, "data", "mesh.bin"));
		var e = Assert.ThrowsAny<IOException>(() => GltfFile.Read(Path.Combine(_gltf.Folder, "model.gltf")));
		Assert.StartsWith("model.gltf: buffers[0]", e.Message);
	}

	[Fact]
	public void MissingFileIsAnIOException()
	{
		Assert.ThrowsAny<IOException>(() => GltfFile.Read(Path.Combine(_gltf.Folder, "none.glb")));
		Assert.ThrowsAny<IOException>(() => GltfFile.Read(_gltf.Folder));
	}

	[Fact]
	public void BufferAsDataUri()
	{
		AddTexturedTriangle();
		CheckTexturedTriangle(GltfFile.Read(_gltf.WriteGltf(null)));
	}

	[Fact]
	public void ImageInABufferView()
	{
		_gltf.View([9, 9]);
		_gltf.Images.Add($$"""{"mimeType":"image/jpeg","bufferView":{{_gltf.View([7, 8, 9])}}}""");
		var image = Assert.Single(Read().Images);
		Assert.Equal([7, 8, 9], image.Bytes.ToArray());
		Assert.Equal("image/jpeg", image.MimeType);
	}

	[Fact]
	public void ImageBesideTheFile()
	{
		_gltf.Write("wood.png", [3, 2, 1]);
		_gltf.Images.Add("""{"uri":"wood.png"}""");
		_gltf.Images.Add("""{"uri":"data:image/png;base64,AQI="}""");
		var images = Read().Images;
		Assert.Equal([3, 2, 1], images[0].Bytes.ToArray());
		Assert.Equal([1, 2], images[1].Bytes.ToArray());
	}

	[Fact]
	public void NameWithSpacesAndAccents()
	{
		AddTexturedTriangle();
		var path = _gltf.WriteGltf("my%20f%C3%A9.bin");
		Assert.True(File.Exists(Path.Combine(_gltf.Folder, "my f\u00e9.bin")));
		CheckTexturedTriangle(GltfFile.Read(path));
		CheckTexturedTriangle(GltfFile.Read(_gltf.WriteGltf("my f\u00e9.bin")));
	}

	[Fact]
	public void IndexTypes()
	{
		var position = _gltf.Floats(Corners);
		int[] indices =
		[
			_gltf.Accessor<byte>([2, 1, 0], GltfBuilder.UByte, "SCALAR", 3),
			_gltf.Accessor<ushort>([2, 1, 0], GltfBuilder.UShort, "SCALAR", 3),
			_gltf.Accessor<uint>([2, 1, 0], GltfBuilder.UInt, "SCALAR", 3),
		];
		foreach (var index in indices)
			_gltf.Mesh($"\"POSITION\":{position}", $",\"indices\":{index}");
		_gltf.Mesh($"\"POSITION\":{position}");

		var meshes = Read().Meshes;
		for (var i = 0; i < 3; i++)
			Assert.Equal([2u, 1, 0], meshes[i].Primitives[0].Indices);
		Assert.Null(meshes[3].Primitives[0].Indices);
	}

	[Fact]
	public void NormalisedTypes()
	{
		var position = _gltf.Floats(Corners);
		const string normalised = ",\"normalized\":true";
		// Three bytes per vertex would not lie on 4 bytes, as the format asks; the reader does not mind.
		var rgb = _gltf.Accessor<byte>([255, 0, 51, 0, 255, 0, 0, 0, 255], GltfBuilder.UByte, "VEC3", 3, normalised);
		var rgba = _gltf.Accessor<ushort>([65535, 0, 13107, 0, 0, 0, 0, 65535, 0, 0, 0, 0], GltfBuilder.UShort, "VEC4", 3, normalised);
		var bytes = _gltf.Accessor<byte>([0, 255, 51, 0, 255, 255], GltfBuilder.UByte, "VEC2", 3, normalised);
		var shorts = _gltf.Accessor<ushort>([0, 65535, 13107, 0, 65535, 65535], GltfBuilder.UShort, "VEC2", 3, normalised);
		var signed = _gltf.Accessor<sbyte>([127, 0, -128, 0, 127, 0, 0, 0, -127], GltfBuilder.Byte, "VEC3", 3, normalised);
		var signedShort = _gltf.Accessor<short>([32767, 0, -32768, 0, 32767, 0, 0, 0, -32767], GltfBuilder.Short, "VEC3", 3, normalised);
		_gltf.Mesh($"\"POSITION\":{position},\"COLOR_0\":{rgb},\"TEXCOORD_0\":{bytes},\"NORMAL\":{signed}");
		_gltf.Mesh($"\"POSITION\":{position},\"COLOR_0\":{rgba},\"TEXCOORD_0\":{shorts},\"NORMAL\":{signedShort}");
		_gltf.Mesh($"\"POSITION\":{position},\"COLOR_0\":{_gltf.Floats<Vector3>(new(.5f), new(0), new(1))}");

		var meshes = Read().Meshes;
		foreach (var primitive in new[] { meshes[0].Primitives[0], meshes[1].Primitives[0] })
		{
			Assert.Equal([new(0, 1), new(.2f, 0), new(1, 1)], primitive.Uvs);
			Assert.Equal([new(1, 0, -1), new(0, 1, 0), new(0, 0, -1)], primitive.Normals);
		}
		Assert.Equal([new(1, 0, .2f, 1), new(0, 1, 0, 1), new(0, 0, 1, 1)], meshes[0].Primitives[0].Colors);
		Assert.Equal([new(1, 0, .2f, 0), new(0, 0, 0, 1), new(0, 0, 0, 0)], meshes[1].Primitives[0].Colors);
		Assert.Equal([new(.5f, .5f, .5f, 1), new(0, 0, 0, 1), new(1, 1, 1, 1)], meshes[2].Primitives[0].Colors);
	}

	[Fact]
	public void TangentsAreRead()
	{
		Vector4[] tangents = [new(1, 0, 0, 1), new(1, 0, 0, -1), new(0, 1, 0, 1)];
		Assert.Equal(tangents, ReadPrimitive($"\"POSITION\":{_gltf.Floats(Corners)},\"TANGENT\":{_gltf.Floats(tangents)}").Tangents);
	}

	[Fact]
	public void InterleavedStride()
	{
		float[] vertices = [0, 0, 0, .1f, .2f, 1, 0, 0, .3f, .4f, 0, 1, 0, .5f, .6f];
		var view = _gltf.View(MemoryMarshal.AsBytes<float>(vertices), 20);
		var position = _gltf.AccessorOf($"\"bufferView\":{view},\"componentType\":5126,\"type\":\"VEC3\",\"count\":3");
		var uv = _gltf.AccessorOf($"\"bufferView\":{view},\"byteOffset\":12,\"componentType\":5126,\"type\":\"VEC2\",\"count\":3");
		var primitive = ReadPrimitive($"\"POSITION\":{position},\"TEXCOORD_0\":{uv}");
		Assert.Equal(Corners, primitive.Positions);
		Assert.Equal([new(.1f, .2f), new(.3f, .4f), new(.5f, .6f)], primitive.Uvs);
	}

	[Fact]
	public void SparseAccessor()
	{
		var (at, values) = (_gltf.View([0, 0, 2, 0]), _gltf.View(MemoryMarshal.AsBytes<Vector3>([new(5, 5, 5), new(6, 6, 6)])));
		var sparse = $$$""","sparse":{"count":2,"indices":{"bufferView":{{{at}}},"componentType":5123},"values":{"bufferView":{{{values}}}}}""";
		var onData = _gltf.Accessor(Corners, GltfBuilder.Float, "VEC3", 3, sparse);
		var onZeros = _gltf.AccessorOf($"\"componentType\":5126,\"type\":\"VEC3\",\"count\":3{sparse}");
		// The second index and value only, through the offsets of the sparse part.
		var offset = _gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":3,"sparse":{"count":1,"indices":{"bufferView":{{{at}}},"byteOffset":2,"componentType":5123},"values":{"bufferView":{{{values}}},"byteOffset":12}}""");
		foreach (var position in new[] { onData, onZeros, offset })
			_gltf.Mesh($"\"POSITION\":{position}");

		var meshes = Read().Meshes;
		Assert.Equal([new(5, 5, 5), new(1, 0, 0), new(6, 6, 6)], meshes[0].Primitives[0].Positions);
		Assert.Equal([new(5, 5, 5), new(0, 0, 0), new(6, 6, 6)], meshes[1].Primitives[0].Positions);
		Assert.Equal([new(0, 0, 0), new(0, 0, 0), new(6, 6, 6)], meshes[2].Primitives[0].Positions);
	}

	[Fact]
	public void AccessorOffsets()
	{
		_gltf.View([1, 2, 3, 4]);
		var view = _gltf.View(MemoryMarshal.AsBytes<Vector3>([new(9, 9, 9), .. Corners]));
		// Whole numbers may be written with a fraction of zero or an exponent.
		var position = _gltf.AccessorOf($"\"bufferView\":{view},\"byteOffset\":12.0,\"componentType\":5126,\"type\":\"VEC3\",\"count\":3e0");
		Assert.Equal(Corners, ReadPrimitive($"\"POSITION\":{position}").Positions);
	}

	[Fact]
	public void ValuesThatAreNoNumbersBecomeZero()
	{
		var position = _gltf.Floats<Vector3>(new(float.NaN, 1, 2), new(1, float.PositiveInfinity, 0), new(0, 1, 0));
		_gltf.Mesh($"\"POSITION\":{position}");
		var file = Read();
		Assert.Equal([new(0, 1, 2), new(1, 0, 0), new(0, 1, 0)], file.Meshes[0].Primitives[0].Positions);
		Assert.Contains("accessors[0]", Assert.Single(file.Warnings));
	}

	[Fact]
	public void PrimitivesShareWhatTheyBothUse()
	{
		var position = _gltf.Floats(Corners);
		_gltf.Mesh($"\"POSITION\":{position}");
		_gltf.Mesh($"\"POSITION\":{position}");
		var meshes = Read().Meshes;
		Assert.Same(meshes[0].Primitives[0].Positions, meshes[1].Primitives[0].Positions);
	}

	[Fact]
	public void StripsAndFansBecomeLists()
	{
		var position = _gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 1, 0), new(0, 2, 0));
		var turned = _gltf.Indices(4, 3, 2, 1);
		var attributes = $"\"POSITION\":{position}";
		_gltf.Mesh(attributes, ",\"mode\":5");
		_gltf.Mesh(attributes, ",\"mode\":6");
		_gltf.Mesh(attributes, $",\"mode\":5,\"indices\":{turned}");
		for (var mode = 0; mode < 4; mode++)
			_gltf.Mesh(attributes, $",\"mode\":{mode}");

		var file = Read();
		Assert.Equal([0u, 1, 2, 1, 3, 2, 2, 3, 4], file.Meshes[0].Primitives[0].Indices);
		Assert.Equal([1u, 2, 0, 2, 3, 0, 3, 4, 0], file.Meshes[1].Primitives[0].Indices);
		Assert.Equal([4u, 3, 2, 3, 1, 2], file.Meshes[2].Primitives[0].Indices);
		for (var mode = 0; mode < 4; mode++)
		{
			Assert.Empty(file.Meshes[3 + mode].Primitives);
			Assert.Contains($"meshes[{3 + mode}].primitives[0]", file.Warnings[mode]);
		}
		Assert.Equal(4, file.Warnings.Count);
	}

	[Fact]
	public void NodeMatrixIsTakenApart()
	{
		var rotation = Matrix4x4.CreateFromYawPitchRoll(.3f, -.5f, 1.1f);
		Matrix4x4[] matrices =
		[
			Matrix4x4.CreateScale(2, 3, 4) * rotation * Matrix4x4.CreateTranslation(5, 6, 7),
			Matrix4x4.CreateScale(2, -3, 4) * rotation * Matrix4x4.CreateTranslation(5, 6, 7),
			Matrix4x4.CreateScale(2e-5f) * rotation,
			Matrix4x4.CreateScale(2, 0, 3) * rotation,
			Matrix4x4.CreateScale(0, 2, 3) * rotation,
			Matrix4x4.CreateScale(2, 3, 0) * rotation,
			Matrix4x4.CreateScale(0, 0, 3) * rotation,
			Matrix4x4.CreateScale(0, 2, 0) * rotation,
			Matrix4x4.CreateScale(2, 0, 0) * rotation,
			Matrix4x4.CreateScale(0) * Matrix4x4.CreateTranslation(1, 2, 3),
		];
		foreach (var matrix in matrices)
			_gltf.Nodes.Add($$"""{"matrix":{{Numbers(matrix)}}}""");
		_gltf.Nodes.Add("""{"name":"caf\u00e9"}""");
		_gltf.Nodes.Add("""{"translation":[1,2,3],"rotation":[0,2,0,0],"scale":[1,-1,2]}""");
		// Slanted: not a translation, rotation and scale.
		_gltf.Nodes.Add("""{"matrix":[1,0,0,0, 1,1,0,0, 0,0,1,0, 1,2,3,1]}""");

		var file = Read();
		for (var n = 0; n < matrices.Length; n++)
		{
			var node = file.Nodes[n];
			Assert.Null(node.Name);
			Assert.Equal(1, node.Rotation.Length(), 1e-5f);
			var back = Matrix4x4.CreateScale(node.Scale) * Matrix4x4.CreateFromQuaternion(node.Rotation) * Matrix4x4.CreateTranslation(node.Translation);
			var tolerance = n == 2 ? 1e-9f : 1e-5f;
			for (var i = 0; i < 16; i++)
				Assert.Equal(matrices[n][i / 4, i % 4], back[i / 4, i % 4], tolerance);
		}
		Assert.True(file.Nodes[1].Scale.X * file.Nodes[1].Scale.Y * file.Nodes[1].Scale.Z < 0);

		var (plain, parts, slanted) = (file.Nodes[^3], file.Nodes[^2], file.Nodes[^1]);
		Assert.Equal("caf\u00e9", plain.Name);
		Assert.Equal((Vector3.Zero, Quaternion.Identity, Vector3.One), (plain.Translation, plain.Rotation, plain.Scale));
		Assert.Empty(plain.Children);
		Assert.Equal((new Vector3(1, 2, 3), new Quaternion(0, 1, 0, 0), new Vector3(1, -1, 2)), (parts.Translation, parts.Rotation, parts.Scale));

		Assert.Contains($"nodes[{file.Nodes.Count - 1}]", Assert.Single(file.Warnings));
		Assert.Equal(new(1, 2, 3), slanted.Translation);
		Assert.Equal(1, slanted.Rotation.Length(), 1e-5f);
	}

	[Fact]
	public void MatrixThatProjectsWarns()
	{
		_gltf.Nodes.Add("""{"matrix":[1,0,0,0, 0,1,0,0, 0,0,1,0, 5,6,7,1]}""");
		_gltf.Nodes.Add("""{"matrix":[1,0,0,1, 0,1,0,0, 0,0,1,0, 0,0,0,1]}""");
		_gltf.Nodes.Add("""{"matrix":[1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,2]}""");
		_gltf.Nodes.Add("""{"matrix":[0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,2]}""");
		var warnings = Read().Warnings;
		Assert.Equal(3, warnings.Count);
		for (var i = 0; i < 3; i++)
			Assert.StartsWith($"nodes[{i + 1}]", warnings[i]);
	}

	private static string Numbers(Matrix4x4 m) =>
		$"[{string.Join(',', Enumerable.Range(0, 16).Select(i => m[i / 4, i % 4].ToString("R", System.Globalization.CultureInfo.InvariantCulture)))}]";

	[Fact]
	public void SceneDefaults()
	{
		_gltf.Nodes.AddRange(["""{"children":[2]}""", "{}", "{}"]);
		var file = Read();
		Assert.Equal([0, 1], Assert.Single(file.Scenes).Nodes);
		Assert.Equal(0, file.DefaultScene);
		Assert.Equal([2], file.Nodes[0].Children);

		_gltf.Scenes.AddRange(["""{"nodes":[0,1]}""", """{"name":"second","nodes":[1]}""", "{}"]);
		file = Read();
		Assert.Equal(0, file.DefaultScene);
		Assert.Equal([0, 1], file.Scenes[0].Nodes);
		Assert.Equal([1], file.Scenes[1].Nodes);
		Assert.Empty(file.Scenes[2].Nodes);

		_gltf.Root.Add("\"scene\":1");
		Assert.Equal(1, Read().DefaultScene);
	}

	[Fact]
	public void MaterialDefaults()
	{
		_gltf.Images.Add("""{"uri":"data:image/png;base64,AQI="}""");
		_gltf.Samplers.Add("""{"magFilter":9728,"minFilter":9987,"wrapS":33071,"wrapT":33648}""");
		_gltf.Textures.AddRange(["""{"source":0,"name":"bark","sampler":0}""", """{"source":0}""", """{"source":0}""", """{"source":0}""", "{}"]);
		_gltf.Materials.Add("{}");
		_gltf.Materials.Add("""{"doubleSided":true,"alphaMode":"MASK"}""");
		_gltf.Materials.Add("""
			{"alphaMode":"BLEND","alphaCutoff":0.25,"emissiveFactor":[1,2,3],
			"pbrMetallicRoughness":{"baseColorFactor":[0.1,0.2,0.3,0.4],"metallicFactor":0.5,"roughnessFactor":0.6,"baseColorTexture":{"index":0},"metallicRoughnessTexture":{"index":1}},
			"normalTexture":{"index":2,"scale":0.7},"occlusionTexture":{"index":3,"strength":0.8},"emissiveTexture":{"index":4}}
			""");

		var file = Read();
		var plain = file.Materials[0];
		Assert.Equal((Vector4.One, 1f, 1f, Vector3.Zero, 1f), (plain.BaseColor, plain.Metallic, plain.Roughness, plain.Emissive, plain.EmissiveStrength));
		Assert.Equal((GltfAlphaMode.Opaque, false, false), (plain.AlphaMode, plain.DoubleSided, plain.Unlit));
		Assert.True(plain is { BaseColorTexture: null, MetallicRoughnessTexture: null, NormalTexture: null, OcclusionTexture: null, EmissiveTexture: null });

		Assert.Equal((GltfAlphaMode.Mask, .5f, true), (file.Materials[1].AlphaMode, file.Materials[1].AlphaCutoff, file.Materials[1].DoubleSided));

		var full = file.Materials[2];
		Assert.Equal((GltfAlphaMode.Blend, .25f), (full.AlphaMode, full.AlphaCutoff));
		Assert.Equal((new Vector4(.1f, .2f, .3f, .4f), .5f, .6f, new Vector3(1, 2, 3)), (full.BaseColor, full.Metallic, full.Roughness, full.Emissive));
		Assert.Equal((0, 1, 2, 3, 4), (full.BaseColorTexture!.Texture, full.MetallicRoughnessTexture!.Texture, full.NormalTexture!.Texture, full.OcclusionTexture!.Texture, full.EmissiveTexture!.Texture));
		Assert.Equal((.7f, .8f), (full.NormalScale, full.OcclusionStrength));
		Assert.Equal((Vector2.Zero, 0f, Vector2.One), (full.BaseColorTexture.Offset, full.BaseColorTexture.Rotation, full.BaseColorTexture.Scale));

		var bark = file.Textures[0];
		Assert.Equal(("bark", GltfFilter.Nearest, GltfFilter.LinearMipmapLinear, GltfWrap.ClampToEdge, GltfWrap.MirroredRepeat), (bark.Name, bark.MagFilter!.Value, bark.MinFilter!.Value, bark.WrapS, bark.WrapT));
		Assert.Equal((null, null, GltfWrap.Repeat, GltfWrap.Repeat), (file.Textures[1].MagFilter, file.Textures[1].MinFilter, file.Textures[1].WrapS, file.Textures[1].WrapT));
		Assert.Null(file.Textures[4].Image);
	}

	[Fact]
	public void Extensions()
	{
		_gltf.Root.Add("""
			"extensionsUsed":["KHR_lights_punctual","KHR_materials_unlit","KHR_materials_emissive_strength","KHR_texture_transform"],
			"extensionsRequired":["KHR_lights_punctual","KHR_materials_unlit","KHR_materials_emissive_strength","KHR_texture_transform"],
			"extensions":{"KHR_lights_punctual":{"lights":[
				{"type":"directional","name":"sun","color":[1,0.5,0],"intensity":3},
				{"type":"point","range":7},
				{"type":"spot","spot":{"innerConeAngle":0.1,"outerConeAngle":0.2}},
				{"type":"spot","spot":{}}]}}
			""");
		_gltf.Nodes.Add("""{"extensions":{"KHR_lights_punctual":{"light":2}}}""");
		_gltf.Textures.Add("{}");
		_gltf.Materials.Add("""
			{"extensions":{"KHR_materials_unlit":{},"KHR_materials_emissive_strength":{"emissiveStrength":5}},
			"pbrMetallicRoughness":{"baseColorTexture":{"index":0,"texCoord":1,"extensions":{"KHR_texture_transform":{"offset":[0.1,0.2],"rotation":0.3,"scale":[2,3],"texCoord":0}}}}}
			""");

		var file = Read();
		Assert.Empty(file.Warnings);
		var (sun, point, spot, wide) = (file.Lights[0], file.Lights[1], file.Lights[2], file.Lights[3]);
		Assert.Equal(("sun", GltfLightType.Directional, new Vector3(1, .5f, 0), 3f, null), (sun.Name, sun.Type, sun.Color, sun.Intensity, sun.Range));
		Assert.Equal((GltfLightType.Point, Vector3.One, 1f, 7f), (point.Type, point.Color, point.Intensity, point.Range!.Value));
		Assert.Equal((GltfLightType.Spot, .1f, .2f), (spot.Type, spot.InnerConeAngle, spot.OuterConeAngle));
		Assert.Equal((0f, MathF.PI / 4), (wide.InnerConeAngle, wide.OuterConeAngle));
		Assert.Equal(2, file.Nodes[0].Light);
		var material = file.Materials[0];
		Assert.Equal((true, 5f), (material.Unlit, material.EmissiveStrength));
		Assert.Equal((new Vector2(.1f, .2f), .3f, new Vector2(2, 3)), (material.BaseColorTexture!.Offset, material.BaseColorTexture.Rotation, material.BaseColorTexture.Scale));

		_gltf.Root[0] = """ "extensionsUsed":["KHR_materials_ior"],"extensions":{"KHR_lights_punctual":{"lights":[{"type":"point"},{"type":"point"},{"type":"point"}]}}""";
		Assert.Contains("KHR_materials_ior", Assert.Single(Read().Warnings));

		_gltf.Root[0] = """ "extensionsUsed":["KHR_draco_mesh_compression"],"extensionsRequired":["KHR_draco_mesh_compression"]""";
		var e = Assert.Throws<InvalidDataException>(() => { Read(); });
		Assert.StartsWith("model.glb: extensionsRequired", e.Message);
		Assert.Contains("KHR_draco_mesh_compression", e.Message);
	}

	[Fact]
	public void Cameras()
	{
		_gltf.Cameras.Add("""{"name":"eye","type":"perspective","perspective":{"yfov":0.8,"znear":0.1}}""");
		_gltf.Cameras.Add("""{"type":"perspective","perspective":{"yfov":0.8,"aspectRatio":1.5,"znear":0.1,"zfar":50}}""");
		_gltf.Cameras.Add("""{"type":"orthographic","orthographic":{"xmag":4,"ymag":5,"znear":0,"zfar":60}}""");
		_gltf.Nodes.Add("""{"camera":2}""");

		var file = Read();
		var (eye, wide, flat) = (file.Cameras[0], file.Cameras[1], file.Cameras[2]);
		Assert.Equal(("eye", false, .8f, null, .1f, null), (eye.Name, eye.Orthographic, eye.YFov, eye.AspectRatio, eye.ZNear, eye.ZFar));
		Assert.Equal((1.5f, 50f), (wide.AspectRatio!.Value, wide.ZFar!.Value));
		Assert.Equal((true, 4f, 5f, 0f, 60f), (flat.Orthographic, flat.XMag, flat.YMag, flat.ZNear, flat.ZFar!.Value));
		Assert.Equal(2, file.Nodes[0].Camera);
	}

	[Fact]
	public void AnimationsAndSkinsWarnOnce()
	{
		_gltf.Root.Add("\"animations\":[{},{}],\"skins\":[{},{}]");
		var warnings = Read().Warnings;
		Assert.Equal(2, warnings.Count);
		Assert.Contains("animations", warnings[0]);
		Assert.Contains("skins", warnings[1]);
	}

	[Fact]
	public void MorphTargetsWarnOnce()
	{
		var position = _gltf.Floats(Corners);
		_gltf.Mesh($"\"POSITION\":{position}", ",\"targets\":[{}]");
		_gltf.Mesh($"\"POSITION\":{position}", ",\"targets\":[{}]");
		Assert.Contains("morph", Assert.Single(Read().Warnings));
	}

	[Fact]
	public void SecondColorsWarnAndAreLeftOut()
	{
		var (position, first, second) = (_gltf.Floats(Corners), _gltf.Floats<Vector4>(new(.1f), new(.2f), new(.3f)), _gltf.Floats<Vector4>(new(.7f), new(.8f), new(.9f)));
		for (var i = 0; i < 2; i++)
			_gltf.Mesh($"\"POSITION\":{position},\"COLOR_0\":{first},\"COLOR_1\":{second}");
		var file = Read();
		Assert.Equal([new(.1f), new(.2f), new(.3f)], file.Meshes[0].Primitives[0].Colors);
		Assert.Equal("COLOR_1 is not read, only COLOR_0", Assert.Single(file.Warnings));
	}

	[Fact]
	public void SecondUvsWarnAndAreLeftOut()
	{
		var (position, first, second) = (_gltf.Floats(Corners), _gltf.Floats<Vector2>(new(0), new(.1f), new(.2f)), _gltf.Floats<Vector2>(new(.7f), new(.8f), new(.9f)));
		for (var i = 0; i < 2; i++)
			_gltf.Mesh($"\"POSITION\":{position},\"TEXCOORD_0\":{first},\"TEXCOORD_1\":{second}");
		var file = Read();
		Assert.Equal([new(0), new(.1f), new(.2f)], file.Meshes[0].Primitives[0].Uvs);
		Assert.Contains("TEXCOORD_1", Assert.Single(file.Warnings));

		_gltf.Meshes.Clear();
		_gltf.Mesh($"\"POSITION\":{position},\"TEXCOORD_2\":{second}");
		Assert.Contains("TEXCOORD_2", Assert.Single(Read().Warnings));

		_gltf.Meshes.Clear();
		_gltf.Textures.Add("{}");
		_gltf.Materials.Add("""{"occlusionTexture":{"index":0,"texCoord":1},"emissiveTexture":{"index":0,"extensions":{"KHR_texture_transform":{"texCoord":2}}},"normalTexture":{"index":0}}""");
		file = Read();
		Assert.True(file.Materials[0] is { OcclusionTexture: null, EmissiveTexture: null, NormalTexture: not null });
		Assert.Equal(2, file.Warnings.Count);
		Assert.Contains("materials[0].occlusionTexture", file.Warnings[0]);
		Assert.Contains("materials[0].emissiveTexture", file.Warnings[1]);
	}
}
