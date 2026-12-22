using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;
using UiText = TinyEcs.Bevy.UI.Text;
using BevyStage = TinyEcs.Bevy.Stage;

namespace TinyEcs.Tests;

// The text editor (UiTextEditPlugin) on a SELF-EDITABLE node: one entity with
// Text + TextInput + EditableText, focused by a press on it.
// See UiBevyTests: Clay's process-global context forbids parallel UI tests.
[Collection("ClayUi")]
public class UiTextFieldTests
{
	private static App MakeApp()
	{
		var world = new World();
		var app = new App(world, ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		app.AddPlugin(new UiTextEditPlugin());
		return app;
	}

	private static ulong SpawnField(App app, string initial = "", float x = 100, float y = 100, bool masked = false, bool code = false)
	{
		ulong id = 0;
		app.AddSystem((Commands c) =>
		{
			var e = c.Spawn()
				.Insert(new UiNode
				{
					Display = Display.Flex,
					PositionType = PositionType.Absolute,
					Left = Val.Px(x), Top = Val.Px(y),
					Width = Val.Px(200), Height = Val.Px(30),
				})
				.Insert(new BackgroundColor(UiColor.White))
				.Insert(new Interaction())
				.Insert(new FocusPolicy { Block = true })
				.Insert(new UiText(masked ? string.Empty : initial))
				.Insert<TextInput>()
				.Insert(new EditableText { Multiline = code });
			if (masked) e.Insert(new MaskedText { Value = initial, MaskChar = '*' });
			id = e.Id;
		})
		.InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		return id;
	}

	// The second Update is for what the first one's edit changes a frame later.
	private static void Type(App app, string text)
	{
		foreach (var ch in text)
			app.SendEvent(new CharInput { Value = ch });
		app.Update();
		app.Update();
	}

	private static void Click(App app, float x, float y)
	{
		var pointer = app.GetResource<UiPointer>();
		pointer.Position = new Vector2(x, y);
		pointer.Down = true;
		app.Update();
		pointer.Down = false;
		app.Update();
	}

	private static void PressKey(App app, KeyCode key, params KeyCode[] held)
	{
		var kb = app.GetResource<KeyboardInput>();
		if (held.Length > 0)
		{
			kb.SetSnapshot(held);
			kb.Update(0f);
			app.Update();
		}
		var down = new KeyCode[held.Length + 1];
		held.CopyTo(down, 0);
		down[held.Length] = key;
		kb.SetSnapshot(down);
		kb.Update(0f);
		app.Update();
		kb.SetSnapshot([]);
		kb.Update(0f);
		app.Update();
		// One more idle frame so the release edge is history (the editor drops the
		// text of a Ctrl chord whose letter was down or just released).
		kb.Update(0f);
		app.Update();
	}

	private static string Value(App app, ulong field) => app.GetWorld().Entity(field).Get<UiText>().Value;

	[Fact]
	public void Click_focuses_and_typing_edits_text()
	{
		var app = MakeApp();
		var field = SpawnField(app);

		Click(app, 110, 110);
		Assert.Equal(field, app.GetResource<InputFocus>().Entity);
		Assert.Equal(field, app.GetResource<ActiveTextEdit>().Entity);

		Type(app, "hi");

		Assert.Equal("hi", Value(app, field));
	}

	// Selecting by drag, over a mouse the host feeds in its own space, half as large as the layout's.
	[Theory]
	[InlineData(1f)]
	[InlineData(2f)]
	public void Dragging_selects_up_to_the_glyph_under_the_mouse(float mouseToLayout)
	{
		var app = MakeApp();
		SpawnField(app, initial: "abcdefghij");
		app.GetResource<UiClayContext>().MouseToLayout = new Vector2(mouseToLayout);
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, 110, 110);
		var letter = edit.WidthUpTo(1);
		var left = app.GetResource<SelfEditOverlay>().TextX;

		app.GetResource<Time>().Total += 1000f; // no double click with the one above
		var time = 1000f;
		void Hold(float x)
		{
			var pointer = app.GetResource<UiPointer>();
			(pointer.Position, pointer.Down) = (new Vector2(x, 110), true);
			var mouse = app.GetResource<MouseInput>();
			mouse.SetSnapshot(pointer.Position / mouseToLayout, MouseButtons.Left);
			mouse.Update(time += 16f);
			app.Update();
		}
		Hold(left + letter * 2.1f);
		Hold(left + letter * 2.1f);
		Hold(left + letter * 7.1f);

		Assert.Equal((2, 7), (edit.State.SelectStart, edit.State.SelectEnd));
	}

