using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TinyEcs.Bevy.Render;

/// <summary>How a character counts for the order of a line: the classes of Unicode, with the numbers of ICU.</summary>
internal enum BidiClass : byte { L, R, EN, ES, ET, AN, CS, B, S, WS, ON, LRE, LRO, AL, RLE, RLO, PDF, NSM, BN, FSI, LRI, RLI, PDI }

/// <summary>
/// Where the letters of a line stand that has text from right to left: the Unicode Bidirectional Algorithm (UAX 9). Those who draw go through the letters as they are stored, and
/// ask this for the place and the glyph of each. Not for two threads at once.
/// </summary>
/// <remarks>It moves letters and mirrors brackets, and that is all: Hebrew is right with it, Arabic would need its letters joined too.</remarks>
internal sealed class BidiText
{
	private const int MostLevels = 125, MostBrackets = 63;

	// All by character of the text. _runOf: where the characters of one level begin that it is among, _end: where those end that begin here.
	private BidiClass[] _class = [], _work = [], _line = [];
	private byte[] _levels = [], _base = [], _lineLevels = [];
	private int[] _match = [], _runOf = [], _end = [], _sequence = [], _order = [], _closing = [];
	private float[] _x = [], _widths = [];

	/// <summary>Reads a text of any number of paragraphs. False when all of it goes from left to right: then nothing else may be asked.</summary>
	public bool Resolve(ReadOnlySpan<char> text)
	{
		if (!HasRightToLeft(text))
			return false;
		if (_class.Length < text.Length)
		{
			var size = Math.Max(text.Length, _class.Length * 2);
			(_class, _work, _line) = (new BidiClass[size], new BidiClass[size], new BidiClass[size]);
			(_levels, _base, _lineLevels) = (new byte[size], new byte[size], new byte[size]);
			(_match, _runOf, _end) = (new int[size], new int[size], new int[size]);
			(_sequence, _order, _closing) = (new int[size], new int[size], new int[size]);
			(_x, _widths) = (new float[size], new float[size]);
		}
		for (var i = 0; i < text.Length;)
		{
			Rune.DecodeFromUtf16(text[i..], out var rune, out var count);
			_class.AsSpan(i, count).Fill(ClassOf(rune));
			i += count;
		}
		for (var from = 0; from < text.Length;)
		{
			var to = from;
			while (to < text.Length && _class[to++] != BidiClass.B) { }
			Paragraph(text, from, to);
			from = to;
		}
		return true;
	}

	/// <summary>Whether the paragraph of a character begins at the right: its first letter says so.</summary>
	public bool IsRightToLeft(int at) => (_base[at] & 1) != 0;

	/// <summary>Finds the places of the letters of a line, for <see cref="X"/>. All together they are as wide as it was measured.</summary>
	/// <param name="runs">Of the text.</param>
	/// <param name="text">What was read last.</param>
	/// <param name="line">Of the text.</param>
	/// <param name="letterSpacing">Between two letters.</param>
	/// <param name="widening">What each space gets.</param>
	public void Place(ReadOnlySpan<TextRun> runs, ReadOnlySpan<char> text, in TextLine line, float letterSpacing, float widening)
	{
		if (line.Length == 0)
			return;
		var (start, end) = (line.Start, line.Start + line.Length);
		var levels = Levels(start, end);
		var at = 0;
		var (font, size, previous) = (runs[0].Font, runs[0].FontSize, -1);
		// The advances are those of LineBreaker. _x gets what comes before the pen of each letter.
		for (var i = start; i < end;)
		{
			if (i >= runs[at].End)
				LineBreaker.Next(runs, i, ref at, ref font, ref size, ref previous);
			Rune.DecodeFromUtf16(text[i..], out var rune, out var count);
			_x.AsSpan(i, count).Clear();
			_widths.AsSpan(i, count).Clear();
			if (!LineBreaker.IsInvisible(rune.Value))
			{
				var glyph = font.Glyph(rune.Value);
				var gap = previous >= 0 ? letterSpacing + font.Kerning(previous, glyph, size) : 0;
				_widths[i] = gap + font.Advance(glyph, size) + (rune.Value == ' ' ? widening : 0);
				// The letter before it stands at the other side of it.
				_x[i] = (levels[i - start] & 1) != 0 ? 0 : gap;
				previous = glyph;
			}
			i += count;
		}

		var order = Order(start, end);
		var x = 0f;
		foreach (var i in order)
		{
			_x[i] += x;
			x += _widths[i];
		}
	}

	/// <summary>Where the pen of a letter stands, from the left of the line that was placed last.</summary>
	public float X(int at) => _x[at];

