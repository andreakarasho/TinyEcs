using System.Runtime.InteropServices;
using System.Text;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Compares with ICU, which is a part of Windows since version 1903: the text algorithms of Unicode as others have them.</summary>
public partial class BidiTests
{
	private sealed class IcuFactAttribute : FactAttribute
	{
		public IcuFactAttribute()
		{
			if (!NativeLibrary.TryLoad("icu.dll", out _))
				Skip = "Needs the ICU of Windows.";
		}
	}

	[LibraryImport("icu")] private static partial int u_charDirection(int c);
	[LibraryImport("icu")] private static partial sbyte u_charType(int c);
	[LibraryImport("icu")] private static partial nint ubidi_open();
	[LibraryImport("icu")] private static partial void ubidi_close(nint bidi);
	[LibraryImport("icu")] private static unsafe partial void ubidi_setPara(nint bidi, char* text, int length, byte level, byte* embedding, out int error);
	[LibraryImport("icu")] private static unsafe partial byte* ubidi_getLevels(nint bidi, out int error);
	[LibraryImport("icu")] private static unsafe partial void ubidi_getVisualMap(nint bidi, int* map, out int error);
	[LibraryImport("icu", StringMarshalling = StringMarshalling.Utf8)] private static unsafe partial nint ubrk_open(int kind, string locale, char* text, int length, out int error);
	[LibraryImport("icu")] private static partial void ubrk_close(nint breaks);
	[LibraryImport("icu")] private static partial sbyte ubrk_isBoundary(nint breaks, int at);

	private static string Shown(string text)
	{
		var bidi = new BidiText();
		if (!bidi.Resolve(text))
			return text;
		bidi.Levels(0, text.Length);
		var shown = new StringBuilder();
		foreach (var i in bidi.Order(0, text.Length))
			shown.Append(char.IsSurrogate(text[i]) ? text[i].ToString() : bidi.Shown(new Rune(text[i]), i).ToString());
		return shown.ToString();
	}

	[Theory]
	[InlineData("abc", "abc")]
	[InlineData("אבג", "גבא")]
	// The first letter says where the paragraph begins; numbers and Latin words are read as ever.
	[InlineData("אב 12 abc גד", "דג abc 12 בא")]
	[InlineData("ab אב גד cd", "ab דג בא cd")]
	[InlineData("12 אב", "בא 12")]
	[InlineData("(אב) ג", "ג (בא)")]
	[InlineData("a (אב) b", "a (בא) b")]
	[InlineData("אב, 1.5%!", "!1.5% ,בא")]
	// Isolated: the name does not turn what follows it.
	[InlineData("\u2068אב\u2069 - 3", "\u2068בא\u2069 - 3")]
	public void LettersStandInTheOrderTheyAreReadIn(string text, string shown) => Assert.Equal(shown, Shown(text));

	[Fact]
	public void TextFromLeftToRightNeedsNothing()
	{
		var bidi = new BidiText();
		Assert.False(bidi.Resolve(""));
		Assert.False(bidi.Resolve("Größe 12 (漢字) \U0001F600\r\n"));
		Assert.True(bidi.Resolve("a\u05D0"));
	}

	[Fact]
	public void EachParagraphHasADirection()
	{
		var bidi = new BidiText();
		Assert.True(bidi.Resolve("ab\nאב\n\n12"));
		Assert.Equal([false, false, false, true, true, true, false, false, false], Enumerable.Range(0, 9).Select(bidi.IsRightToLeft));
	}

	[IcuFact]
	public void ClassesAreThoseOfIcu()
	{
		var wrong = new List<string>();
		for (var c = 0; c <= 0x10FFFF; c++)
		{
			// Not those that its version of Unicode does not have, or ours.
			if (c is >= 0xD800 and < 0xE000 || u_charType(c) == 0 || Rune.GetUnicodeCategory(new Rune(c)) == System.Globalization.UnicodeCategory.OtherNotAssigned)
				continue;
			// These are others since Unicode 16, which not every Windows has.
			if (c is 0x1171E or 0x1D6C1 or 0x1D6FB or 0x1D735 or 0x1D76F or 0x1D7A9)
				continue;
			if ((int)BidiText.ClassOf(new Rune(c)) != u_charDirection(c))
				wrong.Add($"{c:X} {BidiText.ClassOf(new Rune(c))} {(BidiClass)u_charDirection(c)}");
		}
		Assert.Equal("", string.Join(' ', wrong));
	}

