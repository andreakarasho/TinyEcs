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

	/// <summary>Whether a function returns something. False when there is no such function.</summary>
	/// <param name="source">Without directives.</param>
	/// <param name="function">Its name.</param>
	public static bool ReturnsSomething(string source, string function)
	{
		ReadOnlySpan<char> code = WithoutComments(source);
		for (var at = 0; code[at..].IndexOf(function) is >= 0 and var next; at += function.Length)
		{
			at += next;
			var before = code[..at].TrimEnd();
			var rest = code[(at + function.Length)..].TrimStart();
			if (before.Length == at || !before.EndsWith("fn") || before.Length > 2 && (char.IsLetterOrDigit(before[^3]) || before[^3] == '_') || !rest.StartsWith('('))
				continue;
			var (open, end) = (0, 0);
			do
				open += rest[end++] switch { '(' => 1, ')' => -1, _ => 0 };
			while (open > 0 && end < rest.Length);
			return rest[end..].TrimStart().StartsWith("->");
		}
		return false;
	}

	// Those of WGSL: from // to the end of the line, and between /* and */, which may have others in it.
	private static string WithoutComments(string source)
	{
		var code = new StringBuilder();
		var depth = 0;
		for (var i = 0; i < source.Length; i++)
		{
			var rest = source.AsSpan(i);
			if (depth == 0 && rest.StartsWith("//"))
			{
				var end = rest.IndexOf('\n');
				i += (end < 0 ? rest.Length : end) - 1;
			}
			else if (rest.StartsWith("/*") || depth > 0 && rest.StartsWith("*/"))
			{
				depth += rest[0] == '/' ? 1 : -1;
				i++;
				code.Append(' ');
			}
			else if (depth == 0)
			{
				code.Append(source[i]);
			}
		}
		return code.ToString();
	}

	private static void Append(StringBuilder output, string source, string? name,
		IReadOnlyDictionary<string, string> imports, ReadOnlySpan<string> defines,
		List<string> importing, HashSet<string> included)
	{
		// One entry per open #ifdef of this file.
		var open = new Stack<(int Line, string Text, bool Outer, bool Then, bool Else)>();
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
					var then = defines.Contains(Argument(words, number, name, line));
					open.Push((number, line, active, then, false));
					active &= then;
					break;
				case "#else":
					if (!open.TryPop(out var block) || block.Else)
						throw Error("#else without #ifdef", number, name, line);
					open.Push(block with { Else = true });
					active = block.Outer && !block.Then;
					break;
				case "#endif":
					if (!open.TryPop(out var closed))
						throw Error("#endif without #ifdef", number, name, line);
					active = closed.Outer;
					break;
				case "#import" when active:
					var import = Argument(words, number, name, line);
					if (importing.Contains(import))
						throw Error($"import cycle through '{import}'", number, name, line);
					if (!included.Add(import))
						break;
					if (!imports.TryGetValue(import, out var imported))
						throw Error($"unknown import '{import}'", number, name, line);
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
			throw Error("#ifdef without #endif", unclosed.Line, name, unclosed.Text);
	}

	private static string Argument(string[] words, int number, string? name, string line)
		=> words.Length == 2 || words.Length > 2 && words[2].StartsWith("//")
			? words[1]
			: throw Error($"{words[0]} takes one name", number, name, line);

	private static InvalidDataException Error(string message, int number, string? name, string line)
		=> new($"Shader{(name is null ? "" : $" '{name}'")}, line {number}: {message}: '{line.Trim()}'.");
}