	/// <summary>What to show for a character: in text from right to left the other one of a pair of brackets.</summary>
	public Rune Shown(Rune rune, int at) => (_levels[at] & 1) != 0 && Mirrored(rune.Value) is var other && other != rune.Value ? new Rune(other) : rune;

	/// <summary>How deep the direction of each character of a line is nested; an odd one goes from right to left.</summary>
	internal ReadOnlySpan<byte> Levels(int start, int end)
	{
		var levels = _lineLevels.AsSpan(0, end - start);
		_levels.AsSpan(start, levels.Length).CopyTo(levels);
		// Spaces at the end of the line, and before a tab, belong to the paragraph (L1).
		var isLast = true;
		for (var i = end - 1; i >= start; i--)
		{
			var c = _class[i];
			if (c is BidiClass.B or BidiClass.S)
				isLast = true;
			else if (c is not BidiClass.WS && !IsIsolate(c) && c != BidiClass.PDI && !IsRemoved(c))
				isLast = false;
			if (isLast)
				levels[i - start] = _base[i];
		}
		return levels;
	}

	/// <summary>The characters of the line that <see cref="Levels"/> was asked for last, from left to right (L2).</summary>
	internal ReadOnlySpan<int> Order(int start, int end)
	{
		var levels = _lineLevels.AsSpan(0, end - start);
		var order = _order.AsSpan(0, levels.Length);
		var highest = 0;
		for (var i = 0; i < order.Length; i++)
		{
			order[i] = start + i;
			highest = Math.Max(highest, levels[i]);
		}
		for (var level = highest; level > 0; level--)
			for (var i = 0; i < levels.Length; i++)
			{
				var from = i;
				while (i < levels.Length && levels[i] >= level)
					i++;
				order[from..i].Reverse();
			}
		return order;
	}

	private void Paragraph(ReadOnlySpan<char> text, int from, int to)
	{
		MatchIsolates(from, to);
		var paragraph = (byte)(FirstStrong(from, to) == 1 ? 1 : 0);
		_base.AsSpan(from, to - from).Fill(paragraph);
		Explicit(from, to, paragraph);

		// Runs of one level, without what the rules pass over.
		var (run, last) = (-1, -1);
		for (var i = from; i < to; i++)
		{
			if (_work[i] == BidiClass.BN)
				continue;
			if (last < 0 || _levels[i] != _levels[last])
				run = i;
			_runOf[i] = run;
			_end[run] = i + 1;
			last = i;
		}

		// And those that belong together, as only something isolated is between them.
		for (var i = from; i < to; i++)
		{
			if (_work[i] == BidiClass.BN || _runOf[i] != i || _class[i] == BidiClass.PDI && _match[i] >= 0)
				continue;
			var count = 0;
			for (var part = i; ;)
			{
				for (var k = part; k < _end[part]; k++)
					if (_work[k] != BidiClass.BN)
						_sequence[count++] = k;
				var end = _sequence[count - 1];
				if (!IsIsolate(_class[end]) || _match[end] < 0)
					break;
				part = _runOf[_match[end]];
			}
			Sequence(text, _sequence.AsSpan(0, count), from, to, paragraph);
		}

		for (var i = from; i < to; i++)
			if (_work[i] == BidiClass.BN)
				_lineLevels[i] = i > from ? _lineLevels[i - 1] : paragraph;
		_lineLevels.AsSpan(from, to - from).CopyTo(_levels.AsSpan(from));
	}

	/// <summary>Finds the end of what is isolated: -1 for one without a partner.</summary>
	private void MatchIsolates(int from, int to)
	{
		// _order is free until a line is asked for.
		var open = 0;
		for (var i = from; i < to; i++)
		{
			_match[i] = -1;
			// Both halves of a character have its class, but none of these has two.
			if (IsIsolate(_class[i]))
				_order[open++] = i;
			else if (_class[i] == BidiClass.PDI && open > 0)
			{
				_match[i] = _order[--open];
				_match[_match[i]] = i;
			}
		}
	}

	/// <summary>The direction of the first letter that is not isolated: 1 from right to left, 0 from left to right or without any (P2, P3).</summary>
	private int FirstStrong(int from, int to)
	{
		for (var i = from; i < to; i++)
		{
			if (_class[i] is BidiClass.R or BidiClass.AL)
				return 1;
			if (_class[i] == BidiClass.L)
				return 0;
			if (IsIsolate(_class[i]))
			{
				if (_match[i] < 0)
					return 0;
				i = _match[i];
			}
		}
		return 0;
	}

