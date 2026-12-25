using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The bytes that a file names: beside it, or as data URIs.</summary>
/// <param name="path">The file.</param>
/// <param name="limit">The most bytes to read from files beside it, all together.</param>
/// <param name="reading">Gets the full path of each file beside it before it is read.</param>
internal sealed class GltfResources(string path, long limit = int.MaxValue, Action<string>? reading = null)
{
	private readonly string _folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
	// One file has as many names as its letters have cases, and must not be read once for each.
	private readonly Dictionary<string, byte[]> _files = new(IgnoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

	private static bool IgnoresCase => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

	/// <summary>Bytes read so far, a file that is named twice counted once.</summary>
	public long Size { get; private set; }

	/// <summary>All bytes of a file; what goes wrong is an <see cref="IOException"/>.</summary>
	public static byte[] ReadFile(string path)
	{
		try
		{
			return File.ReadAllBytes(path);
		}
		catch (UnauthorizedAccessException e)
		{
			throw new IOException(e.Message, e);
		}
	}

	/// <summary>
	/// The bytes of the <paramref name="uri"/> of <paramref name="owner"/>. It must lie in the folder of the file or below;
	/// links in there are followed, wherever they lead.
	/// </summary>
	public ReadOnlyMemory<byte> Read(GltfJson owner, string uri)
	{
		if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
			return Decode(owner, uri);

		var relative = Uri.UnescapeDataString(uri);
		// A colon starts a URL, a drive or a second stream of a file.
		if (relative.AsSpan().ContainsAny(':', '\0') || relative.StartsWith('/') || relative.StartsWith('\\'))
			throw owner.Fail($"'{uri}' is not a relative path");
		try
		{
			var full = Path.GetFullPath(Path.Combine(_folder, relative));
			// This also stops names such as CON, which older Windows turns into devices that may never answer.
			var inside = Path.EndsInDirectorySeparator(_folder) ? _folder : _folder + Path.DirectorySeparatorChar;
			if (!full.StartsWith(inside, IgnoresCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
				throw owner.Fail($"'{uri}' lies outside the model's folder");

			if (_files.TryGetValue(full, out var bytes))
				return bytes;
			reading?.Invoke(full);
			if (Size + new FileInfo(full).Length > limit)
				throw owner.Fail($"the files beside the model have more than {limit} bytes together");
			bytes = _files[full] = ReadFile(full);
			Size += bytes.Length;
			return bytes;
		}
		catch (IOException e)
		{
			throw new IOException($"{owner.Place}: {e.Message}", e);
		}
	}

	private static ReadOnlyMemory<byte> Decode(GltfJson owner, string uri)
	{
		var comma = uri.IndexOf(',');
		if (comma < 0 || !uri.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
			throw owner.Fail("has a data URI that is not base64");
		var text = uri.AsSpan(comma + 1);
		var bytes = new byte[text.Length / 4 * 3 + 3];
		if (!Convert.TryFromBase64Chars(text, bytes, out var length))
			throw owner.Fail("has a data URI that is damaged");
		return bytes.AsMemory(0, length);
	}
}

/// <summary>Reads the accessors of a file, each once. Nothing is allocated before its size is checked.</summary>
internal sealed class GltfAccessors
{
	private const int MaxZeros = 16_777_216;
	private static readonly int[] s_indexTypes = [5121, 5123, 5125], s_numberTypes = [5120, 5121, 5122, 5123, 5125, 5126];

	private readonly record struct View(ReadOnlyMemory<byte> Data, int? Stride);
	/// <summary>Four joints as they are read: whole numbers of four bytes.</summary>
	private readonly record struct FourIndices(uint A, uint B, uint C, uint D);

	/// <summary>What was read of an accessor is kept: searching its JSON again for each user takes time by users times properties.</summary>
	private sealed class Accessor(GltfJson json)
	{
		public readonly GltfJson Json = json;
		public string? Type;
		public Array? Values;
		/// <summary>The values of a VEC3 as colours with alpha.</summary>
		public Vector4[]? Colors;
		public VertexJoints[]? Joints;
		/// <summary>Of indices.</summary>
		public uint Largest;
		/// <summary>Whether some of its values were no numbers.</summary>
		public bool IsDamaged;
		/// <summary>Whether its vectors have their part of the room for morph targets.</summary>
		public bool IsTarget;
	}

	private readonly List<View> _views = [];
	private readonly List<Accessor> _accessors = [];
	private readonly Action<string> _warn;
	private long _allowance;
	/// <summary>The bytes that morph targets may still take.</summary>
	private long _targetRoom = Gltf.Room;

	/// <param name="root">The root of the JSON.</param>
	/// <param name="buffers">The buffers of the file.</param>
	/// <param name="size">The bytes of the file and of the buffers beside it.</param>
	/// <param name="warn">Takes a warning.</param>
	public GltfAccessors(GltfJson root, List<ReadOnlyMemory<byte>> buffers, long size, Action<string> warn)
	{
		_warn = warn;
		foreach (var item in root.Items("bufferViews"))
		{
			var buffer = buffers[item.RequiredIndex("buffer", buffers.Count)];
			var (offset, length) = (item.Int("byteOffset") ?? 0, item.RequiredInt("byteLength"));
			if ((long)offset + length > buffer.Length)
				throw item.Fail($"ends at {(long)offset + length}, and its buffer at {buffer.Length}");
			_views.Add(new(buffer.Slice(offset, length), item.Int("byteStride", 4, 252)));
		}
		foreach (var item in root.Items("accessors"))
			_accessors.Add(new(item));

		// Many accessors of the same bytes, or of none, could ask for any amount. Honest data grows most in a strip with
		// indices of one byte: to 4 bytes as an index, and to 12 as a triangle. Only morph targets grow more, as a sparse one
		// may move a few of many vertices: for them see AllowTarget.
		_allowance = (MaxZeros + size) * 16;
	}

	/// <summary>The accessor that <paramref name="attributes"/> has under <paramref name="name"/>; null when it has none.</summary>
	public Vector2[]? Vectors2(GltfJson attributes, string name) => Vectors<Vector2>(attributes, name, "VEC2");

	/// <inheritdoc cref="Vectors2"/>
	public Vector3[]? Vectors3(GltfJson attributes, string name) => Vectors<Vector3>(attributes, name, "VEC3");

	/// <inheritdoc cref="Vectors2"/>
	public Vector4[]? Vectors4(GltfJson attributes, string name) => Vectors<Vector4>(attributes, name, "VEC4");

	/// <summary>As <see cref="Vectors4"/>, with alpha 1 for colours without one.</summary>
	public Vector4[]? Colors(GltfJson attributes, string name) => Vectors<Vector4>(attributes, name, "VEC4", "VEC3");

	/// <inheritdoc cref="Vectors2"/>
	public float[]? Floats(GltfJson owner, string name) => Vectors<float>(owner, name, "SCALAR");

	/// <inheritdoc cref="Vectors2"/>
	public Quaternion[]? Rotations(GltfJson owner, string name) => Vectors<Quaternion>(owner, name, "VEC4");

	/// <summary>As <see cref="Vectors2"/>. By columns for vectors that are columns: the same order as by rows for vectors that are rows.</summary>
	public Matrix4x4[]? Matrices(GltfJson owner, string name) => Vectors<Matrix4x4>(owner, name, "MAT4");

	/// <inheritdoc cref="Vectors2"/>
	public VertexJoints[]? Joints(GltfJson attributes, string name)
	{
		if (attributes.Index(name, _accessors.Count) is not { } index)
			return null;
		var accessor = _accessors[index];
		if (accessor.Joints is null)
		{
			var wide = Read<FourIndices>(accessor, "VEC4", null);
			Allow(accessor.Json, wide.Length * (long)Unsafe.SizeOf<VertexJoints>());
			accessor.Joints = Array.ConvertAll(wide, j => new VertexJoints((ushort)j.A, (ushort)j.B, (ushort)j.C, (ushort)j.D));
			accessor.Values = null;
		}
		return accessor.Joints;
	}

	private T[]? Vectors<T>(GltfJson attributes, string name, string type, string? otherType = null) where T : unmanaged =>
		attributes.Index(name, _accessors.Count) is { } index ? Read<T>(_accessors[index], type, otherType) : null;

	/// <summary>The indices of a primitive, all below <paramref name="vertices"/>; null when it has none.</summary>
	public uint[]? Indices(GltfJson primitive, int vertices)
	{
		if (primitive.Index("indices", _accessors.Count) is not { } index)
			return null;
		var accessor = _accessors[index];
		var indices = Read<uint>(accessor, "SCALAR", null);
		if (accessor.Largest >= vertices)
			throw primitive.Fail($"has the index {accessor.Largest}, and {vertices} vertices");
		return indices;
	}

	/// <summary>The bytes of a whole view.</summary>
	public ReadOnlyMemory<byte> ViewData(GltfJson owner) => _views[owner.RequiredIndex("bufferView", _views.Count)].Data;

	/// <summary>To be called before <paramref name="bytes"/> are allocated for <paramref name="owner"/>.</summary>
	public void Allow(GltfJson owner, long bytes)
	{
		_allowance -= bytes;
		if (_allowance < 0 || bytes > int.MaxValue)
			throw owner.Fail("asks for more memory than the data of the file explains");
	}

	/// <summary>
	/// Sets room aside for what a morph target has under <paramref name="name"/>, once for each accessor. To be called for all targets of a file before the
	/// first is read, so that those that are too large together take nothing.
	/// </summary>
	public void AllowTarget(GltfJson target, string name)
	{
		if (target.Index(name, _accessors.Count) is not { } index || _accessors[index] is not { IsTarget: false } accessor)
			return;
		accessor.IsTarget = true;
		_targetRoom -= accessor.Json.RequiredInt("count", 1) * (long)Unsafe.SizeOf<Vector3>();
		if (_targetRoom < 0)
			throw target.Fail("the morph targets of the file would take too much memory");
	}

	private T[] Read<T>(Accessor source, string type, string? otherType) where T : unmanaged
	{
		var accessor = source.Json;
		var stated = source.Type ??= accessor.RequiredText("type");
		if (stated != type && stated != otherType)
			throw accessor.Fail($"has the type '{stated}' instead of {type}");
		if ((stated == otherType ? source.Colors : source.Values) is T[] done)
		{
			WarnOfDamage(source);
			return done;
		}

		var whole = typeof(T) == typeof(uint) || typeof(T) == typeof(FourIndices);
		// Joints are 16 bits at most, and whole numbers in a matrix would have gaps between its columns.
		var componentType = typeof(T) == typeof(FourIndices) ? ComponentType(accessor, [5121, 5123])
			: typeof(T) == typeof(Matrix4x4) ? ComponentType(accessor, [5126])
			: ComponentType(accessor, whole ? s_indexTypes : s_numberTypes);
		var format = new Format(componentType, accessor.Bool("normalized"), whole, stated switch { "SCALAR" => 1, "MAT4" => 16, _ => stated[3] - '0' });
		var count = accessor.RequiredInt("count", 1);
		var hasView = accessor.Has("bufferView");
		var stride = 0;
		var data = hasView ? Elements(accessor, format.Size, count, out stride) : default;
		if (!hasView && count > MaxZeros)
			throw accessor.Fail($"has {count} elements without data, and {MaxZeros} are the most");

		var width = Unsafe.SizeOf<T>() / 4;
		// Its vectors are read once. As anything else, it asks as the others do.
		if (!source.IsTarget || typeof(T) != typeof(Vector3))
			Allow(accessor, (long)count * width * 4);
		var result = new T[count];
		// Floats and indices both have four bytes.
		var parts = MemoryMarshal.Cast<T, uint>(result.AsSpan());
		for (var i = 0; hasView && i < count; i++)
			format.Convert(data[(i * stride)..], parts[(i * width)..]);
		if (accessor.Object("sparse") is { } sparse)
			Replace(sparse, format, count, parts, width);
		if (width > format.Components)
			for (var i = 0; i < count; i++)
				parts[i * width + 3] = BitConverter.SingleToUInt32Bits(1);

		if (whole)
		{
			var largest = 0u;
			foreach (var part in parts)
				largest = Math.Max(largest, part);
			source.Largest = largest;
		}
		else
			source.IsDamaged = ClearWhatIsNoNumber(MemoryMarshal.Cast<uint, float>(parts));
		WarnOfDamage(source);

		if (stated == otherType)
			source.Colors = result as Vector4[];
		else
			source.Values = result;
		return result;
	}

	/// <summary>For each use, as the reader tells warnings of animations from others.</summary>
	private void WarnOfDamage(Accessor accessor)
	{
		if (accessor.IsDamaged)
			_warn($"{accessor.Json.Place}: what is not a number is read as 0");
	}

	/// <summary>Puts the elements of a sparse accessor in their places.</summary>
	private void Replace(GltfJson sparse, Format format, int count, Span<uint> parts, int width)
	{
		var changed = sparse.RequiredInt("count", 1, count);
		var (indices, values) = (sparse.RequiredObject("indices"), sparse.RequiredObject("values"));
		var indexFormat = new Format(ComponentType(indices, s_indexTypes), false, true, 1);
		var places = Elements(indices, indexFormat.Size, changed, out var placeStride);
		var data = Elements(values, format.Size, changed, out var stride);
		Span<uint> place = stackalloc uint[1];
		for (var i = 0; i < changed; i++)
		{
			indexFormat.Convert(places[(i * placeStride)..], place);
			if (place[0] >= count)
				throw sparse.Fail($"replaces element {place[0]} of {count}");
			format.Convert(data[(i * stride)..], parts[((int)place[0] * width)..]);
		}
	}

	/// <summary>The data from the first element on; there is enough of it for <paramref name="count"/>.</summary>
	private ReadOnlySpan<byte> Elements(GltfJson owner, int size, int count, out int stride)
	{
		var view = _views[owner.RequiredIndex("bufferView", _views.Count)];
		var offset = owner.Int("byteOffset") ?? 0;
		stride = view.Stride ?? size;
		if (stride < size)
			throw owner.Fail($"has elements of {size} bytes, and its buffer view one every {stride}");
		var end = offset + (long)stride * (count - 1) + size;
		if (end > view.Data.Length)
			throw owner.Fail($"ends at {end}, and its buffer view at {view.Data.Length}");
		return view.Data.Span[offset..];
	}

	private static int ComponentType(GltfJson owner, ReadOnlySpan<int> allowed)
	{
		var type = owner.RequiredInt("componentType");
		if (allowed.Contains(type))
			return type;
		throw new InvalidDataException($"{owner.Place}.componentType: {type} is not one that is allowed here");
	}

	private static bool ClearWhatIsNoNumber(Span<float> values)
	{
		var found = false;
		foreach (ref var value in values)
		{
			if (float.IsFinite(value))
				continue;
			value = 0;
			found = true;
		}
		return found;
	}

	/// <summary>How an element lies in the data.</summary>
	/// <param name="Type">The component type, by the number of the format.</param>
	/// <param name="Normalized">Whether whole numbers stand for 0 to 1, or -1 to 1.</param>
	/// <param name="Whole">Whether to read indices; floats otherwise.</param>
	/// <param name="Components">Numbers per element.</param>
	private readonly record struct Format(int Type, bool Normalized, bool Whole, int Components)
	{
		private int ComponentSize => Type switch { 5120 or 5121 => 1, 5122 or 5123 => 2, _ => 4 };

		public int Size => ComponentSize * Components;

		public void Convert(ReadOnlySpan<byte> from, Span<uint> to)
		{
			for (var i = 0; i < Components; i++)
			{
				var at = from[(i * ComponentSize)..];
				to[i] = Whole ? Index(at) : BitConverter.SingleToUInt32Bits(Number(at));
			}
		}

		private uint Index(ReadOnlySpan<byte> at) => Type switch
		{
			5121 => at[0],
			5123 => BinaryPrimitives.ReadUInt16LittleEndian(at),
			_ => BinaryPrimitives.ReadUInt32LittleEndian(at),
		};

		private float Number(ReadOnlySpan<byte> at)
		{
			var (value, most) = Type switch
			{
				5120 => ((sbyte)at[0], 127f),
				5121 => (at[0], 255f),
				5122 => (BinaryPrimitives.ReadInt16LittleEndian(at), 32767f),
				5123 => (BinaryPrimitives.ReadUInt16LittleEndian(at), 65535f),
				5125 => (BinaryPrimitives.ReadUInt32LittleEndian(at), 4294967295f),
				_ => (BinaryPrimitives.ReadSingleLittleEndian(at), 0f),
			};
			return Normalized && most > 0 ? Math.Max(value / most, -1) : value;
		}
	}
}
