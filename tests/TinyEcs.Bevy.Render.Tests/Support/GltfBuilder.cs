using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// Writes small glTF files into a temporary folder. Each list holds the JSON of its items, in the order of their
/// index; <see cref="View"/> and <see cref="Accessor{T}"/> add binary data and what describes it.
/// </summary>
internal sealed class GltfBuilder : IDisposable
{
	public const int Byte = 5120, UByte = 5121, Short = 5122, UShort = 5123, UInt = 5125, Float = 5126;

	public readonly string Folder = Directory.CreateTempSubdirectory("tinyecs-gltf-").FullName;
	public readonly List<string> Views = [], Accessors = [], Images = [], Samplers = [], Textures = [], Materials = [], Meshes = [], Skins = [], Cameras = [], Nodes = [], Animations = [], Scenes = [];
	/// <summary>Further properties of the root, such as <c>"scene": 1</c>.</summary>
	public readonly List<string> Root = [];
	public string Asset = """{"version":"2.0"}""";
	/// <summary>The length the file states for its buffer; null for the true one.</summary>
	public long? StatedLength;

	private readonly MemoryStream _data = new();

	/// <summary>Adds data as a buffer view and returns its index.</summary>
	public int View(ReadOnlySpan<byte> data, int? stride = null)
	{
		while (_data.Length % 4 != 0)
			_data.WriteByte(0);
		Views.Add($$"""{"buffer":0,"byteOffset":{{_data.Length}},"byteLength":{{data.Length}}{{(stride is { } s ? $",\"byteStride\":{s}" : "")}}}""");
		_data.Write(data);
		return Views.Count - 1;
	}

	/// <summary>Adds values as an accessor with a buffer view of its own and returns its index.</summary>
	public int Accessor<T>(T[] values, int componentType, string type, int count, string more = "") where T : unmanaged
	{
		var view = View(MemoryMarshal.AsBytes<T>(values));
		return AccessorOf($$""" "bufferView":{{view}},"componentType":{{componentType}},"type":"{{type}}","count":{{count}}{{more}} """);
	}

	/// <summary>Adds an accessor by its JSON properties and returns its index.</summary>
	public int AccessorOf(string properties)
	{
		Accessors.Add($"{{{properties}}}");
		return Accessors.Count - 1;
	}

	/// <summary>Adds an accessor of floats, one element per <typeparamref name="T"/>.</summary>
	public int Floats<T>(params T[] values) where T : unmanaged => Accessor(values, Float, Marshal.SizeOf<T>() switch { 4 => "SCALAR", 8 => "VEC2", 12 => "VEC3", 64 => "MAT4", _ => "VEC4" }, values.Length);

	/// <summary>Adds an accessor of indices.</summary>
	public int Indices(params ushort[] values) => Accessor(values, UShort, "SCALAR", values.Length);

	/// <summary>Adds a mesh of one primitive and returns its index.</summary>
	public int Mesh(string attributes, string more = "")
	{
		Meshes.Add($$"""{"primitives":[{"attributes":{{{attributes}}}{{more}}}]}""");
		return Meshes.Count - 1;
	}

	/// <summary>Adds an animation of one channel for each of <paramref name="moves"/>, from <paramref name="from"/> to <paramref name="to"/> in 1 second, along X.</summary>
	public void AddMoves(string name, params (int Node, float From, float To)[] moves)
	{
		var times = Floats(0f, 1f);
		var samplers = moves.Select(m => $"{{\"input\":{times},\"output\":{Floats<Vector3>(new(m.From, 0, 0), new(m.To, 0, 0))}}}").ToArray();
		var channels = moves.Select((m, i) => $$$"""{"sampler":{{{i}}},"target":{"node":{{{m.Node}}},"path":"translation"}}""");
		Animations.Add($$"""{"name":"{{name}}","samplers":[{{string.Join(',', samplers)}}],"channels":[{{string.Join(',', channels)}}]}""");
	}

	/// <summary>Writes one file with everything in it and returns its path.</summary>
	public string WriteGlb(string name = "model.glb")
	{
		var json = Encoding.UTF8.GetBytes(Json(null));
		var (jsonSize, dataSize) = ((json.Length + 3) & ~3, ((int)_data.Length + 3) & ~3);
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);
		writer.Write("glTF"u8);
		writer.Write(2);
		writer.Write(12 + 8 + jsonSize + 8 + dataSize);
		writer.Write(jsonSize);
		writer.Write("JSON"u8);
		writer.Write(json);
		writer.Write("   "u8[..(jsonSize - json.Length)]);
		writer.Write(dataSize);
		writer.Write("BIN\0"u8);
		writer.Write(_data.ToArray());
		writer.Write(new byte[dataSize - (int)_data.Length]);
		return Write(name, stream.ToArray());
	}

	/// <summary>Writes the JSON, and its buffer into the file that <paramref name="bufferUri"/> names; null puts it into the JSON.</summary>
	public string WriteGltf(string? bufferUri = "model.bin", string name = "model.gltf")
	{
		if (bufferUri is not null)
			Write(Uri.UnescapeDataString(bufferUri), _data.ToArray());
		return Write(name, Encoding.UTF8.GetBytes(Json(bufferUri ?? $"data:application/octet-stream;base64,{Convert.ToBase64String(_data.ToArray())}")));
	}

	/// <summary>Writes any file into the folder and returns its path.</summary>
	public string Write(string name, byte[] bytes)
	{
		var path = Path.Combine(Folder, name);
		File.WriteAllBytes(path, bytes);
		return path;
	}

	public void Dispose()
	{
		_data.Dispose();
		Directory.Delete(Folder, true);
	}

	private string Json(string? bufferUri)
	{
		List<string> parts = [$"\"asset\":{Asset}", .. Root];
		if (_data.Length > 0 || StatedLength is not null)
			parts.Add($$"""  "buffers":[{"byteLength":{{StatedLength ?? _data.Length}}{{(bufferUri is null ? "" : $",\"uri\":\"{bufferUri}\"")}}}]""");
		void Add(string name, List<string> items)
		{
			if (items.Count > 0)
				parts.Add($"\"{name}\":[{string.Join(',', items)}]");
		}
		Add("bufferViews", Views);
		Add("accessors", Accessors);
		Add("images", Images);
		Add("samplers", Samplers);
		Add("textures", Textures);
		Add("materials", Materials);
		Add("meshes", Meshes);
		Add("skins", Skins);
		Add("cameras", Cameras);
		Add("nodes", Nodes);
		Add("animations", Animations);
		Add("scenes", Scenes);
		return $"{{{string.Join(',', parts)}}}";
	}
}