	/// <summary>Levels from the characters that set them, X1 to X8. What they leave out of all else gets the class <see cref="BidiClass.BN"/>.</summary>
	private void Explicit(int from, int to, byte paragraph)
	{
		Span<(byte Level, BidiClass Override, bool IsIsolate)> stack = stackalloc (byte, BidiClass, bool)[MostLevels + 2];
		stack[0] = (paragraph, BidiClass.ON, false);
		int top = 0, tooManyIsolates = 0, tooManyEmbeddings = 0, isolates = 0;
		for (var i = from; i < to; i++)
		{
			var c = _class[i];
			switch (c)
			{
				case BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO:
				{
					_work[i] = BidiClass.BN;
					var level = Next(stack[top].Level, c is BidiClass.RLE or BidiClass.RLO);
					if (level <= MostLevels && tooManyIsolates == 0 && tooManyEmbeddings == 0)
						stack[++top] = (level, c == BidiClass.RLO ? BidiClass.R : c == BidiClass.LRO ? BidiClass.L : BidiClass.ON, false);
					else if (tooManyIsolates == 0)
						tooManyEmbeddings++;
					break;
				}
				case BidiClass.RLI or BidiClass.LRI or BidiClass.FSI:
				{
					Set(i, stack[top]);
					var isRight = c == BidiClass.RLI || c == BidiClass.FSI && FirstStrong(i + 1, _match[i] < 0 ? to : _match[i]) == 1;
					var level = Next(stack[top].Level, isRight);
					if (level <= MostLevels && tooManyIsolates == 0 && tooManyEmbeddings == 0)
					{
						isolates++;
						stack[++top] = (level, BidiClass.ON, true);
					}
					else
						tooManyIsolates++;
					break;
				}
				case BidiClass.PDI:
					if (tooManyIsolates > 0)
						tooManyIsolates--;
					else if (isolates > 0)
					{
						tooManyEmbeddings = 0;
						while (!stack[top].IsIsolate)
							top--;
						top--;
						isolates--;
					}
					Set(i, stack[top]);
					break;
				case BidiClass.PDF:
					_work[i] = BidiClass.BN;
					if (tooManyIsolates > 0)
						break;
					if (tooManyEmbeddings > 0)
						tooManyEmbeddings--;
					else if (!stack[top].IsIsolate && top > 0)
						top--;
					break;
				case BidiClass.BN:
					_work[i] = c;
					break;
				case BidiClass.B:
					(_work[i], _levels[i]) = (c, paragraph);
					break;
				default:
					Set(i, stack[top]);
					break;
			}
		}

		void Set(int i, (byte Level, BidiClass Override, bool) status)
		{
			_levels[i] = status.Level;
			_work[i] = status.Override == BidiClass.ON ? _class[i] : status.Override;
		}

		static byte Next(byte level, bool isRight) => (byte)(isRight ? level + 1 | 1 : level + 2 & ~1);
	}

	/// <summary>The rules W1 to I2 for characters of one level that follow each other but for what is isolated between them. Writes their levels to <see cref="_lineLevels"/>, as those
	/// beside them are still asked for the ones they had.</summary>
	private void Sequence(ReadOnlySpan<char> text, ReadOnlySpan<int> at, int from, int to, byte paragraph)
	{
		var level = _levels[at[0]];
		var own = level % 2 == 0 ? BidiClass.L : BidiClass.R;
		var before = paragraph;
		for (var i = at[0] - 1; i >= from; i--)
			if (_work[i] != BidiClass.BN)
			{
				before = _levels[i];
				break;
			}
		var after = paragraph;
		if (!IsIsolate(_class[at[^1]]))
			for (var i = at[^1] + 1; i < to; i++)
				if (_work[i] != BidiClass.BN)
				{
					after = _levels[i];
					break;
				}
		var starts = Math.Max(level, before) % 2 == 0 ? BidiClass.L : BidiClass.R;
		var ends = Math.Max(level, after) % 2 == 0 ? BidiClass.L : BidiClass.R;

		// _line is free: only this uses it.
		var t = _line.AsSpan(0, at.Length);
		for (var i = 0; i < t.Length; i++)
			t[i] = _work[at[i]];

		// Marks are as what they stand on, and numbers after Arabic letters are Arabic (W1 to W3).
		var (previous, strong) = (starts, starts);
		for (var i = 0; i < t.Length; i++)
		{
			if (t[i] == BidiClass.NSM)
				t[i] = i > 0 && (IsIsolate(_class[at[i - 1]]) || _class[at[i - 1]] == BidiClass.PDI) ? BidiClass.ON : previous;
			previous = t[i];
			if (t[i] is BidiClass.L or BidiClass.R or BidiClass.AL)
				strong = t[i];
			else if (t[i] == BidiClass.EN && strong == BidiClass.AL)
				t[i] = BidiClass.AN;
		}
		t.Replace(BidiClass.AL, BidiClass.R);
		// One separator between two numbers (W4).
		for (var i = 1; i < t.Length - 1; i++)
			if (t[i - 1] == t[i + 1] && (t[i] == BidiClass.CS && t[i - 1] is BidiClass.EN or BidiClass.AN || t[i] == BidiClass.ES && t[i - 1] == BidiClass.EN))
				t[i] = t[i - 1];
		// Signs beside a number belong to it, others are neutral (W5, W6). Numbers after a letter from left to right are as it is (W7).
		strong = starts;
		// Also one that has become a letter.
		var isNumber = false;
		for (var i = 0; i < t.Length; i++)
		{
			if (t[i] == BidiClass.ET)
			{
				var end = i;
				while (end < t.Length && t[end] == BidiClass.ET)
					end++;
				t[i..end].Fill(isNumber || end < t.Length && t[end] == BidiClass.EN ? BidiClass.EN : BidiClass.ON);
			}
			isNumber = t[i] == BidiClass.EN;
			if (t[i] is BidiClass.ES or BidiClass.CS)
				t[i] = BidiClass.ON;
			else if (t[i] is BidiClass.L or BidiClass.R)
				strong = t[i];
			else if (t[i] == BidiClass.EN && strong == BidiClass.L)
				t[i] = BidiClass.L;
		}

		Brackets(text, at, t, own, starts);

		// What is neutral goes with both its neighbours, or with the level (N1, N2).
		for (var i = 0; i < t.Length;)
		{
			if (!IsNeutral(t[i]))
			{
				i++;
				continue;
			}
			var end = i;
			while (end < t.Length && IsNeutral(t[end]))
				end++;
			var (left, right) = (i > 0 ? Direction(t[i - 1]) : starts, end < t.Length ? Direction(t[end]) : ends);
			t[i..end].Fill(left == right ? left : own);
			i = end;
		}

		for (var i = 0; i < t.Length; i++)
			_lineLevels[at[i]] = (byte)(level % 2 == 0
				? level + (t[i] == BidiClass.L ? 0 : t[i] == BidiClass.R ? 1 : 2)
				: level + (t[i] == BidiClass.R ? 0 : 1));
	}

