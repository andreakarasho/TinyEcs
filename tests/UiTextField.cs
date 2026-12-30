using System;
using System.Numerics;
using System.Linq;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using Xunit;
using StbTextEdit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;
using UiText = TinyEcs.Bevy.UI.Text;
using BevyStage = TinyEcs.Bevy.Stage;

namespace TinyEcs.Tests;

// The text editor (UiTextEditPlugin) on a SELF-EDITABLE node: one entity with
// Text + TextInput + EditableText, focused by a press on it.
[Collection("Ui")]
public class UiTextFieldTests
{
	private static App MakeApp(ITextMeasurer measurer = null)
	{
		var world = new World();
		var app = new App(world, ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600), TextMeasurer = measurer });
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

	/// The caret stays beside the padding, whatever the padding is given in.
	[Fact]
	public void The_caret_of_a_field_with_a_padding_in_parts_of_the_surface()
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: new string('a', 60));
		ref var node = ref app.GetWorld().Get<UiNode>(field);
		(node.Padding, node.Border, node.BorderInLayout) = (new(Val.Vw(2), Val.Vw(2), Val.Vw(2), Val.Vw(2)), new(Val.Percent(1), default, default, default), true);
		app.GetWorld().Entity(field).SetChanged<UiNode>();
		app.Update();
		Click(app, 110, 110);
		PressKey(app, KeyCode.End);
		// 2% of 800, beside a caret of 2; the text is longer.
		Assert.Equal(300 - 16 - 2, app.GetResource<SelfEditOverlay>().CaretX);
	}

	// Selecting by drag, over a mouse the host feeds in its own space, half as large as the layout's.
	[Theory]
	[InlineData(1f, 0)]
	[InlineData(2f, 0)]
	[InlineData(1f, MathF.PI)]
	[InlineData(1f, MathF.PI / 2)]
	public void Dragging_selects_up_to_the_glyph_under_the_mouse(float mouseToLayout, float rotation)
	{
		var app = MakeApp();
		var field = SpawnField(app, initial: "abcdefghij");
		app.GetWorld().Set(field, UiTransform.FromRotation(rotation));
		app.Update();
		// Around the middle of the field.
		Vector2 At(float x) => Vector2.Transform(new(x, 110), Matrix3x2.CreateRotation(rotation, new(200, 115)));
		app.GetResource<UiLayoutContext>().MouseToLayout = new Vector2(mouseToLayout);
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, At(110).X, At(110).Y);
		var letter = edit.WidthUpTo(1);
		var left = app.GetResource<SelfEditOverlay>().TextX;

		app.GetResource<Time>().Total += 1000f; // no double click with the one above
		var time = 1000f;
		void Hold(float x)
		{
			var pointer = app.GetResource<UiPointer>();
			(pointer.Position, pointer.Down) = (At(x), true);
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

	[Fact]
	public void A_field_on_the_surface_of_a_camera_is_clicked_and_typed_into()
	{
		var app = MakeApp();
		var here = SpawnField(app, "ab");
		app.GetResource<UiSurface>().Cameras.Add(new(900, new(400, 300)));
		var world = app.GetWorld();
		var there = world.Entity().Set(world.Get<UiNode>(here)).Set(new BackgroundColor(UiColor.White)).Set(new Interaction()).Set(new FocusPolicy { Block = true })
			.Set(new UiText("cd")).Set(new TextInput()).Set(new EditableText()).Set(new UiTargetCamera(900)).ID;
		app.Update();
		app.Update();
		app.GetResource<UiLayoutContext>().PointerCamera = 900;
		Click(app, 290, 110);
		Type(app, "x");
		Assert.Equal(("ab", "cdx"), (Value(app, here), Value(app, there)));
		app.GetResource<UiLayoutContext>().PointerCamera = 0;
		Click(app, 290, 110);
		Type(app, "y");
		Assert.Equal(("aby", "cdx"), (Value(app, here), Value(app, there)));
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

	// ── characters of two UTF-16 units ──────────────────────────────────────

	private const string Emoji = "\U0001F600";

	private static void SetCaret(ActiveTextEdit edit, int at) => (edit.State.Cursor, edit.State.SelectStart, edit.State.SelectEnd) = (at, at, at);

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Arrows_step_over_a_whole_emoji(bool code)
	{
		var app = MakeApp();
		SpawnField(app, "a" + Emoji + Emoji + "b", code: code);
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, 290, 110);
		var stops = new List<int> { edit.State.Cursor };
		for (var i = 0; i < 4; i++) { PressKey(app, KeyCode.Left); stops.Add(edit.State.Cursor); }
		for (var i = 0; i < 5; i++) { PressKey(app, KeyCode.Right); stops.Add(edit.State.Cursor); }
		Assert.Equal([6, 5, 3, 1, 0, 1, 3, 5, 6, 6], stops);

		SetCaret(edit, 3);
		PressKey(app, KeyCode.Right, KeyCode.LeftShift);
		Assert.Equal((3, 5), (edit.State.SelectStart, edit.State.SelectEnd));
		SetCaret(edit, 3);
		PressKey(app, KeyCode.Left, KeyCode.LeftShift);
		Assert.Equal((3, 1), (edit.State.SelectStart, edit.State.SelectEnd));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Deleting_takes_a_whole_emoji_and_undo_brings_it_back(bool masked)
	{
		var app = MakeApp();
		var text = "a" + Emoji + "b" + Emoji;
		var field = SpawnField(app, text, masked: masked);
		var edit = app.GetResource<ActiveTextEdit>();
		string Now() => masked ? app.GetWorld().Entity(field).Get<MaskedText>().Value : Value(app, field);
		Click(app, 290, 110);

		SetCaret(edit, 6);
		Type(app, "\b");
		Assert.Equal("a" + Emoji + "b", Now());
		SetCaret(edit, 1);
		PressKey(app, KeyCode.Delete);
		Assert.Equal("ab", Now());
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("a" + Emoji + "b", Now());
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal(text, Now());
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		Assert.Equal("ab", Now());
	}

	[Fact]
	public void A_typed_emoji_is_one_undo_step_and_replaces_a_selection()
	{
		var app = MakeApp();
		var field = SpawnField(app, "abc");
		var edit = app.GetResource<ActiveTextEdit>();
		Click(app, 290, 110);
		(edit.State.SelectStart, edit.State.SelectEnd, edit.State.Cursor) = (1, 3, 3);
		Type(app, Emoji);
		Assert.Equal(("a" + Emoji, 3), (Value(app, field), edit.State.Cursor));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("a", Value(app, field));
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		Assert.Equal("a" + Emoji, Value(app, field));

		// Its halves in two frames; one that never finds the other is no character.
		app.SendEvent(new CharInput { Value = Emoji[0] });
		app.Update();
		Assert.Equal("a" + Emoji, Value(app, field));
		app.SendEvent(new CharInput { Value = Emoji[1] });
		app.Update();
		Assert.Equal("a" + Emoji + Emoji, Value(app, field));
		Type(app, Emoji[0] + "x" + Emoji[1] + "y");
		Assert.Equal("a" + Emoji + Emoji + "xy", Value(app, field));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void A_click_and_a_drag_stop_beside_an_emoji(bool code)
	{
		var app = MakeApp();
		SpawnField(app, "a" + Emoji + "b", code: code);
		Click(app, 110, 110);
		var edit = app.GetResource<ActiveTextEdit>();
		var (left, right) = (edit.WidthUpTo(1), edit.WidthUpTo(3));
		for (var x = 0f; x <= edit.WidthUpTo(4) + 4; x += 0.5f)
		{
			TextEdit.Click(edit, edit.State, x, 1);
			var at = edit.State.Cursor;
			Assert.NotEqual(2, at);
			if (x > left && x < right)
				Assert.Equal(x < (left + right) / 2 ? 1 : 3, at);
			SetCaret(edit, 0);
			TextEdit.Drag(edit, edit.State, x, 1);
			Assert.Equal((0, at), (edit.State.SelectStart, edit.State.SelectEnd));
		}
	}

	// From every column of the line above and below, in both kinds of field with lines.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Up_and_down_stop_beside_an_emoji(bool wrapped)
	{
		var app = MakeApp();
		var text = "abcdefgh\n" + Emoji + "a" + Emoji + Emoji + "\nabcdefgh\n";
		if (wrapped) SpawnWrapped(app, text, 180);
		else SpawnField(app, text, code: true);
		var edit = app.GetResource<ActiveTextEdit>();
		if (!wrapped) Click(app, 110, 110);
		for (var column = 0; column <= 8; column++)
			foreach (var (from, delta) in new[] { (column, 1), (17 + column, -1) })
			{
				SetCaret(edit, from);
				edit.RowGoalX = null;
				edit.State.SelectStart = edit.State.SelectEnd = from;
				UiTextEditPlugin.MoveRows(edit, delta, false);
				Assert.InRange(edit.State.Cursor, 9, 16);
				Assert.False(char.IsLowSurrogate(edit.Buffer[edit.State.Cursor]), $"from {from}");
			}
	}

	[Fact]
	public void Word_keys_keep_an_emoji_whole()
	{
		var b = new System.Text.StringBuilder("ab " + Emoji + Emoji + " cd");
		Assert.Equal((3, 0), (UiTextEditPlugin.WordLeft(b, 7, false), UiTextEditPlugin.WordLeft(b, 3, false)));
		Assert.Equal((7, 10), (UiTextEditPlugin.WordRight(b, 2, false), UiTextEditPlugin.WordRight(b, 7, false)));
		var app = MakeApp();
		var field = SpawnField(app, "ab " + Emoji);
		Click(app, 290, 110);
		PressKey(app, KeyCode.Back, KeyCode.LeftControl);
		Assert.Equal("ab ", Value(app, field));
	}

	[Fact]
	public void A_text_limit_keeps_an_emoji_whole_or_leaves_it_out()
	{
		var two = Emoji + Emoji;
		Assert.Equal((Emoji, 2), new TextLimit { MaxChars = 3 }.ApplyAt(two, 4));
		Assert.Equal(("b" + Emoji, 0), new TextLimit { MaxChars = 3 }.ApplyAt("ab" + Emoji, 1));
		Assert.Equal(("ab", 0), new TextLimit { MaxChars = 3 }.ApplyAt("ab" + Emoji, 0));
		Assert.Equal((Emoji, 0), new TextLimit { MaxChars = 3 }.ApplyAt(two, 0));

		var app = MakeApp();
		var field = SpawnField(app, "ab");
		app.GetWorld().Set(field, new TextLimit { MaxChars = 3 });
		Click(app, 290, 110);
		Type(app, Emoji);
		Assert.Equal("ab", Value(app, field));
	}

	// The limit and a read-only field put back a text of their own: the undo steps were of another.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Undo_after_a_refused_edit_leaves_whole_text(bool readOnly)
	{
		var app = MakeApp();
		var field = SpawnField(app, Emoji);
		if (readOnly) app.GetWorld().Set(field, new ReadOnlyText());
		else app.GetWorld().Set(field, new TextLimit { MaxChars = 2 });
		Click(app, 110, 110);
		var edit = app.GetResource<ActiveTextEdit>();
		foreach (var at in new[] { 0, 2 })
		{
			SetCaret(edit, at);
			Type(app, "xy");
			Assert.NotEqual(1, edit.State.Cursor);
			PressKey(app, KeyCode.Z, KeyCode.LeftControl);
			PressKey(app, KeyCode.Z, KeyCode.LeftControl);
			Assert.Equal(Emoji, Value(app, field));
			Assert.NotEqual(1, edit.State.Cursor);
		}
		app.GetWorld().Entity(field).Unset<ReadOnlyText>().Set(new TextLimit { MaxChars = 4 });
		SetCaret(edit, 2);
		Type(app, "a");
		app.GetWorld().Set(field, readOnly ? new TextLimit() : new TextLimit { MaxChars = 3 });
		if (readOnly) app.GetWorld().Set(field, new ReadOnlyText());
		Type(app, "x");
		PressKey(app, KeyCode.Delete);
		app.GetWorld().Entity(field).Unset<ReadOnlyText>();
		Assert.Equal(Emoji + "a", Value(app, field));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal(Emoji, Value(app, field));
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		Assert.Equal(Emoji + "a", Value(app, field));
	}

	// What the limit refuses is no undo step, and what it lets in of an edit is one.
	[Fact]
	public void A_text_limit_keeps_the_undo_steps()
	{
		var app = MakeApp();
		var field = SpawnField(app, code: true);
		app.GetWorld().Set(field, new TextLimit { MaxChars = 5 });
		Click(app, 110, 110);
		foreach (var letter in "abcdef") Type(app, letter.ToString());
		Assert.Equal("abcde", Value(app, field));
		PressKey(app, KeyCode.Enter);
		PressKey(app, KeyCode.Tab);
		PressKey(app, KeyCode.Enter, KeyCode.LeftControl);
		PressKey(app, KeyCode.Down, KeyCode.LeftAlt, KeyCode.LeftShift);
		Assert.Equal("abcde", Value(app, field));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("abc", Value(app, field));

		app.GetResource<UiClipboard>().Backend = new FakeClipboard { Text = "x" + Emoji + "y" };
		SetCaret(app.GetResource<ActiveTextEdit>(), 1);
		PressKey(app, KeyCode.V, KeyCode.LeftControl);
		Assert.Equal("axbc", Value(app, field)); // half an emoji would have fitted
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("abc", Value(app, field));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("ab", Value(app, field));

		app.GetWorld().Set(field, new TextLimit { DigitsOnly = true });
		app.Update();
		Assert.Equal("", Value(app, field));
		foreach (var letter in "123x") Type(app, letter.ToString());
		Assert.Equal("123", Value(app, field));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal("12", Value(app, field));
	}

	[Fact]
	public void Undo_and_redo_drop_a_selection_of_the_text_before_them()
	{
		var app = MakeApp();
		var field = SpawnField(app, "a" + Emoji + "b");
		Click(app, 110, 110);
		var edit = app.GetResource<ActiveTextEdit>();
		SetCaret(edit, 0);
		Type(app, "x");
		(edit.State.SelectStart, edit.State.SelectEnd, edit.State.Cursor) = (2, 4, 4);
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Type(app, "\b"); // nothing before the caret
		Assert.Equal("a" + Emoji + "b", Value(app, field));
		(edit.State.SelectStart, edit.State.SelectEnd, edit.State.Cursor) = (1, 3, 3);
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		Type(app, "\b");
		Assert.Equal("a" + Emoji + "b", Value(app, field));
	}

	// Against every text there was: an undo and a redo give the one before and the one after, or nothing when the
	// history had no room for it, and then nothing beyond it either.
	[Theory]
	[InlineData(6)]
	[InlineData(120)]
	[InlineData(400)]
	[InlineData(1100)]
	public void Undo_and_redo_give_the_texts_there_were(int longest)
	{
		var undone = 0;
		for (var seed = 0; seed < 300; seed++)
		{
			var random = new Random(seed);
			var edit = new ActiveTextEdit();
			var texts = new System.Collections.Generic.List<string> { "" };
			var at = 0;
			void Edited()
			{
				texts.RemoveRange(at + 1, texts.Count - at - 1);
				texts.Add(edit.Value);
				at++;
			}
			for (var step = 0; step < 60; step++)
			{
				var before = edit.Value;
				switch (random.Next(8))
				{
					case 0 or 1 or 2:
						if (edit.State.HasSelection)
						{
							TextEdit.Key(edit, edit.State, TextEditKey.Delete);
							Edited();
						}
						var piece = string.Concat(Enumerable.Range(0, 1 + random.Next(longest)).Select(_ => random.Next(9) == 0 ? Emoji : ((char)('a' + random.Next(26))).ToString()));
						TextEdit.Paste(edit, edit.State, piece);
						Edited();
						break;
					case 3 when edit.Length > 0:
						int Place() => random.Next(edit.Length + 1) is var i && i > 0 && i < edit.Length && char.IsLowSurrogate(edit.Buffer[i]) ? i - 1 : i;
						(edit.State.SelectStart, edit.State.SelectEnd) = (Place(), Place());
						edit.State.Cursor = edit.State.SelectEnd;
						break;
					case 4:
						TextEdit.Key(edit, edit.State, random.Next(2) == 0 ? TextEditKey.Backspace : TextEditKey.Delete);
						if (edit.Value != before) Edited();
						break;
					case 5 or 6:
						TextEdit.Key(edit, edit.State, TextEditKey.Undo);
						if (edit.Value == before) { texts.RemoveRange(0, at); at = 0; break; }
						Assert.True(at > 0 && edit.Value == texts[--at], $"seed {seed}, step {step}: undo of a text that was dropped, or to a wrong one");
						undone++;
						break;
					default:
						TextEdit.Key(edit, edit.State, TextEditKey.Redo);
						if (edit.Value == before) { texts.RemoveRange(at + 1, texts.Count - at - 1); break; }
						Assert.True(at + 1 < texts.Count && edit.Value == texts[++at], $"seed {seed}, step {step}: redo of a text that was dropped, or to a wrong one");
						break;
				}
			}
		}
		Assert.True(undone > 300 * 5, $"{undone} undone");
	}

	[Fact]
	public void A_long_insert_that_is_undone_can_be_redone_as_far_as_there_is_room()
	{
		var edit = new ActiveTextEdit();
		string Text(int length) => new('x', length);
		TextEdit.Paste(edit, edit.State, Text(999));
		TextEdit.Key(edit, edit.State, TextEditKey.Undo);
		Assert.Equal("", edit.Value);
		TextEdit.Key(edit, edit.State, TextEditKey.Redo);
		Assert.Equal(Text(999), edit.Value);
		TextEdit.Paste(edit, edit.State, Text(1000));
		TextEdit.Key(edit, edit.State, TextEditKey.Undo);
		Assert.Equal(Text(999), edit.Value);
		TextEdit.Key(edit, edit.State, TextEditKey.Redo);
		Assert.Equal(Text(999), edit.Value);
		TextEdit.Key(edit, edit.State, TextEditKey.Undo);
		Assert.Equal("", edit.Value);
	}

	[Fact]
	public void Lone_halves_are_edited_like_letters()
	{
		var app = MakeApp();
		var field = SpawnField(app, "a" + Emoji[1] + Emoji[0] + "b" + Emoji[0]);
		Click(app, 290, 110);
		var edit = app.GetResource<ActiveTextEdit>();
		SetCaret(edit, 5);
		var stops = new List<int>();
		for (var i = 0; i < 6; i++) { PressKey(app, KeyCode.Left); stops.Add(edit.State.Cursor); }
		Assert.Equal([4, 3, 2, 1, 0, 0], stops);
		for (var i = 0; i < 5; i++) PressKey(app, KeyCode.Delete);
		Assert.Equal("", Value(app, field));
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		Assert.Equal(Emoji[0].ToString(), Value(app, field));
	}

	// A word too long for the row breaks between characters.
	[Fact]
	public void Rows_never_break_inside_an_emoji()
	{
		var text = "a" + string.Concat(Enumerable.Repeat(Emoji, 20));
		var measurer = TextEditMeasurer.For(new SimpleTextMeasurer());
		foreach (var width in new[] { 1, 25, 30, 35, 40, 45 })
		{
			var rows = new List<TextRow>();
			measurer.WrapRows(text, 0, 16, width, null, rows);
			Assert.Equal(text.Length, rows[^1].Start + rows[^1].Count);
			Assert.All(rows, r => Assert.False(char.IsLowSurrogate(text[r.Start])));
		}
	}

	// A wrapped field of UiTextField, focused, its caret at the end of the text.
	// UiFieldPaintTests compares with the letters; this one needs no GPU.
	[Fact]
	public void Letter_spacing_and_line_height_move_carets_and_clicks()
	{
		var app = MakeApp();
		var field = SpawnField(app, "abcd\nabcd", code: true);
		app.GetWorld().Entity(field).Get<UiNode>().Height = Val.Px(100);
		Click(app, 110, 110);
		var edit = app.GetResource<ActiveTextEdit>();
		var (plain, ink) = (edit.WidthUpTo(4), edit.CaretMetrics().Top);
		app.GetWorld().Entity(field).Set(new TextSpacing { Letters = 10, LineHeight = 40 });
		app.Update();
		app.Update();
		var (x, y) = edit.CaretXY(7);
		Assert.Equal(40, y);
		Assert.InRange(x, plain / 2 + 14, plain / 2 + 26);
		Assert.True(edit.CaretMetrics().Top > ink + 5);

		app.GetResource<Time>().Total += 1000;
		var origin = app.GetResource<SelfEditOverlay>();
		Click(app, origin.TextX + x, origin.TextY + 45);
		Assert.Equal(7, edit.State.Cursor);
		app.GetResource<Time>().Total += 1000;
		Click(app, origin.TextX + x, origin.TextY + 35);
		Assert.Equal(2, edit.State.Cursor);
	}

	[Fact]
	public void Up_from_the_end_of_a_wrapped_field_keeps_the_column()
	{
		var app = MakeApp();
		SpawnWrapped(app, "abcdef\nabcdef", 180);
		var edit = app.GetResource<ActiveTextEdit>();
		SetCaret(edit, 13);
		PressKey(app, KeyCode.Up);
		Assert.Equal(6, edit.State.Cursor);
	}

	// ── a wrapped field follows its caret ───────────────────────────────────

	private const string Lines = "0\n1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n11";

	// The caret's band, as the host is told to paint it, inside the frame.
	private static void CaretIsInView(App app, (ulong Frame, ulong Glyph) field, string when)
	{
		for (var i = 0; i < 4; i++) app.Update();
		var world = app.GetWorld();
		var (frame, glyph, multi) = (world.Get<ComputedNode>(field.Frame), world.Get<ComputedNode>(field.Glyph), world.Get<MultilineText>(field.Glyph));
		// The stamps are in the pixels of the styles, the boxes in the layout's.
		var scale = app.GetResource<UiScale>().Value;
		var (top, height) = (glyph.Position.Y + multi.CaretY * scale - frame.Position.Y, multi.CaretH * scale);
		Assert.True(height > 0 && top >= -0.01f && top + height <= frame.Size.Y + 0.01f, $"{when}: the caret is at {top}..{top + height} of {frame.Size.Y}");
	}

	[Theory]
	[InlineData(Overflow.Scroll, 1f)]
	[InlineData(Overflow.Clip, 1f)]
	[InlineData(Overflow.Scroll, 0.5f)]
	[InlineData(Overflow.Clip, 0.5f)]
	[InlineData(Overflow.Scroll, 2f)]
	[InlineData(Overflow.Clip, 2f)]
	public void A_wrapped_field_keeps_its_caret_in_view(Overflow overflow, float scale)
	{
		var app = MakeApp();
		app.GetResource<UiScale>().Value = scale;
		app.GetResource<UiClipboard>().Backend = new FakeClipboard { Text = "x\ny\nz\nx\ny\nz\nw" };
		var field = SpawnWrapped(app, Lines, 180, overflow: overflow);
		CaretIsInView(app, field, "focused at the end");
		for (var i = 0; i < 6; i++) PressKey(app, KeyCode.Enter);
		CaretIsInView(app, field, "Enter");
		Type(app, "some words that are wrapped to several rows of the field, more than fit in it at once, so that the last is far below");
		CaretIsInView(app, field, "typed");
		for (var i = 0; i < 12; i++) { PressKey(app, KeyCode.Up); CaretIsInView(app, field, "Up " + i); }
		for (var i = 0; i < 12; i++) { PressKey(app, KeyCode.Down); CaretIsInView(app, field, "Down " + i); }
		PressKey(app, KeyCode.Home, KeyCode.LeftControl);
		Assert.Equal(0, app.GetResource<ActiveTextEdit>().State.Cursor);
		CaretIsInView(app, field, "Ctrl+Home");
		PressKey(app, KeyCode.V, KeyCode.LeftControl);
		CaretIsInView(app, field, "pasted");
		PressKey(app, KeyCode.End, KeyCode.LeftControl);
		CaretIsInView(app, field, "Ctrl+End");
		PressKey(app, KeyCode.Z, KeyCode.LeftControl);
		CaretIsInView(app, field, "undone");
		PressKey(app, KeyCode.End, KeyCode.LeftControl);
		PressKey(app, KeyCode.Y, KeyCode.LeftControl);
		CaretIsInView(app, field, "redone");
	}

	[Theory]
	[InlineData(Overflow.Scroll)]
	[InlineData(Overflow.Clip)]
	public void Clicks_and_drags_are_right_in_a_scrolled_wrapped_field(Overflow overflow)
	{
		var app = MakeApp();
		var field = SpawnWrapped(app, Lines, 180, overflow: overflow);
		CaretIsInView(app, field, "focused at the end");
		var edit = app.GetResource<ActiveTextEdit>();
		var world = app.GetWorld();
		var time = 0f;
		int LineOf(int at) => edit.Display()[..at].Count(c => c == '\n');
		void Mouse(float x, float y, bool down)
		{
			app.GetResource<UiPointer>().Position = new(x, y);
			app.GetResource<UiPointer>().Down = down;
			var mouse = app.GetResource<MouseInput>();
			mouse.SetSnapshot(new(x, y), down ? MouseButtons.Left : MouseButtons.None);
			mouse.Update(time += 16);
			app.Update();
		}

		// The middle of the frame shows some line; that is the one clicked.
		var glyph = world.Get<ComputedNode>(field.Glyph);
		Assert.True(glyph.Position.Y < 60);
		var line = (int)((130 - glyph.Position.Y) / edit.LineHeight);
		app.GetResource<Time>().Total += 1000;
		foreach (var down in new[] { false, true, true, true }) Mouse(101, 130, down);
		Assert.Equal(line, LineOf(edit.State.Cursor));

		// Held above the frame it walks to the first line, below it to the last.
		for (var i = 0; i < 60; i++) Mouse(101, 60, true);
		Assert.Equal((0, line), (edit.State.Cursor, LineOf(edit.State.SelectStart)));
		CaretIsInView(app, field, "dragged up");
		for (var i = 0; i < 60; i++) Mouse(150, 200, true);
		Assert.Equal((edit.Length, line), (edit.State.Cursor, LineOf(edit.State.SelectStart)));
		CaretIsInView(app, field, "dragged down");
		Mouse(150, 200, false);
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_single_line_slides_to_its_caret_at_any_scale(float scale)
	{
		var app = MakeApp();
		app.GetResource<UiScale>().Value = scale;
		(ulong Frame, ulong Glyph) field = default;
		app.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
		{
			var frame = c.Spawn().Insert(new UiNode { PositionType = PositionType.Absolute, Left = Val.Px(20), Top = Val.Px(20), Width = Val.Px(100), Height = Val.Px(30), Overflow = Overflow.Clip })
				.Insert(new BackgroundColor(UiColor.White));
			field = (frame.Id, UiTextField.Spawn(c, edit.Value.Measurer, frame, new UiTextFieldOptions
			{
				ContentOffset = new(6, 5), Font = new TextFont { Size = 16 }, Color = UiColor.Black, Initial = "a line that is far longer than the field",
			}));
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		var edit = app.GetResource<ActiveTextEdit>();
		app.GetResource<UiPointer>().Position = new(-1);
		app.GetResource<InputFocus>().Entity = field.Glyph;
		edit.CaretBlinkHold = true;
		foreach (var key in new[] { KeyCode.End, KeyCode.Home, KeyCode.End })
		{
			PressKey(app, key);
			app.Update();
			app.Update();
			var world = app.GetWorld();
			var (frame, glyph) = (world.Get<ComputedNode>(field.Frame), world.Get<ComputedNode>(field.Glyph));
			// The end of the glyphs with the caret behind it, or their start.
			var caret = glyph.Position.X - frame.Position.X + (key == KeyCode.End ? glyph.Size.X : 0);
			Assert.True(key == KeyCode.End ? caret <= 94 * scale && caret > 85 * scale : MathF.Abs(caret - 6 * scale) <= 1, $"{key}: {caret} of {frame.Size.X}");
		}
	}

	[Fact]
	public void A_wrapped_field_scrolled_by_the_wheel_stays_until_the_caret_moves()
	{
		var app = MakeApp();
		var field = SpawnWrapped(app, Lines, 180);
		CaretIsInView(app, field, "focused at the end");
		var world = app.GetWorld();
		Assert.True(world.Get<ScrollPosition>(field.Frame).OffsetY > 50);
		world.Get<ScrollPosition>(field.Frame).OffsetY = 0;
		for (var i = 0; i < 10; i++) app.Update();
		Assert.Equal(0, world.Get<ScrollPosition>(field.Frame).OffsetY);
		PressKey(app, KeyCode.Left);
		CaretIsInView(app, field, "Left");
	}

	// A page of 200 that scrolls, a field of 80 in it below 60 of something else.
	private static (ulong Page, ulong Frame, ulong Glyph) SpawnInPage(App app, Overflow overflow, string text)
	{
		(ulong Page, ulong Frame, ulong Glyph) ids = default;
		app.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
		{
			var page = c.Spawn().Insert(new BackgroundColor(UiColor.White)).Insert(new ScrollPosition()).Insert(new UiNode
			{
				PositionType = PositionType.Absolute, Width = Val.Px(300), Height = Val.Px(200), Overflow = Overflow.Scroll, FlexDirection = FlexDirection.Column,
			});
			var head = c.Spawn().Insert(new UiNode { Width = Val.Px(100), Height = Val.Px(60), FlexShrink = 0 });
			var frame = c.Spawn().Insert(new UiNode { Width = Val.Px(200), Height = Val.Px(80), FlexShrink = 0, Overflow = overflow })
				.Insert(new BackgroundColor(UiColor.White)).Insert(new ScrollPosition());
			var tail = c.Spawn().Insert(new UiNode { Width = Val.Px(100), Height = Val.Px(1000), FlexShrink = 0 });
			page.AddChild(head);
			page.AddChild(frame);
			page.AddChild(tail);
			ids = (page.Id, frame.Id, UiTextField.Spawn(c, edit.Value.Measurer, frame, new UiTextFieldOptions
			{
				Font = new TextFont { Size = 16 }, Color = UiColor.Black, Initial = text, Multiline = true, WrapWidth = 180,
			}));
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.GetResource<InputFocus>().Entity = ids.Glyph;
		return ids;
	}

	private static void ScrollTo(App app, ulong container, float y)
	{
		app.GetWorld().Set(container, new ScrollPosition { OffsetY = y });
		for (var i = 0; i < 4; i++) app.Update();
	}

	[Theory]
	[InlineData(Overflow.Clip, 1f)]
	[InlineData(Overflow.Scroll, 1f)]
	[InlineData(Overflow.Clip, 0.9f)]
	[InlineData(Overflow.Scroll, 0.9f)]
	public void A_field_in_view_never_moves_the_page_it_is_in(Overflow overflow, float scale)
	{
		var app = MakeApp();
		app.GetResource<UiScale>().Value = scale;
		app.GetResource<UiClipboard>().Backend = new FakeClipboard { Text = Lines + "\n" + Lines };
		var (page, frame, glyph) = SpawnInPage(app, overflow, Lines);
		void Stays(string when)
		{
			CaretIsInView(app, (frame, glyph), when);
			Assert.True(app.GetWorld().Get<ScrollPosition>(page).OffsetY == 0, when);
		}
		Stays("focused");
		PressKey(app, KeyCode.Home, KeyCode.LeftControl);
		Stays("Ctrl+Home");
		PressKey(app, KeyCode.V, KeyCode.LeftControl);
		Stays("pasted");
		PressKey(app, KeyCode.End, KeyCode.LeftControl);
		Stays("Ctrl+End");
	}

	[Theory]
	[InlineData(Overflow.Clip)]
	[InlineData(Overflow.Scroll)]
	[InlineData(Overflow.Visible)]
	public void Typing_brings_back_a_page_that_was_scrolled_away(Overflow overflow)
	{
		var app = MakeApp();
		var (page, frame, glyph) = SpawnInPage(app, overflow, "0\n1");
		CaretIsInView(app, (frame, glyph), "focused");
		foreach (var away in new[] { 400f, 0f })
		{
			ScrollTo(app, page, away);
			Assert.Equal(away, app.GetWorld().Get<ScrollPosition>(page).OffsetY);
			Type(app, "x");
			CaretIsInView(app, (frame, glyph), "typed");
			Assert.InRange(app.GetWorld().Get<ScrollPosition>(page).OffsetY, 0, 100);
		}
	}

	// A log that has the focus and is read further up.
	[Theory]
	[InlineData(Overflow.Clip)]
	[InlineData(Overflow.Scroll)]
	[InlineData(Overflow.Visible)]
	public void A_text_the_program_changes_scrolls_nothing(Overflow overflow)
	{
		var app = MakeApp();
		var (page, frame, glyph) = SpawnInPage(app, overflow, Lines);
		CaretIsInView(app, (glyph, glyph), "focused");
		var world = app.GetWorld();
		if (overflow == Overflow.Clip) PressKey(app, KeyCode.Home, KeyCode.LeftControl);
		for (var i = 0; i < 4; i++) app.Update();
		if (overflow == Overflow.Scroll) ScrollTo(app, frame, 20);
		ScrollTo(app, page, 400);
		(float, float, float) Places() => (world.Get<ScrollPosition>(page).OffsetY, world.Get<ScrollPosition>(frame).OffsetY,
			world.Get<ComputedNode>(glyph).Position.Y - world.Get<ComputedNode>(frame).Position.Y);
		var before = Places();
		Assert.Equal(400, before.Item1);
		for (var n = 0; n < 3; n++)
		{
			world.Get<MultilineText>(glyph).Value += "\nmore";
			for (var i = 0; i < 4; i++) app.Update();
			Assert.Equal(before, Places());
		}
		Type(app, "x");
		Assert.EndsWith("morex", world.Get<MultilineText>(glyph).Value);
		CaretIsInView(app, (overflow == Overflow.Visible ? glyph : frame, glyph), "typed");
		Assert.NotEqual(400, world.Get<ScrollPosition>(page).OffsetY);

		// The program answers what was typed: the caret of that is followed.
		if (overflow != Overflow.Scroll) return;
		ScrollTo(app, frame, 0);
		app.SendEvent(new CharInput { Value = 'y' });
		app.Update();
		world.Get<MultilineText>(glyph).Value = world.Get<MultilineText>(glyph).Value.ToUpperInvariant();
		CaretIsInView(app, (frame, glyph), "changed as it was typed");
	}

	// The caret goes away from where a text of the program left it, and back.
	[Theory]
	[InlineData(Overflow.Clip)]
	[InlineData(Overflow.Scroll)]
	[InlineData(Overflow.Visible)]
	public void The_caret_is_followed_back_to_where_the_program_left_it(Overflow overflow)
	{
		var app = MakeApp();
		var (page, frame, glyph) = SpawnInPage(app, overflow, Lines + "\n" + Lines);
		CaretIsInPage(app, page, glyph, "focused");
		app.GetWorld().Get<MultilineText>(glyph).Value += "\nmore";
		for (var i = 0; i < 4; i++) app.Update();
		PressKey(app, KeyCode.Home, KeyCode.LeftControl);
		CaretIsInPage(app, page, glyph, "Ctrl+Home");
		PressKey(app, KeyCode.End, KeyCode.LeftControl);
		CaretIsInPage(app, page, glyph, "Ctrl+End");
		if (overflow != Overflow.Visible) CaretIsInView(app, (frame, glyph), "Ctrl+End");
	}

	// A key that leaves the caret where it is shows it all the same.
	[Theory]
	[InlineData(KeyCode.End, true, true)]
	[InlineData(KeyCode.End, true, false)]
	[InlineData(KeyCode.Home, true, false)]
	[InlineData(KeyCode.End, false, true)]
	[InlineData(KeyCode.Home, false, false)]
	[InlineData(KeyCode.Right, false, true)]
	[InlineData(KeyCode.Left, false, false)]
	[InlineData(KeyCode.Down, false, false)]
	[InlineData(KeyCode.PageUp, false, false)]
	public void A_caret_key_scrolls_to_a_caret_that_cannot_move(KeyCode key, bool ctrl, bool appended)
	{
		foreach (var overflow in new[] { Overflow.Clip, Overflow.Scroll, Overflow.Visible })
		{
			var app = MakeApp();
			var (page, frame, glyph) = SpawnInPage(app, overflow, Lines);
			CaretIsInPage(app, page, glyph, "focused");
			if (key is KeyCode.Home or KeyCode.Left or KeyCode.PageUp) PressKey(app, KeyCode.Home, KeyCode.LeftControl);
			if (appended) app.GetWorld().Get<MultilineText>(glyph).Value += "\nmore";
			for (var i = 0; i < 4; i++) app.Update();
			if (overflow == Overflow.Scroll) ScrollTo(app, frame, 60);
			ScrollTo(app, page, 600);
			Assert.Equal(600, app.GetWorld().Get<ScrollPosition>(page).OffsetY);
			var caret = app.GetResource<ActiveTextEdit>().State.Cursor;
			PressKey(app, key, ctrl ? [KeyCode.LeftControl] : []);
			Assert.Equal(caret, app.GetResource<ActiveTextEdit>().State.Cursor);
			CaretIsInPage(app, page, glyph, $"{overflow}");
			if (overflow != Overflow.Visible) CaretIsInView(app, (frame, glyph), $"{overflow}");
			ScrollTo(app, page, 600);
			Assert.Equal(600, app.GetWorld().Get<ScrollPosition>(page).OffsetY);
		}
	}

	// The editor does nothing with these: a host may scroll or switch tabs with them.
	[Theory]
	[InlineData(KeyCode.Up)]
	[InlineData(KeyCode.Down)]
	[InlineData(KeyCode.PageUp)]
	[InlineData(KeyCode.PageDown)]
	public void Ctrl_with_a_key_the_editor_does_not_use_scrolls_nothing(KeyCode key)
	{
		var app = MakeApp();
		var (page, _, _) = SpawnInPage(app, Overflow.Clip, Lines);
		for (var i = 0; i < 4; i++) app.Update();
		ScrollTo(app, page, 600);
		PressKey(app, key, KeyCode.LeftControl);
		for (var i = 0; i < 4; i++) app.Update();
		Assert.Equal(600, app.GetWorld().Get<ScrollPosition>(page).OffsetY);
	}

	private static void CaretIsInPage(App app, ulong page, ulong glyph, string when) => CaretIsInView(app, (page, glyph), when);

	// A self-editable log shows its end, as it always did; the page around its scroller stays.
	[Fact]
	public void A_self_editable_log_follows_its_end_in_its_own_scroller_only()
	{
		var app = MakeApp();
		(ulong Page, ulong Frame, ulong Log) ids = default;
		app.AddSystem((Commands c) =>
		{
			var page = c.Spawn().Insert(new ScrollPosition()).Insert(new UiNode
			{
				PositionType = PositionType.Absolute, Width = Val.Px(300), Height = Val.Px(200), Overflow = Overflow.Scroll, FlexDirection = FlexDirection.Column,
			});
			var frame = c.Spawn().Insert(new ScrollPosition())
				.Insert(new UiNode { Width = Val.Px(200), Height = Val.Px(80), FlexShrink = 0, Overflow = Overflow.Scroll, FlexDirection = FlexDirection.Column });
			var log = c.Spawn().Insert(new UiNode { FlexShrink = 0 }).Insert(new UiText(Lines)).Insert(new TextFont { Size = 16 })
				.Insert<TextInput>().Insert(new EditableText { Multiline = true });
			var tail = c.Spawn().Insert(new UiNode { Width = Val.Px(100), Height = Val.Px(1000), FlexShrink = 0 });
			frame.AddChild(log);
			page.AddChild(frame);
			page.AddChild(tail);
			ids = (page.Id, frame.Id, log.Id);
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		var more = "";
		app.AddSystem((Query<Data<UiText>> texts) =>
		{
			if (more == "") return;
			texts.Get(ids.Log).Deconstruct(out _, out var text);
			text.Ref.Value += more;
			texts.SetChanged<UiText>(ids.Log);
			more = "";
		}).InStage(BevyStage.Update).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.GetResource<InputFocus>().Entity = ids.Log;
		ScrollTo(app, ids.Page, 60);
		var world = app.GetWorld();
		var end = world.Get<ScrollPosition>(ids.Frame).OffsetY;
		Assert.True(end > 50);
		ScrollTo(app, ids.Page, 400);
		more = "\nmore\nmore";
		for (var i = 0; i < 6; i++) app.Update();
		Assert.True(world.Get<ScrollPosition>(ids.Frame).OffsetY > end + 20);
		Assert.Equal(400, world.Get<ScrollPosition>(ids.Page).OffsetY);
		Type(app, "x");
		for (var i = 0; i < 4; i++) app.Update();
		Assert.InRange(world.Get<ScrollPosition>(ids.Page).OffsetY, 0, 80);
	}

	// The program may set the text of the focused field before or after the editor puts back what was typed.
	[Theory]
	[InlineData(true, "plain")]
	[InlineData(false, "plain")]
	[InlineData(true, "read-only")]
	[InlineData(false, "read-only")]
	[InlineData(true, "masked")]
	[InlineData(false, "masked")]
	[InlineData(true, "lines")]
	[InlineData(false, "lines")]
	public void A_text_the_program_sets_in_Update_stays(bool beforeWriteBack, string kind)
	{
		var app = MakeApp();
		ulong field;
		if (kind == "lines")
			field = SpawnWrapped(app, "old", 180).Glyph;
		else
			field = SpawnField(app, "old", masked: kind == "masked");
		var world = app.GetWorld();
		if (kind == "read-only") world.Entity(field).Set(new ReadOnlyText());
		var set = SetsInUpdate(app, field, kind, beforeWriteBack);
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();
		var edit = app.GetResource<ActiveTextEdit>();
		Assert.Equal(field, edit.Entity);
		SetCaret(edit, 1);
		app.Update();

		set.Enqueue("new text");
		app.Update();
		app.Update();
		Assert.Equal("new text", TextOf(app, field, kind));
		Assert.Equal(8, edit.State.Cursor);
		Type(app, "!");
		Assert.Equal(kind == "read-only" ? "new text" : "new text!", TextOf(app, field, kind));
	}

	// A system that sets the next of the returned texts in the field, one each frame.
	private static Queue<string> SetsInUpdate(App app, ulong field, string kind, bool beforeWriteBack)
	{
		var next = new Queue<string>();
		var system = app.AddSystem((Query<Data<UiText>> texts, Query<Data<MaskedText>> masks, Query<Data<MultilineText>> lines) =>
		{
			if (!next.TryDequeue(out var value)) return;
			if (kind == "masked") { masks.Get(field).Deconstruct(out _, out var mask); mask.Ref.Value = value; }
			else if (kind == "lines") { lines.Get(field).Deconstruct(out _, out var multi); multi.Ref.Value = value; }
			else { texts.Get(field).Deconstruct(out _, out var text); text.Ref.Value = value; texts.SetChanged<UiText>(field); }
		}).InStage(BevyStage.Update).SingleThreaded();
		(beforeWriteBack ? system.Before(UiTextEditPlugin.WriteBackLabel) : system.After(UiTextEditPlugin.WriteBackLabel)).Build();
		return next;
	}

	private static string TextOf(App app, ulong field, string kind) => kind switch
	{
		"masked" => app.GetWorld().Get<MaskedText>(field).Value,
		"lines" => app.GetWorld().Get<MultilineText>(field).Value,
		_ => Value(app, field),
	};

	// Each text is over the limit: what the limit leaves of one never replaces the next.
	[Theory]
	[InlineData(2, false, "plain")]
	[InlineData(4, false, "plain")]
	[InlineData(2, true, "plain")]
	[InlineData(4, true, "plain")]
	[InlineData(2, false, "masked")]
	[InlineData(2, false, "lines")]
	public void The_last_of_the_texts_the_program_sets_over_the_limit_stays(int count, bool digitsOnly, string kind)
	{
		var app = MakeApp();
		var changes = new List<string>();
		app.AddObserver<On<TextEditChanged>>(t => changes.Add(t.Event.Value));
		var field = kind == "lines" ? SpawnWrapped(app, "1", 180).Glyph : SpawnField(app, "1", masked: kind == "masked");
		app.GetWorld().Set(field, new TextLimit { MaxChars = 5, DigitsOnly = digitsOnly });
		var set = SetsInUpdate(app, field, kind, beforeWriteBack: true);
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();

		foreach (var value in new[] { "129.996", "129.997", "129.998", "130.000" }[^count..]) set.Enqueue(value);
		for (var i = 0; i < count + 3; i++) app.Update();
		var last = digitsOnly ? "13000" : "130.0";
		Assert.Equal(last, TextOf(app, field, kind));
		Assert.Equal([last], changes);
	}

	// Typed and set in one frame: an undo of the refused letter does not lead behind the text set.
	[Fact]
	public void Undo_in_a_read_only_field_never_shows_the_text_before_the_programs()
	{
		var app = MakeApp();
		var field = SpawnField(app, "old");
		app.GetWorld().Set(field, new ReadOnlyText());
		var set = SetsInUpdate(app, field, "read-only", beforeWriteBack: true);
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();
		var edit = app.GetResource<ActiveTextEdit>();
		set.Enqueue("new text");
		app.SendEvent(new CharInput { Value = 'x' });
		app.Update();
		Assert.Equal("new text", edit.Buffer.ToString());

		var kb = app.GetResource<KeyboardInput>();
		foreach (var keys in new KeyCode[][] { [KeyCode.LeftControl], [KeyCode.LeftControl, KeyCode.Z], [] })
		{
			kb.SetSnapshot(keys);
			kb.Update(0f);
			app.Update();
			Assert.Equal("new text", edit.Buffer.ToString());
		}
	}

	private sealed class CountedWraps : ITextEditMeasurer
	{
		public int Count;
		private readonly ITextEditMeasurer _m = TextEditMeasurer.For(new SimpleTextMeasurer());
		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0) => _m.MeasureText(text, fontId, fontSize, letterSpacing, maxWidth);
		public float MeasureWidth(string text, ushort fontId, ushort fontSize) => _m.MeasureWidth(text, fontId, fontSize);
		public float LineHeight(ushort fontId, ushort fontSize) => _m.LineHeight(fontId, fontSize);
		public (float Top, float Height, float Cell) CaretMetrics(ushort fontId, ushort fontSize) => _m.CaretMetrics(fontId, fontSize);
		public void WrapRows(string text, ushort fontId, ushort fontSize, int wrapWidth, object? style, System.Collections.Generic.List<TextRow> rows)
		{
			Count++;
			_m.WrapRows(text, fontId, fontSize, style is int[] width ? width[0] : wrapWidth, style, rows);
		}
	}

	// A host may change its style in place, so its rows are of one frame; a click asks for every one of them.
	[Fact]
	public void A_field_with_a_style_wraps_once_a_frame()
	{
		var app = MakeApp();
		var measurer = new CountedWraps();
		var edit = app.GetResource<ActiveTextEdit>();
		edit.Bind(measurer);
		var field = SpawnWrapped(app, Lines + " some words", 180);
		int[] style = [180];
		app.GetWorld().Get<MultilineText>(field.Glyph).Style = style;
		for (var i = 0; i < 4; i++) app.Update();
		var before = measurer.Count;
		app.Update();
		Assert.InRange(measurer.Count - before, 1, 2);
		before = measurer.Count;
		Click(app, 110, 110);
		Assert.InRange(measurer.Count - before, 2, 4);

		var rows = edit.TextRows.Count;
		style[0] = 60;
		app.Update();
		Assert.True(edit.TextRows.Count > rows);
	}

	[Fact]
	public void The_rows_can_be_read_while_they_are_walked()
	{
		var edit = new ActiveTextEdit { Multiline = true };
		edit.SetBuffer(Lines);
		var chars = 0;
		foreach (var row in edit.Rows) chars += edit.Rows[edit.Rows.IndexOf(row)].Count;
		Assert.Equal(Lines.Length, chars);
		edit.SetBuffer("a\nb");
		Assert.Equal(2, edit.Rows.Count);
	}

	// As wide as its text, at places where adding and subtracting them rounds.
	[Theory]
	[InlineData(0f)]
	[InlineData(3f)]
	public void A_field_as_wide_as_its_text_has_one_row(float padding)
	{
		for (var i = 0; i < 100; i++)
		{
			var app = MakeApp();
			ulong id = 0;
			app.AddSystem((Commands c) => id = c.Spawn()
				.Insert(new UiNode { PositionType = PositionType.Absolute, Left = Val.Px(3.3f + i * 0.37f), Padding = UiRect.All(padding) })
				.Insert(new BackgroundColor(UiColor.White)).Insert(new UiText("some words here" + new string('x', i % 7)))
				.Insert(new TextFont { Size = (ushort)(11 + i % 5) }).Insert<TextInput>().Insert(new EditableText { Multiline = true }).Id)
				.InStage(BevyStage.Startup).SingleThreaded().Build();
			app.RunStartup();
			app.GetResource<InputFocus>().Entity = id;
			for (var n = 0; n < 4; n++) app.Update();
			Assert.True(app.GetResource<ActiveTextEdit>().Rows.Count == 1, $"at place {i}");
		}
	}

	// As SimpleTextMeasurer, which breaks no lines, but as wide and high as the rows of the editor.
	private sealed class Broken : ITextMeasurer
	{
		private readonly ITextEditMeasurer _m = TextEditMeasurer.For(new SimpleTextMeasurer());
		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
		{
			if (maxWidth <= 0) return _m.MeasureText(text, fontId, fontSize, letterSpacing);
			var rows = new System.Collections.Generic.List<TextRow>();
			_m.WrapRows(text.ToString(), fontId, fontSize, letterSpacing, maxWidth + SelfEditGeometry.WidthMargin, null, rows);
			return new(rows.Max(r => r.Width), rows.Sum(r => r.Height));
		}
	}

	// The text has less room than the content box: its rows are those the layout made, while it grows from one to five.
	[Theory]
	[InlineData("nothing")]
	[InlineData("button")]
	[InlineData("button and gap")]
	[InlineData("half")]
	[InlineData("scrollbar")]
	[InlineData("centred")]
	[InlineData("right")]
	public void The_rows_of_a_wrapped_field_are_those_of_its_text(string kind)
	{
		var app = MakeApp(new Broken());
		ulong id = 0;
		app.AddSystem((Commands c) =>
		{
			var field = c.Spawn().Insert(new Interaction()).Insert(new UiText("")).Insert(new TextFont { Size = 16 })
				.Insert(new TextJustify(kind switch { "centred" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left }))
				.Insert<TextInput>().Insert(new EditableText { Multiline = true })
				.Insert(UiNode.Default with
				{
					PositionType = PositionType.Absolute, Width = Val.Px(200), Height = Val.Px(150), ColumnGap = kind == "button and gap" ? Val.Px(10) : null,
					Overflow = kind == "scrollbar" ? Overflow.Scroll : default, ScrollbarWidth = kind == "scrollbar" ? 30 : 0,
				});
			id = field.Id;
			if (kind is "button" or "button and gap" or "half")
				field.AddChild(c.Spawn().Insert(UiNode.Default with { Width = kind == "half" ? Val.Percent(50) : Val.Px(40), Height = Val.Px(20) }));
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.GetResource<InputFocus>().Entity = id;
		app.Update();
		var edit = app.GetResource<ActiveTextEdit>();
		var context = app.GetResource<UiLayoutContext>();
		var most = 0;
		foreach (var letter in "some words that go on and on, for more than one row")
		{
			Type(app, letter.ToString());
			var box = context.LastCommands.ToArray().First(c => c.CommandType == RenderCommandType.Text).BoundingBox;
			Assert.True(MathF.Round(box.Height / edit.LineHeight) == edit.Rows.Count, $"{edit.Value}: {box.Height} high, {edit.Rows.Count} rows");
			most = Math.Max(most, edit.Rows.Count);
			for (var i = 0; i < edit.Length; i++)
			{
				if (edit.Value[i] == ' ') continue; // at the end of a row it has no width
				var (x, y) = edit.CaretXY(i);
				Assert.InRange(x, -0.01f, box.Width + 0.01f);
				TextEdit.Click(edit, edit.State, x + 1, y + 1);
				Assert.Equal(i, edit.State.Cursor);
			}
			SetCaret(edit, edit.Length);
			foreach (var row in edit.TextRows)
			{
				var room = box.Width - row.Width;
				Assert.Equal(kind switch { "centred" => room / 2, "right" => room, _ => 0 }, edit.CaretXY(row.Start).X, 0.01f);
			}
		}
		Assert.InRange(most, 2, 5);

		// The click that brings the focus finds the same rows.
		var last = edit.TextRows[^1].Start;
		var (left, top) = edit.CaretXY(last);
		var overlay = app.GetResource<SelfEditOverlay>();
		app.GetResource<InputFocus>().Entity = 0;
		app.Update();
		Click(app, overlay.TextX + left + 1, overlay.TextY + top + 1);
		app.Update();
		Assert.Equal((id, last), (edit.Entity, edit.State.Cursor));
	}

	// The rule of ITextMeasurer: spacing is between letters, none behind the last.
	[Fact]
	public void Letter_spacing_is_between_letters()
	{
		var measurer = new SimpleTextMeasurer();
		float Width(string text, float spacing) => measurer.MeasureText(text, 0, 10, spacing).Width;
		Assert.Equal(6, Width("a", 4), 0.001f);
		Assert.Equal(26, Width("a\nabc\nb", 4), 0.001f);
		Assert.Equal(18, Width("abc", 0), 0.001f);
		Assert.Equal(0, Width("\n", 4), 0.001f);
		var edit = new ActiveTextEdit { FontSize = 10, LetterSpacing = 4 };
		edit.SetBuffer("abc");
		Assert.Equal((8, 18, 26), ((int)MathF.Round(edit.WidthUpTo(1)), (int)MathF.Round(edit.WidthUpTo(2)), (int)MathF.Round(edit.WidthUpTo(3))));
	}

	// A host's wrap may have a row for the empty line after a last '\n', or none.
	private sealed class WithLastRow : ITextEditMeasurer
	{
		private readonly ITextEditMeasurer _m = TextEditMeasurer.For(new SimpleTextMeasurer());
		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0) => _m.MeasureText(text, fontId, fontSize, letterSpacing, maxWidth);
		public float MeasureWidth(string text, ushort fontId, ushort fontSize) => _m.MeasureWidth(text, fontId, fontSize);
		public float LineHeight(ushort fontId, ushort fontSize) => _m.LineHeight(fontId, fontSize);
		public (float Top, float Height, float Cell) CaretMetrics(ushort fontId, ushort fontSize) => _m.CaretMetrics(fontId, fontSize);
		public void WrapRows(string text, ushort fontId, ushort fontSize, int wrapWidth, object? style, System.Collections.Generic.List<TextRow> rows)
		{
			_m.WrapRows(text, fontId, fontSize, wrapWidth, style, rows);
			if (text.EndsWith('\n')) rows.Add(new TextRow(text.Length, 0, 0, LineHeight(fontId, fontSize)));
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void The_empty_last_line_of_a_wrapped_field_is_one_row(bool measured)
	{
		var app = MakeApp();
		var edit = app.GetResource<ActiveTextEdit>();
		if (measured) edit.Bind(new WithLastRow());
		var field = SpawnWrapped(app, "a\n", 180);
		Assert.Equal(edit.LineHeight, edit.CaretXY(2).Y);
		Assert.Equal(2 * edit.LineHeight, app.GetWorld().Get<UiNode>(field.Glyph).Height.Value);
	}

	private static (ulong Frame, ulong Glyph) SpawnWrapped(App app, string text, int wrap, float height = 60, Overflow overflow = Overflow.Scroll, ushort size = 16)
	{
		(ulong Frame, ulong Glyph) ids = default;
		app.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
		{
			var frame = c.Spawn()
				.Insert(new UiNode { PositionType = PositionType.Absolute, Left = Val.Px(100), Top = Val.Px(100), Width = Val.Px(200), Height = Val.Px(height), Overflow = overflow })
				.Insert(new BackgroundColor(UiColor.White)).Insert(new ScrollPosition());
			ids = (frame.Id, UiTextField.Spawn(c, edit.Value.Measurer, frame, new UiTextFieldOptions
			{
				Font = new TextFont { Size = size }, Color = UiColor.Black, Initial = text, Multiline = true, WrapWidth = wrap,
			}));
		}).InStage(BevyStage.Startup).SingleThreaded().Build();
		app.RunStartup();
		app.Update();
		app.GetResource<InputFocus>().Entity = ids.Glyph;
		app.Update();
		app.Update();
		return ids;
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

	[Theory]
	[InlineData("text")]
	[InlineData("masked")]
	[InlineData("lines")]
	public void A_read_only_field_keeps_its_text(string kind)
	{
		var app = MakeApp();
		var field = kind == "lines" ? SpawnWrapped(app, "abc", 180).Glyph : SpawnField(app, "abc", masked: kind == "masked");
		app.GetWorld().Set(field, new ReadOnlyText());
		app.Update();
		app.GetResource<InputFocus>().Entity = field;
		app.Update();
		var edit = app.GetResource<ActiveTextEdit>();
		SetCaret(edit, 1);
		Type(app, "Z");
		PressKey(app, KeyCode.Delete);
		app.Update();
		Assert.Equal(("abc", "abc"), (TextOf(app, field, kind), edit.Value));
		app.GetWorld().Entity(field).Unset<ReadOnlyText>();
		SetCaret(edit, 3);
		Type(app, "d");
		Assert.Equal("abcd", TextOf(app, field, kind));
	}
}
