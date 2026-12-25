using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.Render.Tests;

public class LineBreakerTests
{
	private static readonly Font Roboto = FontTests.Roboto;

	private static List<TextLine> Lines(string text, float maxWidth, TextWrapMode wrap = TextWrapMode.Words, float letterSpacing = 0)
	{
		// Not empty: Break replaces what was there.
		var lines = new List<TextLine> { default };
		LineBreaker.Break(Roboto, text, 20, letterSpacing, wrap == TextWrapMode.Words ? maxWidth : 0, lines);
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

	// Roboto shows its box for them, of one width.
	[Fact]
	public void ChineseAndJapaneseTextWrapsBetweenLetters()
	{
		var fits = Width("漢漢漢漢") + 0.01f;
		Assert.Equal(["漢字漢字", "漢字"], Broken("漢字漢字漢字", fits));
		// No line begins with a stop or ends with an opening bracket.
		Assert.Equal(["漢字漢", "字。漢字"], Broken("漢字漢字。漢字", fits));
		Assert.Equal(["漢字漢", "「字」字"], Broken("漢字漢「字」字", fits));
		// Nor is a Latin word cut, or a space kept.
		Assert.Equal(["漢字", "Hello漢"], Broken("漢字Hello漢", MathF.Max(fits, Width("Hello漢"))));
		Assert.Equal(["漢字漢字", "漢"], Broken("漢字漢字 漢", fits));
		// What may not break anywhere breaks where it ends.
		Assert.Equal(["。。。。", "。"], Broken("。。。。。", fits));
	}

	[Fact]
	public void WhatIsInvisibleHasNoWidth()
	{
		Assert.Equal(Width("abc"), Width("\u200Fa\u200Bb\u2069c\uFEFF"));
		// A joiner, an Arabic mark, a Mongolian one, and tags of a flag.
		Assert.Equal(Width("abc"), Width("a\u034F\u061Cb\u180Ec\U000E0067\U000E007F"));
		// A zero width space lets a word break.
		Assert.Equal(["abc\u200B", "def"], Broken("abc\u200Bdef", Width("abcd")));
		Assert.Equal(["\u200B"], Broken("\u200B", 1));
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

	private static TextRun Run(int end, float size = 20, Font? font = null) => new() { End = end, Font = font ?? Roboto, FontSize = size };

	[Theory]
	[InlineData("hello world", true, false)]
	[InlineData("hello\nworld", false, false)]
	[InlineData("hello \nworld", false, false)] // the space does not fit, but the line ends there anyway
	[InlineData("hello  ", false)]
	[InlineData("hello world\nhello world", true, false, true, false)]
	public void OnlyLinesThatWrapAreWrapped(string text, params bool[] wrapped)
		=> Assert.Equal(wrapped, Lines(text, MathF.Max(Width("hello"), Width("world"))).Select(line => line.IsWrapped));

	// The runs change nothing when only their colours differ, wherever they end: also when a line goes back to its last space over several of them.
	[Fact]
	public void RunsOfOneFontAreAsOne()
	{
		var random = new Random(1);
		for (var i = 0; i < 300; i++)
		{
			var text = string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => (string[])["A", "V", "T", "o", " ", " ", "\n", "\r\n", "😀"]).Select(all => all[random.Next(9)]));
			TextRun[] runs = [.. Enumerable.Range(0, random.Next(6)).Select(_ => random.Next(text.Length)).Order().Select(end => Run(end)), Run(text.Length)];
			var (width, lines) = (random.Next(5, 120), new List<TextLine>());
			LineBreaker.Break(runs, text, 0, width, lines);
			Assert.Equal(Lines(text, width).Select(line => (line.Start, line.Length, line.Width)), lines.Select(line => (line.Start, line.Length, line.Width)));
		}
	}

	[Fact]
	public void RunsHaveSizesOfTheirOwn()
	{
		var lines = new List<TextLine>();
		TextRun[] runs = [Run(3), Run(7, 40), Run(11, 10)];
		LineBreaker.Break(runs, "aa bbb\nc dd", 0, 0, lines);
		LineBreaker.Measure(runs, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines));
		Assert.Equal(2, lines.Count);
		Assert.Equal(Width("aa ") + 2 * Width("bbb"), lines[0].Width, 0.001f);
		Assert.Equal(Width("c dd") / 2, lines[1].Width, 0.001f);
		Assert.Equal((Roboto.Ascent(40), 40f, Roboto.Ascent(10), 10f), (lines[0].Ascent, lines[0].Height, lines[1].Ascent, lines[1].Height));

		// The large word does not fit any more, and takes its height along.
		LineBreaker.Break(runs, "aa bbb\nc dd", 0, Width("aa ") + 2 * Width("bbb") - 1, lines);
		LineBreaker.Measure(runs, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines));
		Assert.Equal([(0, 2, 20f), (3, 3, 40f), (7, 4, 10f)], lines.Select(line => (line.Start, line.Length, line.Height)));
	}

	// Of a pair in two sizes the font knows no distance.
	[Fact]
	public void KerningOnlyWithinASize()
	{
		static float Of(params TextRun[] runs)
		{
			var lines = new List<TextLine>();
			LineBreaker.Break(runs, "AV", 0, 0, lines);
			return lines[0].Width;
		}
		Assert.True(Width("AV") < Width("A") + Width("V"));
		Assert.Equal(Width("AV"), Of(Run(1), Run(2)));
		Assert.Equal(Width("A") + 2 * Width("V"), Of(Run(1), Run(2, 40)), 0.001f);
	}

	[Fact]
	public void EmptyLineIsAsHighAsItsBreak()
	{
		var lines = new List<TextLine>();
		TextRun[] runs = [Run(2), Run(3, 60), Run(4, 30)];
		LineBreaker.Break(runs, "a\n\n\n", 0, 0, lines);
		LineBreaker.Measure(runs, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines));
		Assert.Equal([20f, 60f, 30f, 30f], lines.Select(line => line.Height));
	}
}