	// A limit trims typing at write-back: the overflow comes off the insert at the caret, not the tail.
	[Fact]
	public void A_text_limit_refuses_the_overflow_at_the_caret()
	{
		var app = MakeApp();
		var field = SpawnField(app, "ab");
		app.GetWorld().Set(field, new TextLimit { MaxChars = 3, DigitsOnly = false });
		Click(app, 110, 110);
		Type(app, "xyz");
		// The click put the caret after "a": "axyzb" keeps the first of the insert.
		Assert.Equal("axb", Value(app, field));
		Assert.Equal(2, app.GetResource<ActiveTextEdit>().State.Cursor);

		Assert.Equal(("abc", 2), new TextLimit { MaxChars = 3 }.ApplyAt("abxyc", 4));
		Assert.Equal(("abc", 0), new TextLimit { MaxChars = 3 }.ApplyAt("xabc", 1));
		Assert.Equal(("12", 1), new TextLimit { DigitsOnly = true }.ApplyAt("1a2", 2));
		// Within the limit: the same string, so a focused field costs nothing per frame.
		var fits = new string('7', 3);
		Assert.Same(fits, new TextLimit { MaxChars = 3, DigitsOnly = true }.ApplyAt(fits, 2).Value);
		Assert.Equal((fits, 2), new TextLimit { MaxChars = 3 }.ApplyAt(fits, 2));
	}

	[Fact]
	public void Backspace_deletes_and_changed_fires()
	{
		var app = MakeApp();
		var field = SpawnField(app);
		var changed = 0;
		app.AddObserver<On<TextEditChanged>>(_ => changed++);

		Click(app, 110, 110);
		Type(app, "ab");
		Assert.Equal("ab", Value(app, field));
		Assert.Equal(1, changed);

		Type(app, "\b");
		Assert.Equal("a", Value(app, field));
		Assert.Equal(2, changed);
	}

