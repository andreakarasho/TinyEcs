using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Carets, selections and clicks of text fields, against the letters in the picture.</summary>
public sealed class UiFieldPaintTests : UiScene
{
	private const int Size = 200;

	private readonly record struct Letter(int Index, int Left, int Top, int Right, int Bottom)
	{
		public int Middle => (Left + Right) / 2;
	}

	private ulong _field;
	private float _time;

	private ActiveTextEdit Edit => _h.App.GetResource<ActiveTextEdit>();

	/// <param name="kind">One entity: "node", "code" (its lines break at \n) or "wrapped" (at the width too).
	/// UiTextField: "field", "password" or "lines".</param>
	private void Spawn(string kind, string text, ushort fontSize, float width, TextSpacing? spacing, float x = 10, float y = 10)
	{
		_h.App.AddPlugin(new UiTextEditPlugin());
		if (kind is "node" or "code" or "wrapped")
		{
			var node = Node(x, y, width, 150).Set(new Text(text)).Set(new TextColor(White))
				.Set(new TextWrap(kind == "wrapped" ? TextWrapKind.Words : TextWrapKind.None))
				.Set(new TextInput()).Set(new EditableText { Multiline = kind != "node" }).Set(new Interaction());
			if (fontSize > 0)
				node.Set(new TextFont { Size = fontSize });
			Edge(ref node.Get<UiNode>());
			node.Get<UiNode>().Padding = UiRect.All(3);
			_field = node.ID;
		}
		else
		{
			var frame = Node(x, y, width, 150);
			Edge(ref frame.Get<UiNode>());
			_h.App.AddSystem((Commands c, Res<ActiveTextEdit> edit) => _field = UiTextField.Spawn(c, edit.Value.Measurer, c.Entity(frame.ID), new UiTextFieldOptions
			{
				ContentOffset = new(3, 3), Font = new TextFont { Size = fontSize }, Color = White, Initial = text,
				Masked = kind == "password", MaskChar = 'H', Multiline = kind == "lines", WrapWidth = (int)width,
			})).InStage(Stage.Startup).Build();
			Frames();
		}
		if (spacing is { } s)
			_h.App.GetWorld().Set(_field, s);
		Frames(3);

		static void Edge(ref UiNode node) => (node.Border, node.BorderInLayout) = (UiRect.All(3), true);
	}

	private Vector4[] Picture() => [.. Enumerable.Range(0, Size * Size).Select(i => At(i % Size, i / Size))];

	// The letters are all H: a line is a run of rows with ink, a letter a run of columns in the row of its crossbar.
	private static List<Letter> Letters(Vector4[] picture, string text)
	{
		bool Ink(int x, int y) => picture[y * Size + x].X > 100;
		var letters = new List<Letter>();
		for (var top = 0; top < Size; top++)
		{
			var bottom = top;
			while (bottom < Size && Enumerable.Range(0, Size).Any(x => Ink(x, bottom)))
				bottom++;
			if (bottom == top)
				continue;
			var bar = Enumerable.Range(top, bottom - top).MaxBy(y => Enumerable.Range(0, Size).Count(x => Ink(x, y)));
			for (var x = 0; x < Size; x++)
			{
				var left = x;
				while (Ink(x, bar))
					x++;
				if (x > left)
					letters.Add(new(text.IndexOf('H', letters.Count > 0 ? letters[^1].Index + 1 : 0), left, top, x, bottom));
			}
			top = bottom;
		}
		Assert.Equal(text.Count(c => c == 'H'), letters.Count);
		return letters;
	}

	private Vector4[] With(int from, int to)
	{
		_h.App.GetResource<InputFocus>().Entity = _field;
		Frames(1);
		(Edit.State.SelectStart, Edit.State.SelectEnd, Edit.State.Cursor) = (from, to, to);
		Frames(3);
		return Picture();
	}

	private void Mouse(int x, int y, bool down)
	{
		var mouse = _h.App.GetResource<MouseInput>();
		mouse.SetSnapshot(new(x + 0.5f, y + 0.5f), down ? MouseButtons.Left : MouseButtons.None);
		mouse.Update(_time += 16);
		Frames(1);
	}