	/// <summary>Both brackets of a pair go one way: that of the level if something between them does, else that of what is between and before them (N0).</summary>
	private void Brackets(ReadOnlySpan<char> text, ReadOnlySpan<int> at, Span<BidiClass> t, BidiClass own, BidiClass starts)
	{
		Span<(char Closing, int At)> open = stackalloc (char, int)[MostBrackets];
		var count = 0;
		// Which one closes the bracket at a place; 0 for none.
		var closing = _closing.AsSpan(0, at.Length);
		closing.Clear();
		var any = false;
		for (var i = 0; i < t.Length; i++)
		{
			if (t[i] != BidiClass.ON || _class[at[i]] != BidiClass.ON)
				continue;
			var c = text[at[i]];
			var other = Mirrored(c);
			if (other == c)
				continue;
			var category = char.GetUnicodeCategory(c);
			if (category == UnicodeCategory.OpenPunctuation)
			{
				if (count == MostBrackets)
					break;
				open[count++] = (Canonical((char)other), i);
			}
			else if (category == UnicodeCategory.ClosePunctuation)
				for (var k = count - 1; k >= 0; k--)
					if (open[k].Closing == Canonical(c))
					{
						closing[open[k].At] = i;
						(count, any) = (k, true);
						break;
					}
		}
		if (!any)
			return;

		var strong = starts;
		for (var i = 0; i < t.Length; i++)
		{
			if (closing[i] is > 0 and var end)
			{
				var (hasOwn, hasOther) = (false, false);
				for (var k = i + 1; k < end && !hasOwn; k++)
					if (Direction(t[k]) is (BidiClass.L or BidiClass.R) and var found)
						(hasOwn, hasOther) = (found == own, true);
				if (hasOther)
				{
					// Something goes the other way: so do they when what is before them does.
					var way = hasOwn ? own : strong;
					Set(i, way, at, t);
					Set(end, way, at, t);
				}
			}
			if (Direction(t[i]) is (BidiClass.L or BidiClass.R) and var direction)
				strong = direction;
		}

		// The marks on a bracket go with it.
		void Set(int i, BidiClass way, ReadOnlySpan<int> at, Span<BidiClass> t)
		{
			t[i] = way;
			for (i++; i < t.Length && _class[at[i]] == BidiClass.NSM; i++)
				t[i] = way;
		}

		static char Canonical(char c) => c == '\u232A' ? '\u3009' : c;
	}

	private static BidiClass Direction(BidiClass c) => c is BidiClass.EN or BidiClass.AN ? BidiClass.R : c;

	private static bool IsNeutral(BidiClass c) => c is BidiClass.B or BidiClass.S or BidiClass.WS or BidiClass.ON or BidiClass.PDI || IsIsolate(c);

	private static bool IsIsolate(BidiClass c) => c is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI;

