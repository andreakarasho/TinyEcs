using System.Text.Json;

namespace TinyEcs.Bevy.Gltf;

/// <summary>A JSON value and where it is, so that every getter that finds something else can say so.</summary>
internal readonly struct GltfJson(JsonElement element, string place)
{
	private readonly JsonElement _element = element;

	/// <summary>For example <c>meshes[0].primitives[1]</c>; empty for the root.</summary>
	public readonly string Place = place;

	public InvalidDataException Fail(string message) => new(Place.Length == 0 ? $"the JSON {message}" : $"{Place}: {message}");

	private InvalidDataException Missing(string name) => Fail($"has no {name}");

	private bool TryGet(string name, out GltfJson value)
	{
		if (_element.ValueKind != JsonValueKind.Object)
			throw Fail("is not an object");
		try
		{
			if (_element.TryGetProperty(name, out var found))
			{
				value = new(found, Place.Length == 0 ? name : $"{Place}.{name}");
				return true;
			}
		}
		catch (InvalidOperationException e)
		{
			throw new InvalidDataException(Fail("has a name that is no text").Message, e);
		}
		value = default;
		return false;
	}

	public bool Has(string name) => TryGet(name, out _);

	/// <summary>The names of an object's properties.</summary>
	public IEnumerable<string> Names()
	{
		foreach (var property in _element.EnumerateObject())
			yield return Name(property);
	}

	private string Name(JsonProperty property)
	{
		try
		{
			return property.Name;
		}
		catch (InvalidOperationException e)
		{
			throw new InvalidDataException(Fail("has a name that is no text").Message, e);
		}
	}

	public GltfJson? Object(string name)
	{
		if (!TryGet(name, out var value))
			return null;
		return value._element.ValueKind == JsonValueKind.Object ? value : throw value.Fail("is not an object");
	}

	public GltfJson RequiredObject(string name) => Object(name) ?? throw Missing(name);

	public GltfJson? Extension(string name) => Object("extensions")?.Object(name);

	/// <summary>The number of items of an array, 0 when it is not there.</summary>
	public int Count(string name) => Array(name, out var value) ? value._element.GetArrayLength() : 0;

	/// <summary>The items of an array, none when it is not there.</summary>
	public IEnumerable<GltfJson> Items(string name)
	{
		if (!Array(name, out var value))
			yield break;
		var i = 0;
		foreach (var item in value._element.EnumerateArray())
			yield return new(item, $"{value.Place}[{i++}]");
	}

	private bool Array(string name, out GltfJson value)
	{
		if (!TryGet(name, out value))
			return false;
		return value._element.ValueKind == JsonValueKind.Array ? true : throw value.Fail("is not an array");
	}

	public string? Text(string name) => TryGet(name, out var value) ? value.Text() : null;

	public string RequiredText(string name) => Text(name) ?? throw Missing(name);

	public string Text()
	{
		if (_element.ValueKind != JsonValueKind.String)
			throw Fail("is not text");
		try
		{
			return _element.GetString()!;
		}
		catch (InvalidOperationException e)
		{
			throw new InvalidDataException(Fail("is not valid text").Message, e);
		}
	}

	/// <summary>The texts of an array in the <c>extras</c>, none when it is not there. The format allows anything in them, so nothing in there makes a file a damaged one.</summary>
	/// <returns>False when it is something else than <paramref name="count"/> texts.</returns>
	public bool TryExtraTexts(string name, int count, out string[] texts)
	{
		texts = [];
		if (!TryGet("extras", out var extras) || extras._element.ValueKind != JsonValueKind.Object)
			return true;
		try
		{
			if (!extras._element.TryGetProperty(name, out var list))
				return true;
			if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != count)
				return false;
			var found = new string[count];
			var i = 0;
			foreach (var item in list.EnumerateArray())
			{
				// Null for a null of the JSON; anything else that is no text throws.
				if (item.GetString() is not { } text)
					return false;
				found[i++] = text;
			}
			texts = found;
			return true;
		}
		catch (InvalidOperationException)
		{
			return false;
		}
	}

	public bool Bool(string name)
	{
		if (!TryGet(name, out var value))
			return false;
		return value._element.ValueKind switch
		{
			JsonValueKind.True => true,
			JsonValueKind.False => false,
			_ => throw value.Fail("is neither true nor false"),
		};
	}

	public int? Int(string name, int min = 0, int max = int.MaxValue) => TryGet(name, out var value) ? value.Int(min, max) : null;

	public int RequiredInt(string name, int min = 0, int max = int.MaxValue) => Int(name, min, max) ?? throw Missing(name);

	private int Int(int min, int max)
	{
		// The format allows 3.0 and 3e0 for a whole number; a double holds every int.
		if (_element.ValueKind == JsonValueKind.Number && _element.TryGetDouble(out var number) && number >= min && number <= max && number == Math.Floor(number))
			return (int)number;
		throw Fail($"is not a whole number from {min} to {max}");
	}

	/// <summary>An index into a list of <paramref name="count"/> items.</summary>
	public int? Index(string name, int count) => TryGet(name, out var value) ? value.Index(count) : null;

	public int RequiredIndex(string name, int count) => Index(name, count) ?? throw Missing(name);

	private int Index(int count)
	{
		var index = Int(0, int.MaxValue);
		return index < count ? index : throw Fail($"is {index}, and there are {count}");
	}

	/// <summary>An array of indices, empty when it is not there.</summary>
	public int[] Indices(string name, int count)
	{
		if (!Array(name, out var value))
			return [];
		var indices = new int[value._element.GetArrayLength()];
		var i = 0;
		foreach (var item in value._element.EnumerateArray())
			indices[i++] = new GltfJson(item, value.Place).Index(count);
		return indices;
	}

	public float? Float(string name) => TryGet(name, out var value) ? value.Float() : null;

	public float RequiredFloat(string name) => Float(name) ?? throw Missing(name);

	private float Float() =>
		_element.ValueKind == JsonValueKind.Number && _element.TryGetSingle(out var number) && float.IsFinite(number) ? number : throw Fail("is not a number that fits");

	/// <summary>Fills <paramref name="values"/> from an array of as many numbers; false when it is not there.</summary>
	public bool Floats(string name, Span<float> values)
	{
		if (!Array(name, out var value))
			return false;
		if (value._element.GetArrayLength() != values.Length)
			throw value.Fail($"does not have {values.Length} numbers");
		var i = 0;
		foreach (var item in value._element.EnumerateArray())
			values[i++] = new GltfJson(item, value.Place).Float();
		return true;
	}
}
