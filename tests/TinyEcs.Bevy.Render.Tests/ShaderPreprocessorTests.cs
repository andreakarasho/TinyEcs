using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class ShaderPreprocessorTests
{
	static readonly Dictionary<string, string> NoImports = [];

	static string Process(string source, params string[] defines)
		=> ShaderPreprocessor.Process(source, NoImports, defines);

	[Fact]
	public void ImportsOnce()
	{
		var imports = new Dictionary<string, string>
		{
			["common"] = "COMMON",
			["a"] = "#import common\nA",
			["b"] = "#import common\nB",
		};
		var result = ShaderPreprocessor.Process("#import a\r\n  #import b // again\r\nmain", imports, []);
		Assert.Equal("COMMON\nA\nB\nmain", result);
	}

	[Fact]
	public void ImportCycleThrows()
	{
		var imports = new Dictionary<string, string> { ["a"] = "#import b", ["b"] = "#import a" };
		var e = Assert.Throws<InvalidDataException>(() => ShaderPreprocessor.Process("#import a", imports, []));
		Assert.Contains("cycle", e.Message);
	}

	[Fact]
	public void UnknownImportThrows()
	{
		var e = Assert.Throws<InvalidDataException>(() => Process("x\n#import nothing"));
		Assert.Contains("nothing", e.Message);
		Assert.Contains("line 2", e.Message);
	}

	[Theory]
	[InlineData("x\n  #import nothing here", "#import nothing here")]
	[InlineData("#ifdef A // why\nx", "#ifdef A // why")]
	public void MessageQuotesTheLine(string source, string line)
		=> Assert.Contains(line, Assert.Throws<InvalidDataException>(() => Process(source)).Message);

	[Fact]
	public void IfdefElse()
	{
		const string source = "#ifdef A\nx\n#else\ny\n#endif";
		Assert.Equal("x", Process(source, "A"));
		Assert.Equal("y", Process(source));
	}

	[Fact]
	public void NestedIfdef()
	{
		const string source = "#ifdef A\n#ifdef B\nab\n#else\na\n#endif\n#else\n#ifdef B\nb\n#else\nnone\n#endif\n#endif";
		Assert.Equal("ab", Process(source, "A", "B"));
		Assert.Equal("a", Process(source, "A"));
		Assert.Equal("b", Process(source, "B"));
		Assert.Equal("none", Process(source));
		Assert.Equal("", Process("#ifdef A\n#import nothing\n#endif"));
	}

	[Fact]
	public void UnclosedIfdefThrows()
	{
		var e = Assert.Throws<InvalidDataException>(() => Process("x\n\n#ifdef A\ny"));
		Assert.Contains("line 3", e.Message);
	}

	[Theory]
	[InlineData("x\n#else")]
	[InlineData("x\n#endif")]
	[InlineData("#ifdef A\n#else\n#else\n#endif")]
	[InlineData("x\n#ifdef")]
	[InlineData("x\n#import")]
	public void StrayDirectiveThrows(string source)
		=> Assert.Contains("line ", Assert.Throws<InvalidDataException>(() => Process(source)).Message);
}
