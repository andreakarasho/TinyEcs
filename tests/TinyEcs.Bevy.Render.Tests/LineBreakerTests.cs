using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class LineBreakerTests
{
	private static readonly Font Roboto = FontTests.Roboto;

	private static List<TextLine> Lines(string text, float maxWidth, TextWrapMode wrap = TextWrapMode.Words, float letterSpacing = 0)
	{
		// Not empty: Break replaces what was there.
		var lines = new List<TextLine> { default };
		LineBreaker.Break(Roboto, text, 20, letterSpacing, maxWidth, wrap, lines);
		return lines;
	}

	private static string[] Broken(string text, float maxWidth, TextWrapMode wrap = TextWrapMode.Words)
		=> Lines(text, maxWidth, wrap).Select(l => text.Substring(l.Start, l.Length)).ToArray();

	private static float Width(string text) => Lines(text, 0)[0].Width;

	[Fact]
	public void WordsWrap()
	{
		var fits = MathF.Max(Width("hello"), Width("world"));
		Assert.Equal(new[] { "hello", "world" }, Broken("hello world", fits));
		Assert.Equal(new[] { "hello", "world" }, Broken("hello   world", fits));
		var lines = Lines("hello world", fits);
		Assert.Equal(Width("hello"), lines[0].Width);
		Assert.Equal(Width("world"), lines[1].Width);

		Assert.Equal(new[] { "hello world" }, Broken("hello world", Width("hello world")));
	}

	[Fact]
	public void NewlineAfterTheSpacesOfAWrapIsOneBreak()
	{
		var fits = Width("world");
		Assert.Equal(new[] { "world", "world" }, Broken("world \nworld", fits));
		Assert.Equal(new[] { "world", "world" }, Broken("world  \r\nworld", fits));
		Assert.Equal(new[] { "world", "", "world" }, Broken("world \n\nworld", fits));
		Assert.Equal(new[] { "world", "" }, Broken("world \n", fits));
	}

	// A run's last space has a width (the next run starts after it), unless it is what does not fit.
	[Fact]
	public void LastSpaceCountsWhenItFits()
	{
		Assert.True(Width("hello ") > Width("hello"));
		Assert.Equal(Width("hello"), Assert.Single(Lines("hello ", Width("hello") + 1)).Width);
	}

	[Fact]
	public void LongWordBreaks()
	{
		const string word = "abcdefghijklmnopqrstuvwxyz";
		var max = Width("abcdef");
		var lines = Lines(word, max);
		Assert.True(lines.Count > 1);
		Assert.All(lines, l => Assert.InRange(l.Width, 1, max + 0.01f));
		Assert.Equal(word, string.Concat(Broken(word, max)));

		// Narrower than a letter: one a line.
		Assert.Equal(new[] { "a", "b", "c" }, Broken("abc", 1));
		Assert.Equal(new[] { "😀", "😀" }, Broken("😀😀", 1));
	}

	[Fact]
	public void NewlinesMode()
		=> Assert.Equal(new[] { "hello world", "", "again" }, Broken("hello world\n\nagain", 10, TextWrapMode.Newlines));

	[Fact]
	public void NoneMode()
	{
		Assert.Equal(new[] { "hello world" }, Broken("hello world", 10, TextWrapMode.None));
		Assert.Equal(new[] { "hello world", "again" }, Broken("hello world\nagain", 10, TextWrapMode.None));
	}

	[Fact]
	public void CrLfIsOneBreak()
	{
		foreach (var wrap in Enum.GetValues<TextWrapMode>())
			Assert.Equal(new[] { "a", "b" }, Broken("a\r\nb", 100, wrap));
		Assert.Equal(Width("a"), Lines("a\r\nb", 100)[0].Width);
	}

	[Fact]
	public void EmptyTextAndLastNewlineGiveAnEmptyLine()
	{
		Assert.Equal(new[] { "" }, Broken("", 100));
		Assert.Equal(new[] { "a", "" }, Broken("a\n", 100));
	}

	[Fact]
	public void LetterSpacingFollowsEveryLetterButALinesLast()
	{
		Assert.Equal(Width("abc") + 2 * 5, Lines("abc", 0, letterSpacing: 5)[0].Width, 0.001f);
		var lines = Lines("abc def", Width("abc") + 11, letterSpacing: 5);
		Assert.Equal(2, lines.Count);
		Assert.All(lines, l => Assert.Equal(3, l.Length));
		Assert.Equal(Width("abc") + 2 * 5, lines[0].Width, 0.001f);
	}
}
