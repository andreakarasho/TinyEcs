using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcsRender;

namespace TinyEcs.Bevy.Render.Tests;

public sealed class GltfDamageTests : IDisposable
{
	private readonly GltfBuilder _gltf = new();

	public void Dispose() => _gltf.Dispose();

	/// <summary>The file must be refused with a message that starts with its name and holds <paramref name="place"/>.</summary>
	private static void Refused(string path, string place)
	{
		var e = Assert.Throws<InvalidDataException>(() => GltfFile.Read(path));
		Assert.StartsWith($"{Path.GetFileName(path)}: ", e.Message);
		Assert.Contains(place, e.Message);
	}

	private void Refused(string place) => Refused(_gltf.WriteGlb(), place);

	private void RefusedBytes(byte[] bytes, string place) => Refused(_gltf.Write("damaged.glb", bytes), place);

	private void RefusedJson(string json, string place) => Refused(_gltf.Write("damaged.gltf", Encoding.UTF8.GetBytes(json)), place);

	private int Triangle() => _gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));

	/// <summary>The message starts with the name of the file and holds <paramref name="place"/>, for what is found when the assets are made. Nothing is added.</summary>
	private void RefusedAsModel(string place)
	{
		var (images, meshes, materials) = (new Assets<Image>(), new Assets<Mesh>(), new Assets<StandardMaterial>());
		var (clips, graphs) = (new Assets<AnimationClip>(), new Assets<AnimationGraph>());
		var e = Assert.Throws<InvalidDataException>(() => Gltf.Gltf.FromFile(_gltf.WriteGlb(), images, meshes, materials, clips, graphs));
		Assert.StartsWith("model.glb: ", e.Message);
		Assert.Contains(place, e.Message);
		Assert.Equal((0, 0, 0, 0, 0), (images.Count, meshes.Count, materials.Count, clips.Count, graphs.Count));
	}

	/// <summary>A small file that uses most of what is read.</summary>
	private byte[] GoodGlb()
	{
		var (position, index) = (Triangle(), _gltf.Indices(0, 1, 2));
		var uv = _gltf.Accessor<ushort>([0, 0, 65535, 0, 0, 65535], GltfBuilder.UShort, "VEC2", 3, ",\"normalized\":true");
		var (at, values) = (_gltf.View([1]), _gltf.View(new byte[12]));
		var joints = _gltf.Accessor<byte>([0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0], GltfBuilder.UByte, "VEC4", 3);
		var weights = _gltf.Accessor<ushort>([65535, 9, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0], GltfBuilder.UShort, "VEC4", 3, ",\"normalized\":true");
		var sparse = _gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":3,"sparse":{"count":1,"indices":{"bufferView":{{{at}}},"componentType":5121},"values":{"bufferView":{{{values}}}}}""");
		var picture = Path.Combine(_gltf.Folder, "picture.png");
		Png.Write(picture, new byte[4 * 4 * 4], 4);
		_gltf.Images.Add($$"""{"mimeType":"image/png","bufferView":{{_gltf.View(File.ReadAllBytes(picture))}}}""");
		_gltf.Images.Add($$"""{"mimeType":"image/jpeg","bufferView":{{_gltf.View(DamagedPictures.Jpeg)}}}""");
		_gltf.Samplers.Add("""{"magFilter":9728,"wrapS":33071}""");
		_gltf.Textures.Add("""{"source":0,"sampler":0}""");
		_gltf.Textures.Add("""{"source":1}""");
		_gltf.Materials.Add("""{"name":"m","alphaMode":"MASK","pbrMetallicRoughness":{"baseColorTexture":{"index":0},"baseColorFactor":[1,1,1,1]},"normalTexture":{"index":0},"emissiveTexture":{"index":1}}""");
		_gltf.Meshes.Add($$$"""
			{"weights":[0,0.5],"extras":{"targetNames":["smile","blink"]},"primitives":[{"attributes":{"POSITION":{{{position}}},"NORMAL":{{{sparse}}},"TEXCOORD_0":{{{uv}}},"JOINTS_0":{{{joints}}},"WEIGHTS_0":{{{weights}}}},
			"indices":{{{index}}},"material":0,"targets":[{"POSITION":{{{position}}},"NORMAL":{{{sparse}}}},{"POSITION":{{{sparse}}},"TANGENT":{{{position}}}}]}]}
			""");
		_gltf.Mesh($"\"POSITION\":{position}", ",\"mode\":5");
		_gltf.Skins.Add($$"""{"name":"bones","joints":[0,2],"inverseBindMatrices":{{_gltf.Floats(Matrix4x4.Identity, Matrix4x4.Identity)}}}""");
		_gltf.Skins.Add("""{"joints":[1]}""");
		var times = _gltf.Floats(0f, 1f, 2.5f);
		_gltf.Animations.Add($$"""
			{"name":"move","samplers":[{"input":{{times}},"output":{{_gltf.Floats(Vector3.Zero, Vector3.One, Vector3.UnitX)}}},{"input":{{times}},"interpolation":"CUBICSPLINE","output":{{_gltf.Floats([.. Enumerable.Repeat(Vector4.UnitW, 9)])}}},{"input":{{times}},"output":{{_gltf.Floats(0f, 1f, 1f, 0f, 0f, 0f)}}}],
			"channels":[{"sampler":0,"target":{"node":0,"path":"translation"} },{"sampler":0,"target":{"node":2,"path":"scale"} },{"sampler":1,"target":{"node":2,"path":"rotation"} },{"sampler":2,"target":{"node":1,"path":"weights"} }]}
			""");
		_gltf.Cameras.Add("""{"type":"perspective","perspective":{"yfov":0.8,"znear":0.1}}""");
		_gltf.Nodes.Add("""{"name":"root","children":[1,2],"rotation":[0,0,0,1]}""");
		_gltf.Nodes.Add("""{"mesh":0,"skin":0,"weights":[1,0],"matrix":[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]}""");
		_gltf.Nodes.Add("""{"mesh":1,"camera":0,"extensions":{"KHR_lights_punctual":{"light":0}}}""");
		_gltf.Scenes.Add("""{"nodes":[0]}""");
		_gltf.Root.Add("""  "scene":0,"extensions":{"KHR_lights_punctual":{"lights":[{"type":"spot","spot":{"outerConeAngle":0.5}}]}}""");
		return File.ReadAllBytes(_gltf.WriteGlb());
	}

	[Fact]
	public void EmptyFile() => RefusedBytes([], "neither");

	[Fact]
	public void NotJson()
	{
		RefusedJson("hello", "neither");
		RefusedJson("{\"asset\":", "neither");
		RefusedJson("[]", "not an object");
		RefusedJson("{}", "asset");
		RefusedJson("""{"asset":{"version":"2.0"},"nodes":{}}""", "nodes");
		RefusedJson("""{"asset":{"version":"2.0"},"nodes":[7]}""", "nodes[0]");
		RefusedJson("""{"asset":{"version":"2.0"},"nodes":[{"name":7}]}""", "nodes[0].name");
		RefusedJson(string.Concat(Enumerable.Repeat("[", 100_000)), "neither");
		// Half a surrogate pair cannot become a string, neither as a value nor as a name.
		RefusedJson("""{"asset":{"version":"2.0"},"nodes":[{"name":"\ud800"}]}""", "nodes[0].name");
		RefusedJson("""{"asset":{"version":"2.0"},"nodes":[{"\ud800":1}]}""", "nodes[0]");
	}

	[Fact]
	public void WrongMagic()
	{
		var bytes = GoodGlb();
		bytes[3] = (byte)'X';
		RefusedBytes(bytes, "neither");
	}

	[Fact]
	public void TruncatedGlb()
	{
		var bytes = GoodGlb();
		foreach (var length in new[] { 4, 11, 12, 19, 20, 100, bytes.Length - 1 })
			RefusedBytes(bytes[..length], "GLB");
	}

	[Fact]
	public void ChunkLongerThanTheFile()
	{
		var bytes = GoodGlb();
		BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), uint.MaxValue);
		RefusedBytes(bytes, "GLB chunk 0");
	}

	[Fact]
	public void FirstChunkIsNotJson()
	{
		var bytes = GoodGlb();
		bytes[16] = (byte)'X';
		RefusedBytes(bytes, "GLB chunk 0");
	}

	[Fact]
	public void Version1()
	{
		var bytes = GoodGlb();
		bytes[4] = 1;
		RefusedBytes(bytes, "version 1");
		RefusedJson("""{"asset":{"version":"1.0"}}""", "asset");
		RefusedJson("""{"asset":{"version":"2.5","minVersion":"2.1"}}""", "asset");
	}

	[Fact]
	public void BufferShorterThanDeclared()
	{
		Triangle();
		_gltf.StatedLength = 100;
		Refused("buffers[0]");
		Refused(_gltf.WriteGltf(), "buffers[0]");
		Refused(_gltf.WriteGltf(null), "buffers[0]");
		RefusedJson("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4}]}""", "buffers[0]");
		RefusedJson("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4,"uri":"data:;base64,####"}]}""", "buffers[0]");
		RefusedJson("""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4,"uri":"data:,abcd"}]}""", "buffers[0]");
	}

	[Fact]
	public void ViewBeyondItsBuffer()
	{
		Triangle();
		_gltf.Views[0] = """{"buffer":0,"byteOffset":2147483647,"byteLength":2147483647}""";
		Refused("bufferViews[0]");
		_gltf.Views[0] = """{"buffer":1,"byteLength":4}""";
		Refused("bufferViews[0].buffer");
		_gltf.Views[0] = """{"buffer":0,"byteLength":36,"byteStride":0}""";
		Refused("bufferViews[0].byteStride");
	}

	[Fact]
	public void AccessorBeyondItsView()
	{
		var view = _gltf.View(new byte[36]);
		_gltf.Mesh("\"POSITION\":0");
		_gltf.AccessorOf($"\"bufferView\":{view},\"componentType\":5126,\"type\":\"VEC3\",\"count\":4");
		Refused("accessors[0]");
		_gltf.Accessors[0] = $$"""{"bufferView":{{view}},"byteOffset":4,"componentType":5126,"type":"VEC3","count":3}""";
		Refused("accessors[0]");
		_gltf.Accessors[0] = $$$$"""{"componentType":5126,"type":"VEC3","count":3,"sparse":{"count":3,"indices":{"bufferView":{{{{view}}}},"byteOffset":34,"componentType":5121},"values":{"bufferView":{{{{view}}}}}}}""";
		Refused("accessors[0].sparse.indices");
		_gltf.Accessors[0] = $$$$"""{"componentType":5126,"type":"VEC3","count":3,"sparse":{"count":3,"indices":{"bufferView":{{{{view}}}},"componentType":5121},"values":{"bufferView":{{{{view}}}},"byteOffset":12}}}""";
		Refused("accessors[0].sparse.values");
	}

	[Fact]
	public void SparseIndexBeyondItsAccessor()
	{
		var view = _gltf.View([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
		_gltf.Mesh("\"POSITION\":0");
		_gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":3,"sparse":{"count":1,"indices":{"bufferView":{{{view}}},"componentType":5121},"values":{"bufferView":{{{view}}}}}""");
		Refused("accessors[0].sparse");
	}

	[Fact]
	public void StrideBelowTheElement()
	{
		var view = _gltf.View(new byte[64], 8);
		_gltf.Mesh("\"POSITION\":0");
		_gltf.AccessorOf($"\"bufferView\":{view},\"componentType\":5126,\"type\":\"VEC3\",\"count\":3");
		Refused("accessors[0]");
	}

	[Fact]
	public void CountThatOverflows()
	{
		var view = _gltf.View(new byte[64], 16);
		_gltf.Mesh("\"POSITION\":0");
		foreach (var count in new[] { "2147483647", "268435456", "4294967296", "1e300", "0", "-1", "1.5", "\"3\"" })
		{
			_gltf.Accessors.Clear();
			_gltf.AccessorOf($"\"bufferView\":{view},\"componentType\":5126,\"type\":\"VEC3\",\"count\":{count}");
			Refused("accessors[0]");
		}
	}

	[Fact]
	public void AccessorOfTheWrongType()
	{
		_gltf.Mesh("\"POSITION\":0");
		var view = _gltf.View(new byte[64]);
		foreach (var type in new[] { "\"VEC2\"", "\"VEC4\"", "\"MAT4\"", "\"\"", "3" })
		{
			_gltf.Accessors.Clear();
			_gltf.AccessorOf($"\"bufferView\":{view},\"componentType\":5126,\"type\":{type},\"count\":3");
			Refused("accessors[0]");
		}
		_gltf.Accessors[0] = $$"""{"bufferView":{{view}},"componentType":5124,"type":"VEC3","count":3}""";
		Refused("accessors[0].componentType");

		// The array of the colour is not taken for the tangent, which needs four parts.
		_gltf.Accessors.Clear();
		_gltf.Meshes.Clear();
		var position = Triangle();
		_gltf.Mesh($"\"POSITION\":{position},\"COLOR_0\":{position}");
		_gltf.Mesh($"\"POSITION\":{position},\"TANGENT\":{position}");
		Refused("accessors[0]");
	}

	[Fact]
	public void NegativeOffset()
	{
		Triangle();
		_gltf.Mesh("\"POSITION\":0");
		var (view, accessor) = (_gltf.Views[0], _gltf.Accessors[0]);
		_gltf.Accessors[0] = """{"bufferView":0,"byteOffset":-12,"componentType":5126,"type":"VEC3","count":3}""";
		Refused("accessors[0].byteOffset");
		_gltf.Accessors[0] = accessor;
		_gltf.Views[0] = view.Replace("\"byteOffset\":0", "\"byteOffset\":-4");
		Refused("bufferViews[0].byteOffset");
	}

	[Fact]
	public void IndexBeyondTheVertices()
	{
		var (position, index) = (Triangle(), _gltf.Indices(0, 1, 3));
		var largest = _gltf.Accessor<uint>([0, 1, uint.MaxValue], GltfBuilder.UInt, "SCALAR", 3);
		foreach (var indices in new[] { index, largest })
		{
			_gltf.Meshes.Clear();
			_gltf.Mesh($"\"POSITION\":{position}", $",\"indices\":{indices}");
			Refused("meshes[0].primitives[0]");
		}
	}

	[Fact]
	public void IndicesThatMakeNoTriangles()
	{
		var (position, index) = (Triangle(), _gltf.Indices(0, 1));
		foreach (var mode in new[] { 4, 5, 6, 7 })
		{
			_gltf.Meshes.Clear();
			_gltf.Mesh($"\"POSITION\":{position}", $",\"mode\":{mode},\"indices\":{index}");
			Refused("meshes[0].primitives[0]");
		}
	}

	[Fact]
	public void AttributesOfDifferentLength()
	{
		var (position, uv) = (Triangle(), _gltf.Floats<Vector2>(new(0), new(1)));
		_gltf.Mesh($"\"POSITION\":{position},\"TEXCOORD_0\":{uv}");
		Refused("meshes[0].primitives[0].attributes");
	}

	[Fact]
	public void MissingPosition()
	{
		_gltf.Mesh($"\"NORMAL\":{Triangle()}");
		Refused("meshes[0].primitives[0]");
		_gltf.Meshes[0] = """{"primitives":[{}]}""";
		Refused("meshes[0].primitives[0]");
	}

	[Fact]
	public void ReferencesThatAreMissing()
	{
		_gltf.Nodes.Add("");
		foreach (var kind in new[] { "mesh", "camera", "extensions\":{\"KHR_lights_punctual\":{\"light" })
		{
			_gltf.Nodes[0] = $"{{\"{kind}\":0{(kind.Contains('{') ? "}}" : "")}}}";
			Refused("nodes[0]");
		}
		_gltf.Nodes.Clear();
		_gltf.Materials.Add("""{"normalTexture":{"index":0}}""");
		Refused("materials[0].normalTexture.index");
		_gltf.Materials.Clear();
		_gltf.Textures.Add("""{"source":0}""");
		Refused("textures[0].source");
		_gltf.Textures.Clear();
		_gltf.Root.Add("\"scene\":1");
		Refused("scene");
	}

	[Fact]
	public void NodeCycle()
	{
		_gltf.Nodes.AddRange(["{}", """{"children":[2]}""", """{"children":[1]}"""]);
		Refused("nodes[1]");
		_gltf.Nodes[2] = """{"children":[2]}""";
		_gltf.Nodes[1] = "{}";
		Refused("nodes[2]");
	}

	[Fact]
	public void NodeWithTwoParents()
	{
		_gltf.Nodes.AddRange(["""{"children":[2]}""", """{"children":[2]}""", "{}"]);
		Refused("nodes[2]");
		_gltf.Nodes[1] = "{}";
		_gltf.Nodes[0] = """{"children":[2,2]}""";
		Refused("nodes[2]");
	}

	[Fact]
	public void SceneOfAChildOrOfTheSameNodeTwice()
	{
		_gltf.Nodes.AddRange(["""{"children":[1]}""", "{}"]);
		_gltf.Scenes.Add("""{"nodes":[1]}""");
		Refused("scenes[0]");
		_gltf.Scenes[0] = """{"nodes":[0,0]}""";
		Refused("scenes[0]");
	}

	// Every node of a mesh spawns all of its primitives: a small file could ask for a million entities.
	[Fact]
	public void SceneOfTooManyEntitiesIsRefused()
	{
		void AddMesh(int primitives) => _gltf.Meshes.Add($$$"""{"primitives":[{{{string.Join(',', Enumerable.Repeat("""{"attributes":{"POSITION":0}}""", primitives))}}}]}""");
		Triangle();
		AddMesh(999);
		AddMesh(998);
		// 200 nodes of 1000 entities, one of them the parent of the others, less one for the root that Spawn adds.
		_gltf.Nodes.Add($$"""{"mesh":1,"children":[{{string.Join(',', Enumerable.Range(1, 199))}}]}""");
		_gltf.Nodes.AddRange(Enumerable.Repeat("""{"mesh":0}""", 199));
		_gltf.Nodes.Add("{}");
		_gltf.Scenes.AddRange(["""{"nodes":[200]}""", """{"nodes":[0]}"""]);
		Assert.Equal(2, GltfFile.Read(_gltf.WriteGlb()).Scenes.Count);

		_gltf.Scenes[1] = """{"nodes":[0,200]}""";
		Refused("scenes[1]: would spawn 200001 entities, and 200000 are the most");
		// All nodes are the scene of a file that has none.
		_gltf.Scenes.Clear();
		Refused("scenes[0]: would spawn 200001 entities");
	}

	[Fact]
	public void ChildThatIsMissing()
	{
		_gltf.Nodes.Add("""{"children":[1]}""");
		Refused("nodes[0].children");
		_gltf.Nodes[0] = """{"children":[-1]}""";
		Refused("nodes[0].children");
		_gltf.Nodes[0] = "{}";
		_gltf.Scenes.Add("""{"nodes":[5]}""");
		Refused("scenes[0].nodes");
	}

	[Fact]
	public void NumbersOutOfRange()
	{
		_gltf.Nodes.Add("");
		foreach (var node in new[] { """{"translation":[1e39,0,0]}""", """{"translation":[0,0]}""", """{"rotation":[0,0,0,0]}""", """{"rotation":[1e30,0,0,0]}""", """{"rotation":[1e-30,0,0,0]}""", """{"scale":[1,1,"1"]}""", """{"matrix":[1e30,0,0,0,0,1e30,0,0,0,0,1e30,0,0,0,0,1]}""" })
		{
			_gltf.Nodes[0] = node;
			Refused("nodes[0]");
		}
		_gltf.Nodes.Clear();
		_gltf.Cameras.Add("");
		foreach (var camera in new[]
		{
			"""{"type":"perspective","perspective":{"yfov":0,"znear":0.1}}""", """{"type":"perspective","perspective":{"yfov":1,"znear":0}}""", """{"type":"perspective","perspective":{"yfov":4,"znear":0.1}}""",
			"""{"type":"perspective","perspective":{"yfov":1,"znear":1,"zfar":1}}""", """{"type":"perspective","perspective":{"yfov":1,"znear":1,"aspectRatio":0}}""", """{"type":"perspective"}""", """{"type":"fisheye"}""",
			"""{"type":"orthographic","orthographic":{"xmag":1,"ymag":0,"znear":0,"zfar":1}}""", """{"type":"orthographic","orthographic":{"xmag":1,"ymag":1,"znear":0}}""",
		})
		{
			_gltf.Cameras[0] = camera;
			Refused("cameras[0]");
		}
		_gltf.Cameras.Clear();
		_gltf.Root.Add("");
		foreach (var light in new[] { "{}", """{"type":"area"}""", """{"type":"point","range":0}""", """{"type":"point","intensity":-1}""", """{"type":"spot","spot":{"innerConeAngle":0.5,"outerConeAngle":0.4}}""", """{"type":"spot","spot":{"outerConeAngle":3}}""" })
		{
			_gltf.Root[0] = $$$""" "extensions":{"KHR_lights_punctual":{"lights":[{{{light}}}]}}""";
			Refused("lights[0]");
		}
	}

	[Fact]
	public void DeepNodes()
	{
		const int depth = 100_000;
		for (var i = 1; i < depth; i++)
			_gltf.Nodes.Add($$"""{"children":[{{i}}]}""");
		_gltf.Nodes.Add("{}");
		var file = GltfFile.Read(_gltf.WriteGlb());
		Assert.Equal(depth, file.Nodes.Count);
		Assert.Equal([0], file.Scenes[0].Nodes);
	}

	[Fact]
	public void ZerosWithoutABufferView()
	{
		_gltf.Mesh("\"POSITION\":0");
		_gltf.AccessorOf("\"componentType\":5126,\"type\":\"VEC3\",\"count\":16777217");
		Refused("accessors[0]");
		_gltf.Accessors[0] = """{"componentType":5126,"type":"VEC3","count":3}""";
		Assert.Equal(new Vector3[3], GltfFile.Read(_gltf.WriteGlb()).Meshes[0].Primitives[0].Positions);
	}

	[Fact]
	public void ManyAccessorsOfTheSameDataAreRefused()
	{
		// 100 KB of file that would become 500 * 100 MB.
		for (var i = 0; i < 500; i++)
			_gltf.Mesh($"\"POSITION\":{_gltf.AccessorOf("\"componentType\":5126,\"type\":\"VEC3\",\"count\":8388606")}");
		var path = _gltf.WriteGlb();
		var before = GC.GetAllocatedBytesForCurrentThread();
		Refused(path, "accessors[");
		Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1L << 30);
	}

	[Fact]
	public void ManyBuffersOfTheSameFileAreRefused()
	{
		// Naming a file of 1 MB a thousand times does not explain 1000 MB of vertices.
		_gltf.Write("big.bin", new byte[1 << 20]);
		var buffers = string.Join(',', Enumerable.Repeat("""{"byteLength":1048576,"uri":"big.bin"}""", 1000));
		var accessors = string.Join(',', Enumerable.Repeat("""{"bufferView":0,"componentType":5126,"type":"VEC3","count":87381}""", 1000));
		var meshes = string.Join(',', Enumerable.Range(0, 1000).Select(i => $$$"""{"primitives":[{"attributes":{"POSITION":{{{i}}}}}]}"""));
		RefusedJson($$"""{"asset":{"version":"2.0"},"buffers":[{{buffers}}],"bufferViews":[{"buffer":0,"byteLength":1048576}],"accessors":[{{accessors}}],"meshes":[{{meshes}}]}""", "accessors[");
	}

	[Fact]
	public void TimeGrowsWithTheSizeOfTheFile()
	{
		// One thing of each kind that is long to look through, and many that use it. Looking again for each user would
		// take minutes.
		const int users = 20_000;
		var junk = string.Concat(Enumerable.Repeat(",\"a\":0", 100_000));
		string Long(string properties) => $"{{{properties}{junk}}}";
		string Many(string item) => string.Join(',', Enumerable.Repeat(item, users));

		var floats = _gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));
		var indices = _gltf.Indices(0, 1, 2);
		_gltf.Views[0] = Long(_gltf.Views[0][1..^1]);
		_gltf.Accessors[0] = Long(_gltf.Accessors[0][1..^1]);
		_gltf.Accessors[1] = Long(_gltf.Accessors[1][1..^1]);
		_gltf.Images.Add(Long("\"bufferView\":0"));
		_gltf.Images.Add(Many("""{"bufferView":0}"""));
		_gltf.Samplers.Add(Long("\"wrapS\":33071"));
		_gltf.Textures.Add(Long("\"source\":0"));
		_gltf.Textures.Add(Many("""{"sampler":0,"source":0}"""));
		_gltf.Materials.Add(Long("\"normalTexture\":{\"index\":0}"));
		_gltf.Materials.Add(Many("""{"normalTexture":{"index":0},"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}"""));
		// The positions are read as colours too, in turn.
		_gltf.Meshes.Add(Long($"\"primitives\":[{Many($"{{\"material\":0,\"indices\":{indices},\"attributes\":{{\"POSITION\":{floats},\"COLOR_0\":{floats},\"NORMAL\":{floats}}}}}")}]"));
		var (times, matrices) = (_gltf.Floats(0f, 1f, 2f), _gltf.Floats(Matrix4x4.Identity));
		foreach (var accessor in new[] { times, matrices })
			_gltf.Accessors[accessor] = Long(_gltf.Accessors[accessor][1..^1]);
		_gltf.Skins.Add(Long($"\"joints\":[0],\"inverseBindMatrices\":{matrices}"));
		_gltf.Skins.Add(Many($"{{\"joints\":[0],\"inverseBindMatrices\":{matrices}}}"));
		var channels = Enumerable.Range(0, users).Select(i => $$$"""{"sampler":0,"target":{"node":{{{i}}},"path":"scale"}}""");
		_gltf.Animations.Add($"{{\"samplers\":[{Long($"\"input\":{times},\"output\":{floats}")}],\"channels\":[{string.Join(',', channels)}]}}");
		_gltf.Animations.Add(Many($$$"""{"samplers":[{"input":{{{times}}},"output":{{{floats}}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"scale"}}]}"""));
		_gltf.Cameras.Add(Long("""  "type":"perspective","perspective":{"yfov":1,"znear":1}"""));
		_gltf.Root.Add($$$""" "extensions":{"KHR_lights_punctual":{"lights":[{{{Long("\"type\":\"point\"")}}}]}}""");
		_gltf.Nodes.Add(Long("\"mesh\":0,\"skin\":0"));
		_gltf.Nodes.Add(Many("""{"mesh":0,"skin":0,"camera":0,"extensions":{"KHR_lights_punctual":{"light":0}}}"""));
		_gltf.Scenes.Add(Many("""{"nodes":[0]}"""));
		var path = _gltf.WriteGlb();

		var time = Stopwatch.StartNew();
		var file = GltfFile.Read(path);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
		Assert.Equal((users + 1, users, users), (file.Textures.Count, file.Meshes[0].Primitives.Count, file.Scenes.Count));
		Assert.Equal((users + 1, users + 1, users), (file.Skins.Count, file.Animations.Count, file.Animations[0].Channels.Count));
		Assert.Equal(GltfWrap.ClampToEdge, file.Textures[^1].WrapS);
		var last = file.Meshes[0].Primitives[^1];
		Assert.Same(file.Meshes[0].Primitives[0].Positions, last.Positions);
		Assert.Same(file.Meshes[0].Primitives[0].Colors, last.Colors);
		Assert.Equal(new(1, 0, 0, 1), last.Colors![1]);
	}

	private (int Position, int Joints, int Weights) Skinned(byte joint = 0)
		=> (Triangle(), _gltf.Accessor([joint, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], GltfBuilder.UByte, "VEC4", 3), _gltf.Floats(Vector4.UnitX, Vector4.UnitX, Vector4.UnitX));

	[Fact]
	public void JointsAndWeightsThatDoNotFit()
	{
		var (position, joints, weights) = Skinned();
		var shorts = _gltf.Accessor<ushort>([1, 2, 3, 4, 0, 0, 0, 0, 0, 0, 0, 0], GltfBuilder.UShort, "VEC4", 3);
		var (fewJoints, fewWeights) = (_gltf.Accessor(new byte[8], GltfBuilder.UByte, "VEC4", 2), _gltf.Floats(Vector4.UnitX, Vector4.UnitX));
		var signed = _gltf.Accessor(new sbyte[12], GltfBuilder.Byte, "VEC4", 3);
		var wide = _gltf.Accessor(new uint[12], GltfBuilder.UInt, "VEC4", 3);
		var three = _gltf.Accessor(new byte[12], GltfBuilder.UByte, "VEC3", 3);
		_gltf.Mesh("");
		void Try(string attributes, string place)
		{
			_gltf.Meshes[0] = $$$"""{"primitives":[{"attributes":{"POSITION":{{{position}}}{{{attributes}}}}}]}""";
			Refused(place);
		}
		Try($",\"JOINTS_0\":{joints}", "meshes[0].primitives[0].attributes: has JOINTS_0 without WEIGHTS_0");
		Try($",\"WEIGHTS_0\":{weights}", "meshes[0].primitives[0].attributes: has WEIGHTS_0 without JOINTS_0");
		Try($",\"JOINTS_0\":{fewJoints},\"WEIGHTS_0\":{weights}", "3 POSITION and 2 JOINTS_0");
		Try($",\"JOINTS_0\":{joints},\"WEIGHTS_0\":{fewWeights}", "3 POSITION and 2 WEIGHTS_0");
		foreach (var wrong in new[] { weights, signed, wide })
			Try($",\"JOINTS_0\":{wrong},\"WEIGHTS_0\":{weights}", $"accessors[{wrong}].componentType");
		Try($",\"JOINTS_0\":{three},\"WEIGHTS_0\":{weights}", $"accessors[{three}]");
		Try($",\"JOINTS_0\":{joints},\"WEIGHTS_0\":{position}", $"accessors[{position}]");
		Try($",\"JOINTS_0\":99,\"WEIGHTS_0\":{weights}", "attributes.JOINTS_0");
		// One accessor as joints and as numbers.
		_gltf.Meshes[0] = $$$"""{"primitives":[{"attributes":{"POSITION":{{{position}}},"JOINTS_0":{{{shorts}}},"WEIGHTS_0":{{{shorts}}},"TANGENT":{{{shorts}}}}}]}""";
		var read = GltfFile.Read(_gltf.WriteGlb()).Meshes[0].Primitives[0];
		Assert.Equal([new(1, 2, 3, 4), default, default], read.Joints!);
		Assert.Equal([new(1, 2, 3, 4), default, default], read.JointWeights!);
		Assert.Same(read.JointWeights, read.Tangents);
	}

	[Fact]
	public void DamagedSkins()
	{
		_gltf.Nodes.AddRange(["{}", "{}"]);
		var one = _gltf.Floats(Matrix4x4.Identity);
		var (vectors, bytes) = (_gltf.Floats(new Vector4[8]), _gltf.Accessor(new byte[32], GltfBuilder.UByte, "MAT4", 2));
		_gltf.Skins.Add("");
		foreach (var (skin, place) in new[]
		{
			("{}", "skins[0]: has 0 joints"), ("""{"joints":[]}""", "skins[0]: has 0 joints"), ("""{"joints":[0,2]}""", "skins[0].joints"), ("""{"joints":[-1]}""", "skins[0].joints"),
			($"{{\"joints\":[{string.Join(',', Enumerable.Repeat(0, 65_537))}]}}", "skins[0]: has 65537 joints"),
			($$"""{"joints":[0,1],"inverseBindMatrices":{{one}}}""", "skins[0]: has 2 joints and 1 inverseBindMatrices"),
			("""{"joints":[0],"inverseBindMatrices":99}""", "skins[0].inverseBindMatrices"),
			($$"""{"joints":[0],"inverseBindMatrices":{{vectors}}}""", $"accessors[{vectors}]"), ($$"""{"joints":[0],"inverseBindMatrices":{{bytes}}}""", $"accessors[{bytes}].componentType"),
		})
		{
			_gltf.Skins[0] = skin;
			Refused(place);
		}
		_gltf.Skins[0] = $"{{\"joints\":[{string.Join(',', Enumerable.Repeat(1, 65_536))}]}}";
		Assert.Equal((65_536, 65_536), (GltfFile.Read(_gltf.WriteGlb()).Skins[0].Joints.Length, GltfFile.Read(_gltf.WriteGlb()).Skins[0].InverseBindposes.Length));
		_gltf.Nodes[1] = """{"skin":1}""";
		Refused("nodes[1].skin");
	}

	[Fact]
	public void JointThatTheSkinHasNot()
	{
		var (position, joints, weights) = Skinned(joint: 2);
		_gltf.Mesh($"\"POSITION\":{position},\"JOINTS_0\":{joints},\"WEIGHTS_0\":{weights}");
		_gltf.Nodes.AddRange(["{}", """{"mesh":0,"skin":0}""", """{"mesh":0,"skin":1}""", """{"mesh":0}"""]);
		_gltf.Skins.AddRange(["""{"joints":[0,1,2]}""", """{"joints":[0,1]}"""]);
		RefusedAsModel("nodes[2]: its mesh needs the joint 2, counted from 0, and skins[1] has 2");
		_gltf.Skins[1] = _gltf.Skins[0];
		Gltf.Gltf.FromFile(_gltf.WriteGlb(), new(), new(), new());

		// One that does not move the vertex does not count.
		_gltf.Skins[1] = """{"joints":[0]}""";
		_gltf.Meshes.Clear();
		_gltf.Mesh($"\"POSITION\":{position},\"JOINTS_0\":{_gltf.Accessor<byte>([0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], GltfBuilder.UByte, "VEC4", 3)},\"WEIGHTS_0\":{weights}");
		Gltf.Gltf.FromFile(_gltf.WriteGlb(), new(), new(), new());
	}

	[Fact]
	public void DamagedAnimations()
	{
		_gltf.Nodes.AddRange(["{}", "{}"]);
		var (times, vectors, rotations) = (_gltf.Floats(0f, 1f), _gltf.Floats(Vector3.One, Vector3.One), _gltf.Floats(Vector4.UnitW, Vector4.UnitW));
		var (back, same, below, none) = (_gltf.Floats(1f, 0f), _gltf.Floats(1f, 1f), _gltf.Floats(-1f, 1f), _gltf.Floats(0f, float.NaN));
		var (three, zero) = (_gltf.Floats(0f, 1f, 2f), _gltf.Floats(new Vector4[2]));
		_gltf.Animations.Add("");
		void Try(string sampler, string channel, string place)
		{
			_gltf.Animations[0] = $"{{\"samplers\":[{sampler}],\"channels\":[{channel}]}}";
			Refused(place);
		}
		string Sampler(int input, int output, string more = "") => $"{{\"input\":{input},\"output\":{output}{more}}}";
		string Channel(string path = "translation", string node = "0", string sampler = "0") => $$$"""{"sampler":{{{sampler}}},"target":{"node":{{{node}}},"path":"{{{path}}}"}}""";
		var good = Sampler(times, vectors);

		foreach (var input in new[] { back, same, below, none, three })
			Try(Sampler(input, vectors), Channel(), "animations[0].samplers[0]: ");
		Try(Sampler(times, zero), Channel("rotation"), "animations[0].samplers[0]: The rotation of key 0");
		Try(Sampler(times, vectors, ",\"interpolation\":\"CUBICSPLINE\""), Channel(), "animations[0].samplers[0]: ");
		Try(Sampler(times, vectors, ",\"interpolation\":\"BEZIER\""), Channel(), "animations[0].samplers[0]: has the unknown interpolation 'BEZIER'");
		Try(Sampler(times, rotations), Channel(), $"accessors[{rotations}]");
		Try(good, Channel("rotation"), $"accessors[{vectors}]");
		Try(Sampler(vectors, vectors), Channel(), $"accessors[{vectors}]");
		Try(Sampler(99, vectors), Channel(), "animations[0].samplers[0].input");
		Try(Sampler(times, 99), Channel(), "animations[0].samplers[0].output");
		Try($$"""{"output":{{vectors}}}""", Channel(), "animations[0].samplers[0]: has no input");
		Try($$"""{"input":{{times}}}""", Channel(), "animations[0].samplers[0]: has no output");
		Try(good, Channel(sampler: "1"), "animations[0].channels[0].sampler");
		Try(good, """{"target":{"node":0,"path":"scale"}}""", "animations[0].channels[0]: has no sampler");
		Try(good, """{"sampler":0}""", "animations[0].channels[0]: has no target");
		Try(good, Channel(node: "2"), "animations[0].channels[0].target.node");
		Try(good, Channel("colour"), "animations[0].channels[0].target: has the unknown path 'colour'");
		Try(good, """{"sampler":0,"target":{"node":0}}""", "animations[0].channels[0].target: has no path");
		Try($"{good},{good}", $"{Channel()},{Channel(node: "1")},{Channel("scale")},{Channel(sampler: "1")}", "animations[0].channels[3].target: is moved by another channel already");
		_gltf.Animations[0] = "7";
		Refused("animations[0]");
	}

	[Fact]
	public void DamagedTargets()
	{
		var (three, two) = (Triangle(), _gltf.Floats(Vector3.One, Vector3.One));
		var four = _gltf.Floats(new Vector4[3]);
		_gltf.Meshes.Add("");
		_gltf.Nodes.Add("""{"mesh":0}""");
		string Primitive(string targets) => $$"""{"attributes":{"POSITION":{{three}}},"targets":[{{targets}}]}""";
		void Try(string targets, string place)
		{
			_gltf.Meshes[0] = $"{{\"primitives\":[{Primitive(targets)}]}}";
			RefusedAsModel(place);
		}
		foreach (var name in new[] { "POSITION", "NORMAL", "TANGENT" })
		{
			Try($$"""{},{"{{name}}":{{two}}}""", $"meshes[0].primitives[0].targets[1]: has 2 {name}, and the mesh 3 POSITION");
			Try($$"""{"{{name}}":{{four}}}""", $"accessors[{four}]: has the type 'VEC4' instead of VEC3");
			Try($$"""{"{{name}}":99}""", $"meshes[0].primitives[0].targets[0].{name}");
		}
		Try("7", "meshes[0].primitives[0].targets[0]");
		_gltf.Meshes[0] = $$$"""{"primitives":[{"attributes":{"POSITION":{{{three}}}},"targets":{}}]}""";
		RefusedAsModel("meshes[0].primitives[0].targets");

		// One without any is allowed, and does not hide that two others differ.
		_gltf.Meshes[0] = $"{{\"primitives\":[{Primitive("{},{}")},{Primitive("")},{Primitive("{}")}]}}";
		RefusedAsModel("meshes[0].primitives[2]: has 1 morph targets, and one before it has 2");

		foreach (var (weights, count) in new[] { ("[1]", 2), ("[1,1,1]", 2), ("[]", 2), ("[1]", 0) })
		{
			var targets = string.Join(',', Enumerable.Repeat("{}", count));
			_gltf.Meshes[0] = $"{{\"primitives\":[{Primitive(targets)}],\"weights\":{weights}}}";
			RefusedAsModel($"meshes[0].weights: does not have {count} numbers");
			_gltf.Meshes[0] = $"{{\"primitives\":[{Primitive(targets)}]}}";
			_gltf.Nodes[0] = $"{{\"mesh\":0,\"weights\":{weights}}}";
			RefusedAsModel($"nodes[0].weights: does not have {count} numbers");
			_gltf.Nodes[0] = """{"mesh":0}""";
		}
		_gltf.Meshes[0] = $"{{\"primitives\":[{Primitive("{}")}],\"weights\":[\"a\"]}}";
		RefusedAsModel("meshes[0].weights");
	}

	[Fact]
	public void DamagedWeightCurves()
	{
		_gltf.Meshes.Add($$$"""{"primitives":[{"attributes":{"POSITION":{{{Triangle()}}}},"targets":[{},{}]}]}""");
		_gltf.Nodes.AddRange(["""{"mesh":0}""", "{}"]);
		var times = _gltf.Floats(0f, 1f);
		_gltf.Animations.Add("");
		void Try(int output, string place, int node = 0, string more = "")
		{
			_gltf.Animations[0] = $$$"""{"samplers":[{"input":{{{times}}},"output":{{{output}}}{{{more}}}}],"channels":[{"sampler":0,"target":{"node":{{{node}}},"path":"weights"}}]}""";
			RefusedAsModel(place);
		}
		int Values(int count) => _gltf.Floats(new float[count]);
		const string Spline = ",\"interpolation\":\"CUBICSPLINE\"";
		foreach (var node in new[] { 0, 1 })
		{
			Try(Values(5), "animations[0].samplers[0]: has 5 weights, which is no multiple of 2", node);
			Try(Values(1), "animations[0].samplers[0]: has 1 weights, which is no multiple of 2", node);
			Try(Values(8), "animations[0].samplers[0]: has 8 weights, which is no multiple of 6", node, Spline);
		}
		foreach (var count in new[] { 1, 3 })
		{
			Try(Values(2 * count), $"animations[0].channels[0]: moves {count} weights, and the mesh of nodes[0] has 2 morph targets");
			Try(Values(6 * count), $"animations[0].channels[0]: moves {count} weights, and the mesh of nodes[0] has 2 morph targets", more: Spline);
		}
		Try(_gltf.Floats(Vector3.One, Vector3.One), "has the type 'VEC3' instead of SCALAR");
	}

	/// <summary>What the file asks for must be refused before it is made.</summary>
	private void RefusedInLittleMemory(string place, long most = 200_000_000)
	{
		var before = GC.GetAllocatedBytesForCurrentThread();
		RefusedAsModel(place);
		var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.True(bytes < most, $"{bytes}");
	}

	[Fact]
	public void ThousandTargetsOfOneAccessor()
	{
		// 24 GB on the GPU.
		const int Count = 999_999;
		var zeros = _gltf.AccessorOf($"\"componentType\":5126,\"type\":\"VEC3\",\"count\":{Count}");
		var targets = string.Join(',', Enumerable.Repeat($"{{\"POSITION\":{zeros}}}", 1000));
		// A third of the vertices are in a triangle, which would drop the others from each target.
		var third = _gltf.Accessor([.. Enumerable.Range(0, Count / 3).Select(i => (uint)i)], GltfBuilder.UInt, "SCALAR", Count / 3);
		_gltf.Meshes.Add("");
		foreach (var more in new[] { "", $",\"NORMAL\":{zeros}", $"}},\"indices\":{third},\"x\":{{", $",\"NORMAL\":{zeros}}},\"indices\":{third},\"x\":{{" })
		{
			_gltf.Meshes[0] = $$"""{"primitives":[{"attributes":{"POSITION":{{zeros}}{{more}}},"targets":[{{targets}}]}]}""";
			RefusedInLittleMemory("meshes[0]: the meshes of the file would take too much memory");
		}
	}

	[Fact]
	public void SparseTargetsBeyondTheRoom()
	{
		// 200 MB each, from a few bytes, 12 in each of two meshes: 4.8 GB together, also with normals that would not be used.
		var (at, values) = (_gltf.View([1]), _gltf.View(new byte[12]));
		string Target(string name) => $"{{\"{name}\":{_gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":16777215,"sparse":{"count":1,"indices":{"bufferView":{{{at}}},"componentType":5121},"values":{"bufferView":{{{values}}}}}""")}}}";
		foreach (var name in new[] { "POSITION", "NORMAL" })
		{
			var position = _gltf.AccessorOf("\"componentType\":5126,\"type\":\"VEC3\",\"count\":16777215");
			_gltf.Meshes.Add($$"""{"primitives":[{"attributes":{"POSITION":{{position}}},"targets":[{{string.Join(',', Enumerable.Range(0, 12).Select(_ => Target(name)))}}]}]}""");
		}
		var time = Stopwatch.StartNew();
		RefusedInLittleMemory("meshes[1].primitives[0].targets[9]: the morph targets of the file would take too much memory", 1_000_000);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(2), $"{time.Elapsed}");
	}

	[Fact]
	public void WeightsOfManyNodesTakeRoom()
	{
		// 5 GB of weights, from a file of 400 KB.
		_gltf.Meshes.Add($$"""{"primitives":[{"attributes":{"POSITION":{{Triangle()}}},"targets":[{{string.Join(',', Enumerable.Repeat("{}", 60_000))}}]}]}""");
		_gltf.Nodes.AddRange(Enumerable.Repeat("""{"mesh":0}""", 20_000));
		RefusedAsModel("the weights of its morph targets would take too much memory");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WeightCurvesNeedAFileThatExplainsThem(bool hasOwnSamplers)
	{
		// One key with a million weights, for each of 1000 nodes. Each curve looks at all of its own, and a clip keeps the first key for each node.
		const int Users = 1000;
		_gltf.Nodes.AddRange(Enumerable.Repeat("{}", Users));
		var sampler = $$"""{"input":{{_gltf.Floats(0f)}},"output":{{_gltf.AccessorOf("\"componentType\":5126,\"type\":\"SCALAR\",\"count\":1000000")}}}""";
		var channels = Enumerable.Range(0, Users).Select(i => $$$"""{"sampler":{{{(hasOwnSamplers ? i : 0)}}},"target":{"node":{{{i}}},"path":"weights"}}""");
		_gltf.Animations.Add($"{{\"samplers\":[{string.Join(',', Enumerable.Repeat(sampler, hasOwnSamplers ? Users : 1))}],\"channels\":[{string.Join(',', channels)}]}}");
		RefusedInLittleMemory(hasOwnSamplers ? "animations[0].samplers[" : "animations[0].channels[");
	}

	[Fact]
	public void LongNamesOfTargetsAreReadOnce()
	{
		// Two meshes with the same name of 10 MB, and many primitives that ask whether they are the same.
		var primitives = string.Join(',', Enumerable.Repeat($$"""{"attributes":{"POSITION":{{Triangle()}}},"targets":[{}]}""", 20_000));
		var mesh = $$$"""{"extras":{"targetNames":["{{{new string('a', 10_000_000)}}}"]},"primitives":[{{{primitives}}}]}""";
		_gltf.Meshes.AddRange([mesh, mesh]);
		var path = _gltf.WriteGlb();
		var meshes = new Assets<Mesh>();
		var time = Stopwatch.StartNew();
		Gltf.Gltf.FromFile(path, new(), meshes, new());
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
		Assert.Equal(1, meshes.Count);
	}

	[Fact]
	public void SkinsWithoutMatricesNeedAFileThatExplainsThem()
	{
		// 26 MB of file that would become 800.
		_gltf.Nodes.Add("{}");
		_gltf.Skins.AddRange(Enumerable.Repeat($"{{\"joints\":[{string.Join(',', Enumerable.Repeat(0, 65_536))}]}}", 200));
		Refused("asks for more memory");
	}

	[Fact]
	public void KeysThatManyCurvesShareAreCheckedOnce()
	{
		const int Keys = 1_000_000, Users = 20_000;
		_gltf.Nodes.AddRange(Enumerable.Repeat("{}", Users));
		var times = _gltf.Floats([.. Enumerable.Range(0, Keys).Select(i => (float)i)]);
		var values = _gltf.AccessorOf($"\"componentType\":5126,\"type\":\"VEC3\",\"count\":{Keys}");
		var sampler = $$"""{"input":{{times}},"output":{{values}}}""";
		var channels = Enumerable.Range(0, Users).Select(i => $$$"""{"sampler":0,"target":{"node":{{{i}}},"path":"scale"}}""");
		_gltf.Animations.Add($"{{\"samplers\":[{sampler}],\"channels\":[{string.Join(',', channels)}]}}");
		var time = Stopwatch.StartNew();
		Assert.Equal(Users, GltfFile.Read(_gltf.WriteGlb()).Animations[0].Channels.Count);

		// With a sampler for each channel there is a curve for each, which would take minutes to check.
		channels = Enumerable.Range(0, Users).Select(i => $$$"""{"sampler":{{{i}}},"target":{"node":{{{i}}},"path":"scale"}}""");
		_gltf.Animations[0] = $"{{\"samplers\":[{string.Join(',', Enumerable.Repeat(sampler, Users))}],\"channels\":[{string.Join(',', channels)}]}}";
		Refused("animations[0].samplers[");
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
	}

	[Fact]
	public void LongNamesAreReadOnce()
	{
		// Below a name of 10 MB, whose path would be read again for each of the nodes.
		const int Nodes = 20_000;
		_gltf.Nodes.Add($$"""{"name":"{{new string('a', 10_000_000)}}","children":[{{string.Join(',', Enumerable.Range(1, Nodes))}}]}""");
		_gltf.Nodes.AddRange(Enumerable.Repeat("{}", Nodes));
		var (times, values) = (_gltf.Floats(0f, 1f), _gltf.Floats(Vector3.One, Vector3.One));
		_gltf.Animations.Add($$$"""{"samplers":[{"input":{{{times}}},"output":{{{values}}}}],"channels":[{"sampler":0,"target":{"node":{{{Nodes}}},"path":"scale"}}]}""");
		var path = _gltf.WriteGlb();
		var time = Stopwatch.StartNew();
		Assert.Single(Gltf.Gltf.FromFile(path, new(), new(), new(), new(), new()).Animations);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
	}

	[Fact]
	public void AbsolutePath()
	{
		var outside = _gltf.Write("outside.bin", new byte[4]).Replace('\\', '/');
		foreach (var uri in new[] { outside, Uri.EscapeDataString(outside), "/outside.bin", "//server/share/a.bin", @"\\\\server\\share\\a.bin", "%5C%5Cserver%5Cshare%5Ca.bin", "C:outside.bin", "a%00.bin" })
			RefusedJson($$"""{"asset":{"version":"2.0"},"buffers":[{"byteLength":4,"uri":"{{uri}}"}]}""", "buffers[0]");
	}

	[Fact]
	public void PathOutOfTheFolder()
	{
		var folder = Directory.CreateDirectory(Path.Combine(_gltf.Folder, "model")).FullName;
		_gltf.Write("secret.txt", [1]);
		// Starts with the name of the folder, and is beside it.
		Directory.CreateDirectory(folder + "2");
		_gltf.Write("model2/secret.txt", [1]);
		_gltf.Write("model/in.bin", [2, 3]);
		var model = Path.Combine(folder, "model.gltf");
		byte[] Json(string uri) => Encoding.UTF8.GetBytes($$"""{"asset":{"version":"2.0"},"images":[{"uri":"{{uri}}"}]}""");

		List<string> outside = ["../secret.txt", "%2e%2e%2fsecret.txt", "sub/../../secret.txt", "../model2/secret.txt", "..", ""];
		if (OperatingSystem.IsWindows())
			outside.Add(@"..\\secret.txt");
		foreach (var uri in outside)
		{
			var e = Assert.Throws<InvalidDataException>(() => GltfFile.Read(model, Json(uri)));
			Assert.StartsWith("model.gltf: images[0]: ", e.Message);
			Assert.Contains("lies outside the model's folder", e.Message);
		}

		// The folder may be written in any way, and paths may turn inside it.
		foreach (var path in new[] { model, Path.GetRelativePath(Environment.CurrentDirectory, model), Path.Combine(folder, "..", "model", "model.gltf") })
			foreach (var uri in new[] { "in.bin", "sub/../in.bin", "./in.bin" })
				Assert.Equal([2, 3], GltfFile.Read(path, Json(uri)).Images[0].Bytes.ToArray());

		// In the root of a drive, where the folder ends in a separator already, the file is looked for and not there.
		var root = Path.GetPathRoot(folder)!;
		Assert.ThrowsAny<IOException>(() => GltfFile.Read(Path.Combine(root, "model.gltf"), Json("tinyecs-none.bin")));
	}

	[Fact]
	public void PathThatIsTooLongNamesThePlace()
	{
		var e = Assert.ThrowsAny<IOException>(() => GltfFile.Read(Path.Combine(_gltf.Folder, "m.gltf"),
			Encoding.UTF8.GetBytes($$"""{"asset":{"version":"2.0"},"images":[{"uri":"{{new string('a', 40_000)}}"}]}""")));
		Assert.StartsWith("m.gltf: images[0]: ", e.Message);
	}

	[Fact]
	public void OneFileInManySpellingsIsReadOnce()
	{
		if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
			return;
		_gltf.Write("file.bin", new byte[100]);
		var resources = new GltfResources(Path.Combine(_gltf.Folder, "m.gltf"));
		foreach (var uri in new[] { "file.bin", "FILE.bin", "File.BIN" })
			Assert.Equal(100, resources.Read(default, uri).Length);
		Assert.Equal(100, resources.Size);
	}

	[Fact]
	public void FilesOverTheLimitAreRefused()
	{
		_gltf.Write("a.bin", new byte[60]);
		_gltf.Write("b.bin", new byte[41]);
		var resources = new GltfResources(Path.Combine(_gltf.Folder, "m.gltf"), 100);
		resources.Read(default, "a.bin");
		resources.Read(default, "a.bin");
		using var json = System.Text.Json.JsonDocument.Parse("{}");
		var e = Assert.Throws<InvalidDataException>(() => { resources.Read(new(json.RootElement, "buffers[1]"), "b.bin"); });
		Assert.StartsWith("buffers[1]: ", e.Message);
		Assert.Equal(60, resources.Size);
	}

	[Fact]
	public void UrlPath()
	{
		foreach (var uri in new[] { "http://localhost/a.png", "https://localhost/a.png", "file:///a.png", "FILE:a.png" })
			RefusedJson($$"""{"asset":{"version":"2.0"},"images":[{"uri":"{{uri}}"}]}""", "images[0]");
	}

	[Fact]
	public void TenThousandDamagedFiles()
	{
		var good = GoodGlb();
		var whole = Gltf.Gltf.From(GltfFile.Read("good.glb", good), "good.glb", new(), new(), new(), clips: new(), graphs: new());
		Assert.Equal((3, 2, 1), (whole.Images.Count, whole.Skins.Count, whole.Animations.Count));
		var digits = Enumerable.Range(0, good.Length).Where(at => char.IsAsciiDigit((char)good[at])).ToArray();
		var random = new Random(1234);
		var (read, refused, most) = (0, 0, 0L);
		var (images, meshes, materials) = (new Assets<Image>(), new Assets<Mesh>(), new Assets<StandardMaterial>());
		var (clips, graphs) = (new Assets<AnimationClip>(), new Assets<AnimationGraph>());
		var time = Stopwatch.StartNew();
		for (var i = 0; i < 10_000; i++)
		{
			var bytes = good.ToArray();
			if (random.Next(4) == 0)
				bytes = bytes[..random.Next(bytes.Length)];
			else
				for (var n = random.Next(1, 9); n > 0; n--)
					// Digit for digit in half of the files: they stay JSON, and get further.
					if (i % 2 == 0)
						bytes[digits[random.Next(digits.Length)]] = (byte)random.Next('0', '9' + 1);
					else
						bytes[random.Next(bytes.Length)] = (byte)random.Next(256);

			var before = GC.GetAllocatedBytesForCurrentThread();
			try
			{
				// Not through the disk: a virus scanner takes 3 ms for each new file.
				var file = GltfFile.Read("fuzz.glb", bytes);
				read++;
				Gltf.Gltf.From(file, "fuzz.glb", images, meshes, materials, clips: clips, graphs: graphs).Unload(images, meshes, materials, clips, graphs);
			}
			catch (InvalidDataException)
			{
				refused++;
			}
			catch (Exception e)
			{
				Assert.Fail($"File {i} threw {e}");
			}
			most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal((0, 0, 0, 0, 0), (images.Count, meshes.Count, materials.Count, clips.Count, graphs.Count));
		Assert.True(read > 100 && refused > 100, $"{read} read, {refused} refused");
		Assert.True(most < 1L << 30, $"{most} bytes for one file");
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(60), $"{time.Elapsed}");
	}
}