	[IcuFact]
	public unsafe void AnyTextIsAsIcuPlacesIt()
	{
		string[] pieces =
		[
			"a", "b", "א", "ב", "ا", "ب", "1", "2", "\u0661", "\u0662", "+", "-", ",", ".", ":", "$", "%", " ", " ", "\t", "!", "&", "(", ")", "[", "]", "<", ">", "\u0301", "\u05B0",
			"\u2329", "\u3009", "\u200E", "\u200F", "\u200D", "\u202A", "\u202B", "\u202C", "\u202D", "\u202E", "\u2066", "\u2067", "\u2068", "\u2069", "\u2069", "\U00010800", "\U0001F600", "\U0001E900",
		];
		var random = new Random(1);
		var bidi = new BidiText();
		var icu = ubidi_open();
		for (var n = 0; n < 200_000; n++)
		{
			// Some with few of them, so that a rule meets the same again.
			var few = random.Next(3, pieces.Length);
			var first = random.Next(pieces.Length);
			var text = string.Concat(Enumerable.Range(0, random.Next(1, 24)).Select(_ => pieces[(first + random.Next(few)) % pieces.Length]));
			if (n % 1000 == 0)
				text = string.Concat(Enumerable.Repeat(random.Next(2) == 0 ? "\u202B1" : "\u2067(", random.Next(120, 135))) + text;
			// ICU does not take a mark for the bracket that it stands on (N0), nor what isolates for what overrides it (X5a).
			if (text.AsSpan().ContainsAny("()[]<>\u2329\u3009"))
				text = text.Replace("\u0301", "").Replace("\u05B0", "");
			if (text.AsSpan().ContainsAny('\u202D', '\u202E') && text.AsSpan().ContainsAnyInRange('\u2066', '\u2069') || !bidi.Resolve(text))
				continue;
			var levels = bidi.Levels(0, text.Length).ToArray();
			var order = bidi.Order(0, text.Length).ToArray();
			fixed (char* chars = text)
			{
				ubidi_setPara(icu, chars, text.Length, 0xFE, null, out var error);
				Assert.True(error <= 0);
				var expected = new ReadOnlySpan<byte>(ubidi_getLevels(icu, out _), text.Length).ToArray();
				var map = new int[text.Length];
				fixed (int* to = map)
					ubidi_getVisualMap(icu, to, out _);
				// What only says how others go has no place of its own.
				bool Shows(int i) => BidiText.ClassOf(Rune.TryGetRuneAt(text, i, out var rune) ? rune : new Rune('a')) is not (BidiClass.BN or BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF);
				var name = string.Join(' ', text.Select(c => $"{(int)c:X}"));
				// ICU nests nothing when all goes one way.
				Assert.True(Enumerable.Range(0, text.Length).All(i => !Shows(i) || levels[i] % 2 == expected[i] % 2), $"{name}: {string.Join(' ', levels)}, {string.Join(' ', expected)}");
				Assert.True(order.Where(Shows).SequenceEqual(map.Where(Shows)), $"{name}: {string.Join(' ', order)}, {string.Join(' ', map)}");
			}
		}
		ubidi_close(icu);
	}

	[IcuFact]
	public unsafe void LinesBreakWhereIcuBreaksThemAtChineseAndJapaneseLetters()
	{
		// Of each kind some, and none beside which ICU has rules for words that are not of these languages.
		const string letters = "漢字日本語ひらがなカタカナっょァーaZ19、。「」『』（）！？・々…%$()!?,:;“”\u3000〜";
		var wrong = new HashSet<string>();
		foreach (var before in letters)
			foreach (var after in letters)
			{
				if (before < 0x2E80 && after < 0x2E80)
					continue;
				var text = $"{before}{after}";
				fixed (char* chars = text)
				{
					var breaks = ubrk_open(2, "en", chars, 2, out var error);
					Assert.True(error <= 0);
					// Signs stay with what they may count also when that is no number.
					if (ubrk_isBoundary(breaks, 1) != 0 != LineBreaker.CanBreak(before, after) && before != '$' && after != '%')
						wrong.Add(text);
					ubrk_close(breaks);
				}
			}
		Assert.Equal("", string.Join(' ', wrong));
	}
}
