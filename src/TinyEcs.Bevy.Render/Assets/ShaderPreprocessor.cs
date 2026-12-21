using System.Text;

namespace TinyEcs.Bevy.Render;

internal static class ShaderPreprocessor
{
	/// <summary>
	/// Resolves <c>#import</c> (whole file, included once) and <c>#ifdef</c> / <c>#else</c> / <c>#endif</c>.
	/// </summary>
	/// <param name="included">Gets the name of every import asked for, an unknown one too.</param>
	/// <exception cref="InvalidDataException">A bad directive, an unknown import or an import cycle.</exception>
	public static string Process(string source, IReadOnlyDictionary<string, string> imports, ReadOnlySpan<string> defines, HashSet<string>? included = null)
	{
		var output = new StringBuilder();
		Append(output, source, null, imports, defines, [], included ?? []);
		if (output.Length > 0)
			output.Length--;
		return output.ToString();
	}

	private static void Append(StringBuilder output, string source, string? name,
		IReadOnlyDictionary<string, string> imports, ReadOnlySpan<string> defines,
		List<string> importing, HashSet<string> included)
	{
		// One entry per open #ifdef of this file.
		var open = new Stack<(int Line, bool Outer, bool Then, bool Else)>();
		var active = true;
		var number = 0;

		foreach (var raw in source.Split('\n'))
		{
			number++;
			var line = raw.TrimEnd('\r');
			var words = line.TrimStart().StartsWith('#')
				? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
				: [];

			switch (words.Length > 0 ? words[0] : "")
			{
				case "#ifdef":
					var then = defines.Contains(Argument(words, number, name));
					open.Push((number, active, then, false));
					active &= then;
					break;
				case "#else":
					if (!open.TryPop(out var block) || block.Else)
						throw Error("#else without #ifdef", number, name);
					open.Push(block with { Else = true });
					active = block.Outer && !block.Then;
					break;
				case "#endif":
					if (!open.TryPop(out var closed))
						throw Error("#endif without #ifdef", number, name);
					active = closed.Outer;
					break;
				case "#import" when active:
					var import = Argument(words, number, name);
					if (importing.Contains(import))
						throw Error($"import cycle through '{import}'", number, name);
					if (!included.Add(import))
						break;
					if (!imports.TryGetValue(import, out var imported))
						throw Error($"unknown import '{import}'", number, name);
					importing.Add(import);
					Append(output, imported, import, imports, defines, importing, included);
					importing.RemoveAt(importing.Count - 1);
					break;
				case "#import":
					break;
				default:
					if (active)
						output.Append(line).Append('\n');
					break;
			}
		}

		if (open.TryPeek(out var unclosed))
			throw Error("#ifdef without #endif", unclosed.Line, name);
	}

	private static string Argument(string[] words, int line, string? name)
		=> words.Length == 2 || words.Length > 2 && words[2].StartsWith("//")
			? words[1]
			: throw Error($"{words[0]} takes one name", line, name);

	private static InvalidDataException Error(string message, int line, string? name)
		=> new($"Shader{(name is null ? "" : $" '{name}'")}, line {line}: {message}.");
}