	private int Click(int x, int y)
	{
		_h.App.GetResource<Time>().Total += 1000; // no double click
		foreach (var down in new[] { false, true, true, true, false })
			Mouse(x, y, down);
		return Edit.State.Cursor;
	}

	// For every letter: a caret on both sides of it, the selection of it alone, clicks on both sides, a drag to the last one.
	private void CaretSelectionAndClicksAreOnTheLetters(string text)
	{
		Edit.CaretBlinkHold = true;
		var plain = Picture();
		var letters = Letters(plain, text);
		foreach (var letter in letters)
		{
			var line = letters.Where(l => l.Top == letter.Top).ToList();
			var next = line.FirstOrDefault(l => l.Index == letter.Index + 1);
			var previous = line.FirstOrDefault(l => l.Index == letter.Index - 1);

			IsCaret(letter.Index, previous == default ? letter.Left - 6 : previous.Right, letter.Left);
			if (letter == line[^1] && (letter.Index + 1 == text.Length || text[letter.Index + 1] == '\n'))
				IsCaret(letter.Index + 1, letter.Right, letter.Right + 6);

			var selected = With(letter.Index, letter.Index + 1);
			foreach (var other in letters)
				foreach (var y in new[] { other.Top + 2, other.Bottom - 3 })
					Assert.True((selected[y * Size + other.Middle] != plain[y * Size + other.Middle]) == (other == letter),
						$"{letter.Index} selected, at {other} {y}: {selected[y * Size + other.Middle]}");

			foreach (var y in new[] { letter.Top + 1, letter.Bottom - 2 })
			{
				Assert.True(letter.Index == Click(letter.Left + 1, y), $"left of {letter} at {y}: {Edit.State.Cursor}");
				if (next != default || letter.Index + 1 == text.Length || text[letter.Index + 1] == '\n')
					Assert.True(letter.Index + 1 == Click(letter.Right - 2, y), $"right of {letter} at {y}: {Edit.State.Cursor}");
			}
		}

		var (first, last) = (letters[0], letters[^1]);
		_h.App.GetResource<Time>().Total += 1000;
		foreach (var at in new[] { first, first, first, last, last })
			Mouse(at.Left + 1, (at.Top + at.Bottom) / 2, true);
		Mouse(last.Left + 1, (last.Top + last.Bottom) / 2, false);
		Assert.Equal((first.Index, last.Index), (Edit.State.SelectStart, Edit.State.SelectEnd));

		void IsCaret(int index, int from, int to)
		{
			var letter = letters.FirstOrDefault(l => l.Index == index, letters.LastOrDefault(l => l.Index == index - 1));
			var with = With(index, index);
			var changed = Enumerable.Range(0, Size * Size).Where(i => with[i] != plain[i]).Select(i => (X: i % Size, Y: i / Size)).ToList();
			Assert.True(changed.Count > 0, $"no caret at {index}");
			var (left, right, top, bottom) = (changed.Min(p => p.X), changed.Max(p => p.X) + 1, changed.Min(p => p.Y), changed.Max(p => p.Y) + 1);
			Assert.True(left >= from - 2 && right <= to + 2 * MathF.Max(1, _h.App.GetResource<UiZoom>().Value) && Math.Abs(top - letter.Top) <= 2 && bottom >= letter.Bottom && bottom <= letter.Bottom + 8,
				$"caret {index}: x {left}..{right}, y {top}..{bottom}; between {from} and {to} of {letter}");
		}
	}

