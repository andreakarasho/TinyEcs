using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using Xunit;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// <summary>What percents and texts get beside others in a row or a column: what CSS gives them. All numbers are reckoned by hand.</summary>
[Collection("Ui")]
public class UiPercentTests
{
	/// 8 px a letter, 16 a line, breaks at spaces.
	private sealed class Words : ITextMeasurer
	{
		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
		{
			var (widest, line, lines) = (0f, 0f, 1);
			foreach (var word in text.ToString().Split(' '))
			{
				var width = word.Length * 8f;
				if (line > 0 && maxWidth > 0 && line + 8 + width > maxWidth)
					(lines, line) = (lines + 1, width);
				else
					line += width + (line > 0 ? 8 : 0);
				widest = MathF.Max(widest, line);
			}
			return new(widest, lines * 16);
		}
	}

	// "word" ten times: 392 px in one line.
	private static readonly string s_long = string.Join(' ', Enumerable.Repeat("word", 10));
	private static readonly UiNode s_button = Px(80, 20);

	private readonly App _app = new(new World(), ThreadingMode.Single);

	public UiPercentTests() => _app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600), TextMeasurer = new Words() });

	private static UiNode Px(float width, float height) => UiNode.Default with { Width = Val.Px(width), Height = Val.Px(height) };
	private static UiNode Column(float width, float height) => Px(width, height) with { FlexDirection = FlexDirection.Column };
	private static UiNode Wide(Val width) => UiNode.Default with { Width = width };
	private static UiNode Percent(float width) => Wide(Val.Percent(width));

	private EntityView Add(EntityView? parent, UiNode node, string? text = null)
	{
		var e = _app.GetWorld().Entity().Set(node);
		if (text != null)
			e.Set(new Text(text));
		parent?.AddChild(e.ID);
		return e;
	}

	/// The nodes are in `parent`, in this order; what is wanted are x, y, width and height.
	private void Is(EntityView parent, (UiNode Node, string? Text, float X, float Y, float Width, float Height)[] nodes)
	{
		var ids = nodes.Select(n => Add(parent, n.Node, n.Text)).ToArray();
		_app.Update();
		Assert.Equal(nodes.Select(n => (n.X, n.Y, n.Width, n.Height)), ids.Select(BoxOf));
	}

	private (float X, float Y, float Width, float Height) BoxOf(EntityView e)
	{
		Assert.True(_app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(e.ID, out var box));
		return (Round(box.X), Round(box.Y), Round(box.Width), Round(box.Height));

		static float Round(float v) => MathF.Round(v * 100) / 100;
	}

	private BoundingBox TextBox() => _app.GetResource<UiLayoutContext>().LastCommands.ToArray().Single(c => c.CommandType == RenderCommandType.Text).BoundingBox;

	/// 430 px in 400: each gives up a fourth of the 30.
	[Fact]
	public void Percents_that_are_all_of_a_row_make_room_for_its_gaps()
		=> Is(Add(null, Px(400, 50) with { Gap = Val.Px(10) }),
			[(Percent(25), null, 0, 0, 92.5f, 0), (Percent(25), null, 102.5f, 0, 92.5f, 0), (Percent(25), null, 205, 0, 92.5f, 0), (Percent(25), null, 307.5f, 0, 92.5f, 0)]);

	[Fact]
	public void Without_gaps_there_is_nothing_to_give_up()
		=> Is(Add(null, Px(400, 50)), [(Percent(25), null, 0, 0, 100, 0), (Percent(75), null, 100, 0, 300, 0)]);

	[Fact]
	public void Percents_that_leave_room_are_of_the_whole_row()
		=> Is(Add(null, Px(400, 50) with { Gap = Val.Px(10) }), [(Percent(30), null, 0, 0, 120, 0), (Percent(30), null, 130, 0, 120, 0)]);

	[Fact]
	public void A_shrink_of_1_is_what_a_percent_has_by_itself()
		=> Is(Add(null, Px(400, 50) with { Gap = Val.Px(10) }), [(Percent(50) with { FlexShrink = 1 }, null, 0, 0, 195, 0), (Percent(50), null, 205, 0, 195, 0)]);

	/// Only the percent gives way.
	[Theory]
	[InlineData(100, 300)]
	[InlineData(50, 200)]
	public void A_percent_beside_a_side_bar(float percent, float width)
		=> Is(Add(null, Px(400, 50)), [(Px(100, 20), null, 0, 0, 100, 20), (Percent(percent), null, 100, 0, width, 0)]);

	[Fact]
	public void Grow_is_what_the_others_leave()
		=> Is(Add(null, Px(400, 50) with { Gap = Val.Px(10) }), [(Px(100, 20), null, 0, 0, 100, 20), (Percent(50), null, 110, 0, 200, 0), (Wide(Val.Grow), null, 320, 0, 80, 0)]);

	[Fact]
	public void A_percent_of_a_column_under_a_head()
		=> Is(Add(null, Column(200, 400)), [(Px(200, 40), null, 0, 0, 200, 40), (UiNode.Default with { Height = Val.Percent(100) }, null, 0, 40, 0, 360)]);

	/// Five halves of 200 px: they shrink into it, unless they say that they do not.
	[Theory]
	[InlineData(null, 40)]
	[InlineData(0f, 100)]
	public void Rows_in_percent_in_a_list_that_scrolls(float? shrink, float height)
	{
		var row = UiNode.Default with { Height = Val.Percent(50), FlexShrink = shrink };
		Is(Add(null, Column(200, 200) with { Overflow = Overflow.Scroll }), [.. Enumerable.Range(0, 5).Select(i => (row, (string?)null, 0f, i * height, 0f, height))]);
	}

	/// An absolute box is no part of the row.
	[Fact]
	public void The_percent_of_an_absolute_box_does_not_shrink()
		=> Is(Add(null, Px(400, 50)), [(Px(100, 20), null, 0, 0, 100, 20), (Percent(100) with { PositionType = PositionType.Absolute }, null, 0, 0, 400, 0)]);

	/// 220 px are left for it: five words a line.
	[Fact]
	public void The_text_of_a_row_wraps_beside_a_button()
	{
		var row = Add(null, Px(300, 100), s_long);
		Is(row, [(s_button, null, 220, 0, 80, 20)]);
		Assert.Equal((0, 0, 220, 32), (TextBox().X, TextBox().Y, TextBox().Width, TextBox().Height));
	}

	/// It breaks within the word then, or, with TextWrap.None, sticks out.
	[Theory]
	[InlineData(TextWrapKind.Words, Display.Flex, 100)]
	[InlineData(TextWrapKind.Words, Display.Grid, 100)]
	[InlineData(TextWrapKind.Words, Display.Block, 100)]
	[InlineData(TextWrapKind.None, Display.Flex, 160)]
	[InlineData(TextWrapKind.None, Display.Grid, 160)]
	public void A_word_longer_than_its_node(TextWrapKind wrap, Display display, float width)
	{
		var node = Add(null, Px(100, 40) with { Display = Display.Flex }, new string('a', 20)).Set(new TextWrap(wrap));
		_app.Update();
		Assert.Equal(width, TextBox().Width);
		node.Set(Px(100, 40) with { Display = display });
		_app.Update();
		Assert.Equal(width, TextBox().Width);
	}

	/// A node that says nothing does not shrink; one that shrinks or grows has the 220 px that are left.
	[Fact]
	public void A_text_node_beside_a_button()
	{
		Is(Add(null, Px(300, 100)), [(UiNode.Default, s_long, 0, 0, 392, 16), (s_button, null, 392, 0, 80, 20)]);
		// The next roots of the row that is the surface.
		Is(Add(null, Px(300, 100)), [(UiNode.Default with { FlexShrink = 1 }, s_long, 300, 0, 220, 32), (s_button, null, 520, 0, 80, 20)]);
		Is(Add(null, Px(300, 100)), [(Wide(Val.Grow), s_long, 600, 0, 220, 32), (s_button, null, 820, 0, 80, 20)]);
		Is(Add(null, Px(300, 100)), [(UiNode.Default, "word word word", 900, 0, 112, 16), (s_button, null, 1012, 0, 80, 20)]);
	}

	[Fact]
	public void A_text_with_a_largest_width_wraps_in_it()
	{
		Is(Add(null, Px(400, 100)), [(UiNode.Default with { PositionType = PositionType.Absolute, MaxWidth = Val.Px(200) }, s_long, 0, 0, 200, 32)]);
		// 80 % of 320.
		Is(Add(null, Px(320, 100)), [(UiNode.Default with { MaxWidth = Val.Percent(80) }, s_long, 400, 0, 256, 32)]);
	}

	/// The row is as wide as its texts beside each other, and the percents are of that.
	[Fact]
	public void Percents_in_a_row_as_wide_as_its_content()
	{
		var page = Add(null, Column(700, 400));
		Is(Add(page, UiNode.Default), [.. Enumerable.Range(0, 4).Select(i => (Percent(20), (string?)"word", i * 25.6f, 0f, 25.6f, 16f))]);
		// Of 72 + 32: the first one has to wrap.
		Is(Add(page, UiNode.Default), [(Percent(50), "word word", 0, 16, 52, 32), (Percent(50), "word", 52, 16, 52, 16)]);
		// Its row does not count the second line, where a browser does: Taffy has the height of a row from before its percents are known.
		Is(Add(page, UiNode.Default), [(Percent(100), "word word", 0, 32, 72, 16)]);
		Is(Add(page, UiNode.Default with { AlignSelf = AlignSelf.Stretch }), [(Percent(20), "word", 0, 48, 140, 16), (Percent(20), "word", 140, 48, 140, 16)]);
	}

	[Fact]
	public void The_items_of_a_menu_are_as_wide_as_the_widest()
		=> Is(Add(Add(null, Column(700, 400)), UiNode.Default with { FlexDirection = FlexDirection.Column }), [(Percent(100), "word", 0, 0, 112, 16), (Percent(100), "word word word", 0, 16, 112, 16)]);
}