	private static bool IsRemoved(BidiClass c) => c is BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF or BidiClass.BN;

	/// <summary>Whether some of a text may go from right to left: it has a letter, a number or a sign that does.</summary>
	private static bool HasRightToLeft(ReadOnlySpan<char> text) => text.ContainsAny(RightToLeft);

	private static readonly SearchValues<char> RightToLeft = SearchValues.Create(
	[
		.. Range(0x590, 0x8FF), '\u200F', '\u202B', '\u202E', '\u2067', .. Range(0xFB1D, 0xFDFF), .. Range(0xFE70, 0xFEFC),
		// The first halves of those from 10800 to 10FFF and from 1E800 to 1EFFF.
		.. Range(0xD802, 0xD803), .. Range(0xD83A, 0xD83B),
	]);

	private static IEnumerable<char> Range(int from, int to) => Enumerable.Range(from, to - from + 1).Select(c => (char)c);

	/// <summary>The class of a character of Unicode 16.</summary>
	internal static BidiClass ClassOf(Rune rune)
	{
		// Span.BinarySearch would box the number.
		var (at, end) = (0, Classes.Length);
		while (end - at > 1)
		{
			var middle = (at + end) / 2;
			if (Classes[middle] >> 5 <= (uint)rune.Value)
				at = middle;
			else
				end = middle;
		}
		var known = Classes[at] & 31;
		if (known != 31)
			return (BidiClass)known;
		return Rune.GetUnicodeCategory(rune) switch
		{
			UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark => BidiClass.NSM,
			UnicodeCategory.SpaceSeparator => BidiClass.WS,
			>= UnicodeCategory.ConnectorPunctuation and <= UnicodeCategory.OtherSymbol => BidiClass.ON,
			_ => BidiClass.L,
		};
	}

	private static int Mirrored(int c)
	{
		if (c < 128 && c is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}') || c > char.MaxValue)
			return c;
		return Pairs.IndexOf((char)c) is >= 0 and var at ? Pairs[at ^ 1] : c;
	}