	[Fact]
	public void Home_then_typing_inserts_at_caret()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "world");

		Click(app, 290, 110);
		PressKey(app, KeyCode.Home);
		Type(app, ">");

		Assert.Equal(">world", Value(app, field));
	}

	[Fact]
	public void Blur_on_outside_press_stops_editing()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "keep");

		Click(app, 110, 110);
		Assert.Equal(field, app.GetResource<InputFocus>().Entity);

		Click(app, 500, 500); // bare canvas
		Assert.Equal(0ul, app.GetResource<InputFocus>().Entity);

		Type(app, "x");
		Assert.Equal("keep", Value(app, field));
	}

	[Fact]
	public void Enter_fires_submit_with_value()
	{
		var app = MakeApp();
		SpawnField(app);
		string? submitted = null;
		app.AddObserver<On<TextEditSubmit>>(t => submitted = t.Event.Value);

		Click(app, 110, 110);
		Type(app, "go");
		PressKey(app, KeyCode.Enter);

		Assert.Equal("go", submitted);
	}

	// VS Code's line keys in a code field: each edit is one undo step, the caret stays on its text.
	[Fact]
	public void Code_fields_take_the_line_keys()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "a\n  b\nc", code: true);
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, 110, 110);
		void Caret(int at) { edit.State.Cursor = edit.State.SelectStart = edit.State.SelectEnd = at; }

		Caret(5); // in "  b"
		PressKey(app, KeyCode.Down, KeyCode.LeftAlt);
		Assert.Equal("a\nc\n  b", Value(app, field));
		Assert.Equal(7, edit.State.Cursor);
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("a\n  b\nc", Value(app, field));

		Caret(5);
		PressKey(app, KeyCode.Down, KeyCode.LeftAlt, KeyCode.LeftShift);
		Assert.Equal("a\n  b\n  b\nc", Value(app, field));
		PressKey(app, KeyCode.K, KeyCode.LeftControl, KeyCode.LeftShift);
		Assert.Equal("a\n  b\nc", Value(app, field));

		Caret(5);
		PressKey(app, KeyCode.Home); // to the first non-space, again to column 0
		Assert.Equal(4, edit.State.Cursor);
		PressKey(app, KeyCode.Home);
		Assert.Equal(2, edit.State.Cursor);

		edit.State.SelectStart = 0; edit.State.SelectEnd = edit.State.Cursor = 7;
		PressKey(app, KeyCode.Tab, KeyCode.LeftShift);
		Assert.Equal("a\nb\nc", Value(app, field));
		PressKey(app, KeyCode.Tab);
		Assert.Equal("    a\n    b\n    c", Value(app, field));
	}

	[Fact]
	public void Enter_keeps_the_indent_and_opens_a_bracket()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "  f {}", code: true);
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, 110, 110);
		edit.State.Cursor = edit.State.SelectStart = edit.State.SelectEnd = 5;
		PressKey(app, KeyCode.Enter);
		Assert.Equal("  f {\n      \n  }", Value(app, field));
		Assert.Equal(12, edit.State.Cursor);
	}

	[Fact]
	public void Word_stops_are_vs_codes()
	{
		var b = new System.Text.StringBuilder("foo.bar  baz");
		Assert.Equal(9, UiTextEditPlugin.WordLeft(b, 11, false));
		Assert.Equal(4, UiTextEditPlugin.WordLeft(b, 7, false));
		Assert.Equal(3, UiTextEditPlugin.WordLeft(b, 4, false));
		Assert.Equal(7, UiTextEditPlugin.WordLeft(b, 9, true)); // 2+ spaces go alone
		Assert.Equal(3, UiTextEditPlugin.WordRight(b, 0, false));
		Assert.Equal(4, UiTextEditPlugin.WordRight(b, 3, false));
	}

	[Fact]
	public void SelectAll_then_typing_replaces()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "old text");

		Click(app, 110, 110);
		PressKey(app, KeyCode.A, KeyCode.LeftControl);
		Type(app, "n");

		Assert.Equal("n", Value(app, field));
	}

	[Fact]
	public void Masked_field_edits_the_secret_and_shows_the_mask()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "pw", masked: true);

		Click(app, 110, 110);
		PressKey(app, KeyCode.End);
		Type(app, "x");

		Assert.Equal("pwx", app.GetWorld().Entity(field).Get<MaskedText>().Value);
		app.Update(); // the mask mirrors in the next PreUpdate
		Assert.Equal("***", Value(app, field));
	}

	[Fact]
	public void Copy_paste_goes_through_the_clipboard_resource()
	{
		var app = MakeApp();
		var backend = new FakeClipboard();
		app.GetResource<UiClipboard>().Backend = backend;
		var field = SpawnField(app, initial: "abc");

		Click(app, 110, 110);
		PressKey(app, KeyCode.A, KeyCode.LeftControl);
		PressKey(app, KeyCode.C, KeyCode.LeftControl);
		Assert.Equal("abc", backend.Text);

		PressKey(app, KeyCode.End);
		PressKey(app, KeyCode.V, KeyCode.LeftControl);
		Assert.Equal("abcabc", Value(app, field));
	}

	[Fact]
	public void Refused_os_write_keeps_the_copy_in_app()
	{
		var clip = new UiClipboard { Backend = new FakeClipboard { Refuse = true } };
		clip.Text = "mine";
		Assert.True(clip.OsRefusedWrite);
		Assert.Equal("mine", clip.Text);
	}

	[Fact]
	public void Focused_field_consumes_typing_keys_but_not_enter()
	{
		var app = MakeApp();
		SpawnField(app);
		Click(app, 110, 110);

		var kb = app.GetResource<KeyboardInput>();
		var seen = new List<string>();
		app.AddSystem((Res<KeyboardInput> k) =>
		{
			if (k.Value.IsPressedOnce(KeyCode.W)) seen.Add("W");
			if (k.Value.IsPressedOnce(KeyCode.Enter)) seen.Add("Enter");
		}).InStage(BevyStage.Update).Build();

		kb.SetSnapshot([KeyCode.W]); kb.Update(0f); app.Update();
		kb.SetSnapshot([]); kb.Update(0f); app.Update();
		kb.SetSnapshot([KeyCode.Enter]); kb.Update(0f); app.Update();

		Assert.Equal(new[] { "Enter" }, seen);
	}

	// A border in the layout moves the text: a click lands on the glyph drawn under it.
	[Theory]
	[InlineData(0f)]
	[InlineData(10f)]
	public void A_click_finds_the_glyph_inside_a_border_in_the_layout(float border)
	{
		var app = MakeApp();
		ulong glyph = 0;
		app.AddSystem((Commands c) =>
		{
			var frame = c.Spawn().Insert(new UiNode
			{
				Display = Display.Flex, PositionType = PositionType.Absolute, Left = Val.Px(100), Top = Val.Px(100), Width = Val.Px(200), Height = Val.Px(40),
				Border = UiRect.All(border), BorderInLayout = true,
			}).Insert(new BackgroundColor(UiColor.White)).Insert(new Interaction());
			glyph = UiTextField.Spawn(c, TextEditMeasurer.For(app.GetResource<UiTextMeasure>().Measurer), frame,
				new UiTextFieldOptions { ContentOffset = new Vector2(4, 4), Font = new TextFont { Size = 16 }, Color = UiColor.Black, Initial = "hello world" });
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.Update();
		var text = app.GetWorld().Entity(glyph).Get<ComputedNode>();
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, text.Position.X + 1, text.Position.Y + 1);
		app.Update();
		Click(app, text.Position.X + edit.CaretXY(5).X + 1, text.Position.Y + 1);
		Assert.Equal(glyph, edit.Entity);
		Assert.Equal(5, edit.State.Cursor);
	}

	[Fact]
	public void Wrapped_multiline_field_spawned_by_UiTextField_inserts_newlines()
	{
		var app = MakeApp();
		ulong glyph = 0;
		app.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
		{
			var frame = c.Spawn().Insert(new UiNode
			{
				PositionType = PositionType.Absolute,
				Left = Val.Px(50), Top = Val.Px(50), Width = Val.Px(300), Height = Val.Px(200),
			}).Insert(new BackgroundColor(UiColor.White));
			glyph = UiTextField.Spawn(c, edit.Value.Measurer, frame, new UiTextFieldOptions
			{
				Font = new TextFont { FontId = 0, Size = 16 },
				Color = UiColor.Black,
				Initial = "a",
				Multiline = true,
				WrapWidth = 280,
			});
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		// What a host draws the value in.
		Assert.Equal(UiColor.Black, app.GetWorld().Entity(glyph).Get<TextColor>().Value);

		app.GetResource<InputFocus>().Entity = glyph;
		app.Update();
		PressKey(app, KeyCode.End);
		PressKey(app, KeyCode.Enter);
		Type(app, "b");

		Assert.Equal("a\nb", app.GetWorld().Entity(glyph).Get<MultilineText>().Value);
	}

	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void A_code_fields_box_follows_the_caret(bool scrollsX, bool scrollsY)
	{
		var app = MakeApp();
		ulong view = 0, field = 0;
		app.AddSystem((Commands c) =>
		{
			var box = c.Spawn()
				.Insert(new UiNode { PositionType = PositionType.Absolute, Width = Val.Px(100), Height = Val.Px(60), OverflowX = scrollsX ? Overflow.Scroll : Overflow.Visible, OverflowY = scrollsY ? Overflow.Scroll : Overflow.Visible })
				.Insert(new BackgroundColor(UiColor.White))
				.Insert(new ScrollPosition());
			var code = c.Spawn()
				.Insert(new UiNode { Width = Val.Px(600), Height = Val.Px(400), FlexShrink = 0f })
				.Insert(new Interaction()).Insert(new FocusPolicy { Block = true })
				.Insert(new UiText("a")).Insert(new TextFont { Size = 16 }).Insert(new TextWrap { Kind = TextWrapKind.None })
				.Insert<TextInput>().Insert(new EditableText { Multiline = true });
			box.AddChild(code);
			(view, field) = (box.Id, code.Id);
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();

		for (var i = 0; i < 8; i++) PressKey(app, KeyCode.Enter);
		Type(app, new string('w', 40));
		app.Update();
		app.Update();
		var at = app.GetWorld().Get<ScrollPosition>(view);
		Assert.Equal((scrollsX, scrollsY), (at.OffsetX > 0, at.OffsetY > 0));

		PressKey(app, KeyCode.Home);
		app.Update();
		app.Update();
		Assert.True(app.GetWorld().Get<ScrollPosition>(view).OffsetX < 20);
	}

	[Theory]
	[InlineData("node")]
	[InlineData("masked")]
	[InlineData("lines")]
	[InlineData("spawned")]
	[InlineData("spawned masked")]
	[InlineData("spawned lines")]
	public void A_focused_field_allocates_nothing_once_warm(string kind)
	{
		var app = MakeApp();
		var (masked, lines) = (kind.Contains("masked"), kind.Contains("lines"));
		var text = lines ? "some words\nand a second line of them" : "some words";
		ulong field = 0;
		if (!kind.StartsWith("spawned"))
			field = SpawnField(app, text, masked: masked, code: lines);
		else
		{
			app.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
			{
				var frame = c.Spawn().Insert(new UiNode { PositionType = PositionType.Absolute, Width = Val.Px(200), Height = Val.Px(100) })
					.Insert(new BackgroundColor(UiColor.White));
				field = UiTextField.Spawn(c, edit.Value.Measurer, frame, new UiTextFieldOptions
				{
					Font = new TextFont { Size = 16 }, Color = UiColor.Black, Initial = text, Masked = masked, Multiline = lines, WrapWidth = 100,
				});
			}).InStage(BevyStage.Startup).SingleThreaded().Build();
			app.RunStartup();
		}
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();
		var editor = app.GetResource<ActiveTextEdit>();
		Assert.Equal(field, editor.Entity);
		// The caret and both ends of the selection inside the text.
		(editor.State.SelectStart, editor.State.SelectEnd, editor.State.Cursor) = (2, text.Length - 3, text.Length - 3);
		for (var i = 0; i < 60; i++) app.Update();

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++) app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	private sealed class FakeClipboard : IClipboardBackend
	{
		public string Text = string.Empty;
		public bool Refuse;
		public string? Get() => Text;
		public bool Set(string text)
		{
			if (Refuse) return false;
			Text = text;
			return true;
		}
	}
}