	[GpuTheory]
	[InlineData("node")]
	[InlineData("code")]
	[InlineData("wrapped")]
	[InlineData("field")]
	[InlineData("password")]
	[InlineData("lines")]
	public void WarmFrameOfAFocusedFieldAllocatesNothing(string kind)
	{
		Start(size: Size);
		_h.App.GetResource<UiScale>().Value = 1.5f;
		Spawn(kind, kind is "code" or "wrapped" or "lines" ? "HH\nHHHH HHH\nH" : "HHHH", 22, 110, new TextSpacing { Letters = 3, LineHeight = 30 });
		With(1, 3);
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			_h.App.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	// The layout gives such a text a size of its own, which no scale changes.
	[GpuTheory]
	[InlineData("node", 1f)]
	[InlineData("code", 1f)]
	[InlineData("node", 2f)]
	public void FieldWithoutAFont(string kind, float scale)
	{
		Start(size: Size);
		_h.App.GetResource<UiScale>().Value = scale;
		_h.App.GetResource<UiZoom>().Value = scale;
		Spawn(kind, "HHHH", 0, 90, null, 5, 5);
		CaretSelectionAndClicksAreOnTheLetters("HHHH");
	}

	public static IEnumerable<object[]> Spaced()
	{
		foreach (var kind in new[] { "node", "code", "wrapped", "field", "password", "lines" })
			foreach (var (letters, line) in new[] { (0f, 0f), (8f, 0f), (0f, 40f), (3.4f, 28.7f) })
				yield return [kind, letters, line];
	}

	[GpuTheory]
	[MemberData(nameof(Spaced))]
	public void SpacedText(string kind, float letters, float line)
	{
		Start(size: Size);
		var text = kind is "node" or "field" or "password" ? "HHHH" : "HH\nHHHH HHH\nH";
		Spawn(kind, text, 22, kind is "wrapped" or "lines" ? 110 : 180, new TextSpacing { Letters = letters, LineHeight = line });
		CaretSelectionAndClicksAreOnTheLetters(text);
	}

	public static IEnumerable<object[]> Scaled()
	{
		foreach (var kind in new[] { "node", "code", "wrapped", "field", "password", "lines" })
			foreach (var (scale, zoom) in new[] { (0.5f, 1f), (1.5f, 1f), (2f, 1f), (1f, 1.5f), (2f, 1.5f), (1.5f, 1.2f) })
				foreach (var spaced in new[] { false, true })
					yield return [kind, scale, zoom, spaced];
	}

	// 17: not a whole size at half and at one and a half.
	[GpuTheory]
	[MemberData(nameof(Scaled))]
	public void ScaledUi(string kind, float scale, float zoom, bool spaced)
	{
		Start(size: Size);
		_h.App.GetResource<UiScale>().Value = scale;
		_h.App.GetResource<UiZoom>().Value = zoom;
		var text = kind is "node" or "field" or "password" ? "HHHH" : "HH\nHHH HHH\nH";
		Spawn(kind, text, 17, kind is "wrapped" or "lines" ? 75 : 120, spaced ? new TextSpacing { Letters = 3.4f, LineHeight = 25.3f } : null);
		CaretSelectionAndClicksAreOnTheLetters(text);
	}

	public static IEnumerable<object[]> Placed()
	{
		foreach (var beside in new[] { "nothing", "button", "button and gap", "button of 30 %", "scrollbar" })
			foreach (var alignment in new[] { TextAlignment.Left, TextAlignment.Center, TextAlignment.Right })
				foreach (var kind in new[] { "wrapped", "code", "node" })
					if (beside != "nothing" || alignment != TextAlignment.Left)
						yield return [kind, beside, alignment];
	}

	// The lines are as wide as what is beside them leaves, and stand at the left, in the middle or at the right of the widest.
	[GpuTheory]
	[MemberData(nameof(Placed))]
	public void TextBesideAChildAndAligned(string kind, string beside, TextAlignment alignment)
	{
		Start(size: Size);
		var text = kind switch { "node" => "HHHH", "code" => "HH\nHHH HHH\nH", _ => "HH\nHHH HHH HHHHH H\nH" };
		Spawn(kind, text, 17, kind == "wrapped" ? 115 : 170, new TextSpacing { Letters = 3 });
		var world = _h.App.GetWorld();
		world.Set(_field, new TextJustify(alignment));
		ref var node = ref world.Get<UiNode>(_field);
		if (beside == "scrollbar")
			(node.Overflow, node.ScrollbarWidth) = (Overflow.Scroll, 25);
		else if (beside != "nothing")
			world.Entity(_field).AddChild(world.Entity().Set(UiNode.Default with { Width = beside == "button of 30 %" ? Val.Percent(30) : Val.Px(25), Height = Val.Px(10) }).ID);
		if (beside == "button and gap")
			node.ColumnGap = Val.Px(8);
		world.Set(_field, node);
		Frames(3);
		CaretSelectionAndClicksAreOnTheLetters(text);
	}
}