	// BidiMirroring.txt: one and what it is mirrored, beside each other.
	private const string Pairs =
		"()<>[]{}\u00AB\u00BB\u0F3A\u0F3B\u0F3C\u0F3D\u169B\u169C\u2039\u203A\u2045\u2046\u207D\u207E\u208D\u208E\u2208\u220B\u2209\u220C\u220A\u220D\u2215\u29F5" +
		"\u221F\u2BFE\u2220\u29A3\u2221\u299B\u2222\u29A0\u2224\u2AEE\u223C\u223D\u2243\u22CD\u2245\u224C\u2252\u2253\u2254\u2255\u2264\u2265\u2266\u2267\u2268\u2269\u226A\u226B\u226E\u226F\u2270\u2271" +
		"\u2272\u2273\u2274\u2275\u2276\u2277\u2278\u2279\u227A\u227B\u227C\u227D\u227E\u227F\u2280\u2281\u2282\u2283\u2284\u2285\u2286\u2287\u2288\u2289\u228A\u228B\u228F\u2290\u2291\u2292\u2298\u29B8" +
		"\u22A2\u22A3\u22A6\u2ADE\u22A8\u2AE4\u22A9\u2AE3\u22AB\u2AE5\u22B0\u22B1\u22B2\u22B3\u22B4\u22B5\u22B6\u22B7\u22B8\u27DC\u22C9\u22CA\u22CB\u22CC\u22D0\u22D1\u22D6\u22D7\u22D8\u22D9\u22DA\u22DB" +
		"\u22DC\u22DD\u22DE\u22DF\u22E0\u22E1\u22E2\u22E3\u22E4\u22E5\u22E6\u22E7\u22E8\u22E9\u22EA\u22EB\u22EC\u22ED\u22F0\u22F1\u22F2\u22FA\u22F3\u22FB\u22F4\u22FC\u22F6\u22FD\u22F7\u22FE\u2308\u2309" +
		"\u230A\u230B\u2329\u232A\u2768\u2769\u276A\u276B\u276C\u276D\u276E\u276F\u2770\u2771\u2772\u2773\u2774\u2775\u27C3\u27C4\u27C5\u27C6\u27C8\u27C9\u27CB\u27CD\u27D5\u27D6\u27DD\u27DE\u27E2\u27E3" +
		"\u27E4\u27E5\u27E6\u27E7\u27E8\u27E9\u27EA\u27EB\u27EC\u27ED\u27EE\u27EF\u2983\u2984\u2985\u2986\u2987\u2988\u2989\u298A\u298B\u298C\u298D\u2990\u298E\u298F\u2991\u2992\u2993\u2994\u2995\u2996" +
		"\u2997\u2998\u29A4\u29A5\u29A8\u29A9\u29AA\u29AB\u29AC\u29AD\u29AE\u29AF\u29C0\u29C1\u29C4\u29C5\u29CF\u29D0\u29D1\u29D2\u29D4\u29D5\u29D8\u29D9\u29DA\u29DB\u29E8\u29E9\u29F8\u29F9\u29FC\u29FD" +
		"\u2A2B\u2A2C\u2A2D\u2A2E\u2A34\u2A35\u2A3C\u2A3D\u2A64\u2A65\u2A79\u2A7A\u2A7B\u2A7C\u2A7D\u2A7E\u2A7F\u2A80\u2A81\u2A82\u2A83\u2A84\u2A85\u2A86\u2A87\u2A88\u2A89\u2A8A\u2A8B\u2A8C\u2A8D\u2A8E" +
		"\u2A8F\u2A90\u2A91\u2A92\u2A93\u2A94\u2A95\u2A96\u2A97\u2A98\u2A99\u2A9A\u2A9B\u2A9C\u2A9D\u2A9E\u2A9F\u2AA0\u2AA1\u2AA2\u2AA6\u2AA7\u2AA8\u2AA9\u2AAA\u2AAB\u2AAC\u2AAD\u2AAF\u2AB0\u2AB1\u2AB2" +
		"\u2AB3\u2AB4\u2AB5\u2AB6\u2AB7\u2AB8\u2AB9\u2ABA\u2ABB\u2ABC\u2ABD\u2ABE\u2ABF\u2AC0\u2AC1\u2AC2\u2AC3\u2AC4\u2AC5\u2AC6\u2AC7\u2AC8\u2AC9\u2ACA\u2ACB\u2ACC\u2ACD\u2ACE\u2ACF\u2AD0\u2AD1\u2AD2" +
		"\u2AD3\u2AD4\u2AD5\u2AD6\u2AEC\u2AED\u2AF7\u2AF8\u2AF9\u2AFA\u2E02\u2E03\u2E04\u2E05\u2E09\u2E0A\u2E0C\u2E0D\u2E1C\u2E1D\u2E20\u2E21\u2E22\u2E23\u2E24\u2E25\u2E26\u2E27\u2E28\u2E29\u2E55\u2E56" +
		"\u2E57\u2E58\u2E59\u2E5A\u2E5B\u2E5C\u3008\u3009\u300A\u300B\u300C\u300D\u300E\u300F\u3010\u3011\u3014\u3015\u3016\u3017\u3018\u3019\u301A\u301B\uFE59\uFE5A\uFE5B\uFE5C\uFE5D\uFE5E\uFE64\uFE65" +
		"\uFF08\uFF09\uFF1C\uFF1E\uFF3B\uFF3D\uFF5B\uFF5D\uFF5F\uFF60\uFF62\uFF63";

	// DerivedBidiClass.txt: from which character on (<< 5) which class; 31 is that of its general category.
	private static readonly uint[] Classes =
	[
		0x12, 0x128, 0x147, 0x168, 0x189, 0x1A7, 0x1D2, 0x387, 0x3E8, 0x41F, 0x464, 0x4DF, 0x563, 0x586, 0x5A3, 0x5C6, 0x602, 0x746, 0x77F, 0xFF2,
		0x10A7, 0x10D2, 0x1406, 0x143F, 0x1444, 0x14DF, 0x15B2, 0x15DF, 0x1604, 0x1642, 0x169F, 0x1722, 0x175F, 0x178A, 0x17FF, 0x572A, 0x577F, 0x58CA, 0x5A1F, 0x5D8A,
		0x5DBF, 0x6E8A, 0x6EBF, 0x9040, 0x907F, 0xAB40, 0xAC1F, 0xB120, 0xB15F, 0xB1E4, 0xB23F, 0xB7C1, 0xB7FF, 0xB801, 0xB83F, 0xB861, 0xB89F, 0xB8C1, 0xB8FF, 0xBA01,
		0xC005, 0xC0DF, 0xC10D, 0xC124, 0xC16D, 0xC186, 0xC1AD, 0xC1DF, 0xC36D, 0xC97F, 0xCC05, 0xCD44, 0xCD65, 0xCDAD, 0xCE1F, 0xCE2D, 0xDADF, 0xDBA5, 0xDBDF, 0xDCAD,
		0xDCFF, 0xDDCD, 0xDE02, 0xDF4D, 0xE23F, 0xE24D, 0xE61F, 0xE9AD, 0xF4DF, 0xF62D, 0xF801, 0xFD7F, 0xFE81, 0xFEDF, 0xFF41, 0xFFBF, 0xFFC1, 0x102DF, 0x10341, 0x1037F,
		0x10481, 0x104BF, 0x10501, 0x1053F, 0x10601, 0x10B3F, 0x10BC1, 0x10C0D, 0x11205, 0x112FF, 0x1140D, 0x1195F, 0x11C45, 0x11C7F, 0x12C80, 0x12CDF, 0x12E00, 0x12E3F, 0x13E44, 0x13E9F,
		0x13F40, 0x13F64, 0x13F9F, 0x13FA0, 0x13FDF, 0x14EC0, 0x1503F, 0x15E00, 0x15E24, 0x15F3F, 0x16E00, 0x16E3F, 0x17F24, 0x17F5F, 0x18EE0, 0x18F0A, 0x18FE0, 0x1901F, 0x19080, 0x190BF,
		0x197E0, 0x1981F, 0x198C0, 0x198FF, 0x1A9E0, 0x1AA9F, 0x1AF20, 0x1AF5F, 0x1BE80, 0x1C03F, 0x1C7E4, 0x1C81F, 0x1C9E0, 0x1CA1F, 0x1CB40, 0x1D03F, 0x1E020, 0x1E31F, 0x1E340, 0x1E41F,
		0x1E680, 0x1E6BF, 0x1E6C0, 0x1E6FF, 0x1E700, 0x1E73F, 0x1F0A0, 0x1F0DF, 0x1F7C0, 0x1F8DF, 0x1F8E0, 0x2001F, 0x20940, 0x20A1F, 0x213C0, 0x2141F, 0x21F60, 0x21F9F, 0x26C00, 0x26D3F,
		0x2CDA0, 0x2CDFF, 0x2DD60, 0x2DDDF, 0x2E6A0, 0x2E81F, 0x2FA80, 0x2FAFF, 0x2FB00, 0x2FB64, 0x2FB9F, 0x2FE0A, 0x3001F, 0x301D2, 0x301FF, 0x343C0, 0x3441F, 0x35400, 0x354FF, 0x35500,
		0x3561F, 0x369C0, 0x36A1F, 0x36B40, 0x36D7F, 0x36E80, 0x3701F, 0x37F80, 0x3801F, 0x38760, 0x3881F, 0x38FC0, 0x3901F, 0x39800, 0x39A1F, 0x39A60, 0x39A9F, 0x40172, 0x401DF, 0x401E1,
		0x4021F, 0x40509, 0x40527, 0x4054B, 0x4056E, 0x40590, 0x405AC, 0x405CF, 0x405E6, 0x40604, 0x406BF, 0x40886, 0x408BF, 0x40C12, 0x40CD4, 0x40CF5, 0x40D13, 0x40D36, 0x40D52, 0x40E02,
		0x40E3F, 0x40E82, 0x40F43, 0x40F9F, 0x41002, 0x41143, 0x4119F, 0x41404, 0x41A1F, 0x425C4, 0x425FF, 0x429E0, 0x42A0A, 0x42C1F, 0x4312A, 0x4315F, 0x44243, 0x44264, 0x4429F, 0x466C0,
		0x46F7F, 0x472A0, 0x472DF, 0x48C0A, 0x49102, 0x49380, 0x49D4A, 0x4A01F, 0x4D580, 0x4D5BF, 0x4EECA, 0x4F29F, 0x50000, 0x5201F, 0x59FAA, 0x59FDF, 0x5AE00, 0x5AFFF, 0x5C5EA, 0x5C61F,
		0x63200, 0x6325F, 0x632C0, 0x6341F, 0x64000, 0x643BF, 0x64540, 0x6491F, 0x64A2A, 0x64C00, 0x64F9F, 0x64FE0, 0x6501F, 0x65140, 0x6562A, 0x65800, 0x6599F, 0x65A00, 0x66EFF, 0x66F60,
		0x67BDF, 0x67C00, 0x67FFF, 0x149FC0, 0x14A01F, 0x14CFEA, 0x14D01F, 0x14DE40, 0x14E01F, 0x14E2EA, 0x14E41F, 0x14F10A, 0x14F120, 0x14F17F, 0x1506C0, 0x150704, 0x15081F, 0x1519C0, 0x151A1F, 0x151F00,
		0x151F7F, 0x151F80, 0x151FBF, 0x1525C0, 0x15261F, 0x152BE0, 0x152C1F, 0x153820, 0x1539FF, 0x153BC0, 0x153C1F, 0x154B80, 0x154C1F, 0x154EE0, 0x154F5F, 0x155BC0, 0x155C1F, 0x155E00, 0x155E5F, 0x156B60,
		0x156B9F, 0x157D60, 0x157D9F, 0x1F63A1, 0x1F63DF, 0x1F63E1, 0x1F6523, 0x1F6541, 0x1F6A0D, 0x1FA7DF, 0x1FAA0D, 0x1FB9FF, 0x1FBE0D, 0x1FBFBF, 0x1FCA06, 0x1FCA3F, 0x1FCA46, 0x1FCA9F, 0x1FCAA6, 0x1FCADF,
		0x1FCBE4, 0x1FCC1F, 0x1FCC43, 0x1FCC9F, 0x1FCD24, 0x1FCD7F, 0x1FCE0D, 0x1FDFF2, 0x1FE03F, 0x1FE064, 0x1FE0DF, 0x1FE163, 0x1FE186, 0x1FE1A3, 0x1FE1C6, 0x1FE202, 0x1FE346, 0x1FE37F, 0x1FFC04, 0x1FFC5F,
		0x1FFCA4, 0x1FFD1F, 0x1FFF2A, 0x1FFF9F, 0x202000, 0x20203F, 0x202040, 0x2020FF, 0x2026E0, 0x20280A, 0x202F3F, 0x20314A, 0x20319F, 0x2031A0, 0x20321F, 0x203A00, 0x203FBF, 0x205C22, 0x20601F, 0x2073E0,
		0x20741F, 0x207A00, 0x207A3F, 0x20ADE0, 0x20AE1F, 0x210001, 0x2123FF, 0x212401, 0x21403F, 0x214201, 0x21471F, 0x214801, 0x215CBF, 0x215D61, 0x21673F, 0x216801, 0x21A00D, 0x21A49F, 0x21A605, 0x21A941,
		0x21AD3F, 0x21ADE1, 0x21CC05, 0x21D001, 0x21D57F, 0x21D5A1, 0x21D84D, 0x21DF9F, 0x21E001, 0x21E60D, 0x21E8DF, 0x21EA2D, 0x21EE01, 0x21F05F, 0x21F0C1, 0x22001F, 0x2208E0, 0x220A4A, 0x220CDF, 0x221760,
		0x2217BF, 0x2217C0, 0x22185F, 0x222800, 0x22289F, 0x222E80, 0x222EDF, 0x2238A0, 0x22393F, 0x2239A0, 0x2239DF, 0x223B60, 0x223B9F, 0x223BA0, 0x223C3F, 0x224700, 0x2247DF, 0x225520, 0x22561F, 0x227A80,
		0x227C3F, 0x228960, 0x228A1F, 0x228B40, 0x228BDF, 0x2298C0, 0x2298FF, 0x22B820, 0x22BB1F, 0x22C820, 0x22C89F, 0x22D720, 0x22D81F, 0x22E780, 0x22E81F, 0x230760, 0x23141F, 0x232880, 0x232A1F, 0x233C40,
		0x233C7F, 0x2340E0, 0x23413F, 0x2347E0, 0x2348FF, 0x235340, 0x2353BF, 0x2353C0, 0x23561F, 0x236000, 0x23781F, 0x237C20, 0x237E1F, 0x2387E0, 0x23881F, 0x238820, 0x238A1F, 0x238E00, 0x238E5F, 0x23DEE0,
		0x23E01F, 0x23E860, 0x23EA1F, 0x23FBA4, 0x23FC3F, 0x23FFE0, 0x24001F, 0x248E00, 0x24901F, 0x25FE20, 0x26001F, 0x2D4DC0, 0x2D4E1F, 0x2D5EA0, 0x2D601F, 0x2D66E0, 0x2D681F, 0x2D6880, 0x2D6A1F, 0x2DADA0,
		0x2DAE1F, 0x2DD2E0, 0x2DE01F, 0x379380, 0x3793BF, 0x3793E0, 0x379412, 0x39801F, 0x399AC0, 0x399E02, 0x39A01F, 0x39EA00, 0x3A2CBF, 0x3A2D40, 0x3A2DBF, 0x3A2E72, 0x3A2F7F, 0x3A3060, 0x3A30BF, 0x3A3180,
		0x3A355F, 0x3A35C0, 0x3A3D3F, 0x3AF9C2, 0x3B0000, 0x3B401F, 0x3B46E0, 0x3B477F, 0x3B4DA0, 0x3B4EBF, 0x3B4EC0, 0x3B509F, 0x3B50A0, 0x3B537F, 0x3C29E0, 0x3C521F, 0x3C5FE4, 0x3C9A1F, 0x3CBFE0, 0x3CFC1F,
		0x3D0001, 0x3D1A1F, 0x3D2001, 0x3D289F, 0x3D2961, 0x3D8E2D, 0x3DDE1F, 0x3E2002, 0x3E216A, 0x3E21BF, 0x3E2200, 0x3E25FF, 0x3E2600, 0x3E2D5F, 0x3E2E00, 0x3E35BF, 0x3E3CC0, 0x3E4C1F, 0x3F7E02, 0x40001F,
		0x1C00032, 0x1C0201F,
	];
}
