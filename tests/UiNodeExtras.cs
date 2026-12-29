using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// <summary><see cref="Visibility"/>, <see cref="GhostNode"/>, <see cref="OverflowClipMargin"/>, <see cref="BorderGradient"/> and several shadows: what the layout and the pointer make of them.</summary>
[Collection("Ui")]
public class UiNodeExtrasTests
{
	private readonly WidgetRig _rig = new();
	private World World => _rig.World;
	private UiLayoutContext Layout => _rig.App.GetResource<UiLayoutContext>();
	private RenderCommand[] Commands => Layout.LastCommands.ToArray();

	private EntityView Spawn(UiNode node, EntityView? parent = null, bool isPainted = true)
	{
		var e = World.Entity().Set(node);
		if (isPainted)
			e.Set(new BackgroundColor(UiColor.White));
		return Under(e, parent);
	}

	private EntityView Under(EntityView e, EntityView? parent)
	{
		if (parent is { } p)
			World.AddChild(p.ID, e.ID);
		return e;
	}

	private static UiNode Size(float w, float h) => UiNode.Default with { Width = Val.Px(w), Height = Val.Px(h), FlexShrink = 0 };

	private (float, float, float, float) Box(EntityView e)
	{
		Assert.True(Layout.TryGetElementBoundingBox(e.ID, out var box));
		return (box.X, box.Y, box.Width, box.Height);
	}

	private ulong Hit(float x, float y)
	{
		_rig.Frame(new Vector2(x, y));
		_rig.Frame(new Vector2(x, y));
		ulong hit = 0;
		// The one that all gestures ask.
		var pick = new UiGesturePick();
		pick.Initialize(_rig.App);
		pick.Fetch(_rig.App);
		hit = pick.TopmostAt(new(x, y)).Entity;
		return hit;
	}

	private bool IsPainted(EntityView e) => Commands.Any(c => c.Id == ElementId.HashNumber((uint)e.ID).Id && c.CommandType == RenderCommandType.Rectangle);

	// ── Visibility ──

	[Fact]
	public void A_hidden_node_keeps_its_room_and_is_neither_painted_nor_hit()
	{
		var row = Spawn(WidgetRig.Box(0, 0, 300, 50), isPainted: false);
		var hidden = Spawn(Size(50, 50), row).Set(new UiContainsByBounds());
		var inner = Spawn(Size(20, 20), hidden).Set(new Text("a"));
		var shown = Spawn(Size(10, 10), hidden);
		var after = Spawn(Size(50, 50), row);
		_rig.Frame();
		Assert.Equal(inner.ID, Hit(5, 5));

		hidden.Set(Visibility.Hidden);
		shown.Set(Visibility.Visible);
		Assert.Equal(0ul, Hit(5, 5));
		Assert.Equal(0ul, Hit(45, 45));
		Assert.Equal(shown.ID, Hit(25, 5));
		Assert.Equal((50, 0, 50, 50), Box(after));
		Assert.Equal((0, 0, 50, 50), Box(hidden));
		Assert.Equal(new Vector2(50), hidden.Get<ComputedNode>().Size);
		Assert.Equal(new[] { shown.ID, after.ID }, new[] { hidden, inner, shown, after }.Where(IsPainted).Select(e => e.ID));
		Assert.DoesNotContain(Commands, c => c.CommandType == RenderCommandType.Text);

		// In place, without a mark, as for what is in the world.
		hidden.Get<Visibility>() = Visibility.Inherited;
		Assert.Equal(inner.ID, Hit(5, 5));
		row.Set(Visibility.Hidden);
		Assert.Equal(0ul, Hit(5, 5));
		Assert.Equal(shown.ID, Hit(25, 5));
		row.Unset<Visibility>();
		Assert.Equal(inner.ID, Hit(5, 5));
		var generation = Layout.LayoutGeneration;
		_rig.Frame();
		_rig.Frame();
		Assert.Equal(generation, Layout.LayoutGeneration);
	}

	[Fact]
	public void The_keyboard_and_a_screen_reader_pass_a_hidden_node_over()
	{
		_rig.App.AddPlugin(new UiAccessibilityPlugin());
		_rig.App.GetResource<AccessibilityRequested>().Value = true;
		var (first, hidden, last) = (Tab(0), Tab(40), Tab(80));
		hidden.Set(Visibility.Hidden);
		var inside = Under(World.Entity().Set(Size(5, 5)).Set(new AccessibleLabel("inside")).Set(Visibility.Visible), hidden);
		_rig.Frame();
		_rig.Frame();
		_rig.Focus.Entity = first.ID;
		_rig.Press(KeyCode.Tab);
		Assert.Equal(last.ID, _rig.Focus.Entity);
		Assert.Equal(new[] { first.ID, last.ID, inside.ID }, _rig.App.GetResource<AccessibilityTree>().Elements.ToArray().Select(e => e.Entity).Order());

		_rig.App.SendEvent(new ActionRequest { Target = hidden.ID, Action = AccessibilityAction.Focus });
		_rig.Frame();
		Assert.Equal(last.ID, _rig.Focus.Entity);
		hidden.Set(Visibility.Visible);
		_rig.Frame();
		_rig.App.SendEvent(new ActionRequest { Target = hidden.ID, Action = AccessibilityAction.Focus });
		_rig.Frame();
		Assert.Equal(hidden.ID, _rig.Focus.Entity);

		EntityView Tab(float y) => Spawn(WidgetRig.Box(0, y)).Set(new Button()).Set(new Focusable()).Set(new TabIndex()).Set(new AccessibleLabel("b"));
	}

	[Fact]
	public void A_hidden_list_does_not_scroll()
	{
		var list = Spawn(WidgetRig.Box(0, 0, 100, 100) with { Overflow = Overflow.Scroll }).Set(new ScrollPosition()).Set(new UiScrollbar());
		Spawn(Size(50, 500), list);
		_rig.App.AddPlugin(new UiScrollbarPlugin());
		_rig.App.AddPlugin(new UiWheelRoutingPlugin());
		_rig.Frame();
		_rig.Frame();
		var bars = _rig.App.GetResource<ScrollbarOverlays>();
		Assert.Single(bars.Bars.ToArray());
		list.Set(Visibility.Hidden);
		_rig.Frame();
		_rig.Frame();
		Assert.Empty(bars.Bars.ToArray());
	}

	// ── GhostNode ──

	[Fact]
	public void The_children_of_a_ghost_are_laid_out_in_its_parent()
	{
		var row = Spawn(WidgetRig.Box(10, 10, 300, 50) with { Gap = Val.Px(5) });
		var a = Spawn(Size(20, 20), row);
		var ghost = Under(World.Entity().Set(new GhostNode()), row);
		var b = Spawn(Size(20, 20), ghost);
		var deeper = Under(World.Entity().Set(new GhostNode()), ghost);
		var c = Spawn(Size(20, 20), deeper);
		var d = Spawn(Size(20, 20), row);
		_rig.Frame();
		Assert.Equal(new[] { 10f, 35, 60, 85 }, new[] { a, b, c, d }.Select(e => Box(e).Item1));
		Assert.Equal(c.ID, Hit(65, 15));

		// What changes below it is seen, and what becomes one.
		b.Get<UiNode>().Width = Val.Px(30);
		b.SetChanged<UiNode>();
		_rig.Frame();
		Assert.Equal(70, Box(c).Item1);
		deeper.Unset<GhostNode>();
		_rig.Frame();
		Assert.Equal(70, Box(d).Item1);
		Assert.False(Layout.TryGetElementBoundingBox(c.ID, out _));
		deeper.Set(new GhostNode());
		_rig.Frame();
		Assert.Equal((70, 95), (Box(c).Item1, Box(d).Item1));
		ghost.Set(Visibility.Hidden);
		_rig.Frame();
		Assert.Equal(new[] { true, false, false, true }, new[] { a, b, c, d }.Select(IsPainted));
	}

	[Fact]
	public void Nodes_under_a_ghost_that_is_a_root_are_roots()
	{
		_rig.App.GetResource<UiSurface>().Cameras.Add(new(900, new(400, 300)));
		var ghost = World.Entity().Set(new GhostNode());
		var one = Spawn(UiNode.Default with { Width = Val.Percent(50), Height = Val.Px(10) }, ghost);
		_rig.Frame();
		Assert.Equal((0, 0, 400, 10), Box(one));
		ghost.Set(new UiTargetCamera(900));
		_rig.Frame();
		Assert.Equal((0, 0, 200, 10), Box(one));
		ghost.Unset<UiTargetCamera>();
		ghost.Unset<GhostNode>();
		_rig.Frame();
		Assert.False(Layout.TryGetElementBoundingBox(one.ID, out _));
	}

	[Fact]
	public void A_window_in_a_ghost_is_dragged_from_where_it_is()
	{
		var frame = Spawn(WidgetRig.Box(100, 50, 400, 400));
		var ghost = Under(World.Entity().Set(new GhostNode()), frame);
		var window = Spawn(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Percent(10), Top = Val.Percent(10), Width = Val.Px(50), Height = Val.Px(50) }, ghost)
			.Set(new UiMovable()).Set(new GlobalZIndex(1));
		_rig.Frame(new Vector2(150, 100));
		_rig.Frame(new Vector2(150, 100));
		_rig.Frame(new Vector2(150, 100), true);
		_rig.Frame(new Vector2(160, 110), true);
		_rig.Frame(new Vector2(160, 110), true);
		Assert.Equal((50, 50), (window.Get<UiNode>().Left.Value, window.Get<UiNode>().Top.Value));
	}

	[Fact]
	public void A_screen_reader_does_not_hear_of_a_ghost()
	{
		_rig.App.AddPlugin(new UiAccessibilityPlugin());
		_rig.App.GetResource<AccessibilityRequested>().Value = true;
		var top = World.Entity().Set(new GhostNode());
		var group = Spawn(WidgetRig.Box(0, 0), top).Set(new RadioGroup());
		var ghost = Under(World.Entity().Set(new GhostNode()), group);
		var radio = Spawn(Size(10, 10), ghost).Set(new RadioButton());
		_rig.Frame();
		_rig.Frame();
		Assert.Equal(new[] { (group.ID, 0ul), (radio.ID, group.ID) }, _rig.App.GetResource<AccessibilityTree>().Elements.ToArray().Select(e => (e.Entity, e.Parent)));
	}

	// ── OverflowClipMargin ──

	public static readonly TheoryData<OverflowClipMargin, float, float> Margins = new()
	{
		{ default, 5, 95 },
		{ OverflowClipMargin.PaddingBox.WithMargin(3), 2, 98 },
		{ OverflowClipMargin.PaddingBox.WithMargin(-3), 5, 95 },
		{ OverflowClipMargin.BorderBox, 0, 100 },
		{ OverflowClipMargin.BorderBox.WithMargin(20), -20, 120 },
		{ OverflowClipMargin.ContentBox, 15, 85 },
		{ OverflowClipMargin.ContentBox.WithMargin(1), 14, 86 },
	};

	[Theory]
	[MemberData(nameof(Margins))]
	public void What_is_in_the_margin_of_a_clip_is_shown_and_hit(OverflowClipMargin margin, float from, float to)
	{
		var box = Spawn(WidgetRig.Box(200, 200, 100, 100) with { Overflow = Overflow.Clip, OverflowClipMargin = margin, BorderInLayout = true, Border = UiRect.All(5), Padding = UiRect.All(10) }, isPainted: false);
		var child = Spawn(Size(300, 300), box);
		child.Get<UiNode>().Margin = new() { Left = Val.Px(-100), Top = Val.Px(-100) };
		_rig.Frame();
		var clip = Assert.Single(Commands, c => c.CommandType == RenderCommandType.ScissorStart).BoundingBox;
		Assert.Equal((200 + from, 200 + from, 200 + to, 200 + to), (clip.X, clip.Y, clip.Right, clip.Bottom));
		if (margin == default)
			return;
		Assert.Equal(child.ID, Hit(200 + from + 0.5f, 250));
		Assert.Equal(child.ID, Hit(250, 200 + to - 0.5f));
		Assert.Equal(0ul, Hit(200 + from - 0.5f, 250));
		Assert.Equal(0ul, Hit(250, 200 + to + 0.5f));
	}

	[Fact]
	public void The_content_box_ends_before_a_scrollbar_in_the_layout()
	{
		_rig.App.GetResource<UiScale>().Value = 2;
		Spawn(WidgetRig.Box(0, 0, 100, 100) with { Overflow = Overflow.Scroll, ScrollbarWidth = 12, OverflowClipMargin = OverflowClipMargin.ContentBox.WithMargin(1) }, isPainted: false);
		_rig.Frame();
		var clip = Assert.Single(Commands, c => c.CommandType == RenderCommandType.ScissorStart).BoundingBox;
		Assert.Equal((-2, -2, 200 - 24 + 2, 202), (clip.X, clip.Y, clip.Right, clip.Bottom));
	}

	// ── BoxShadow, BorderGradient ──

	[Fact]
	public void Further_shadows_lie_behind_the_first()
	{
		_rig.App.GetResource<UiScale>().Value = 2;
		var box = Spawn(WidgetRig.Box(100, 100, 50, 50)).Set(new BoxShadow
		{
			Color = UiColor.Red, OffsetX = 1,
			More = [new() { Color = UiColor.Green, OffsetX = 2, BlurRadius = 3 }, new() { Color = UiColor.Blue, OffsetY = -4, SpreadRadius = 5 }],
		});
		_rig.Frame();
		var shadows = Commands.Where(c => c.CommandType == RenderCommandType.Shadow).Select(c => c.Shadow).ToArray();
		Assert.Equal(new[] { UiColor.Blue, UiColor.Green, UiColor.Red }, shadows.Select(s => s.Color));
		Assert.Equal((-8, 10, 6), (shadows[0].OffsetY, shadows[0].SpreadRadius, shadows[1].BlurRadius));

		// One that is out of sight but for a shadow far away is painted.
		box.Get<UiNode>().Left = Val.Px(-100);
		box.SetChanged<UiNode>();
		_rig.Frame();
		Assert.False(IsPainted(box));
		box.Set(new BoxShadow { Color = UiColor.Red, More = [new() { Color = UiColor.Green, OffsetX = 200 }] });
		_rig.Frame();
		Assert.True(IsPainted(box));
	}

	[Fact]
	public void A_gradient_of_the_border_is_over_its_colour_and_around_the_children()
	{
		Gradient[] gradients = [new() { Stops = [(0, UiColor.Red), (1, UiColor.Blue)] }, new() { Stops = [(0, UiColor.Green)] }];
		var box = Spawn(WidgetRig.Box(0, 0, 50, 50) with { Border = UiRect.All(3) }).Set(new BorderGradient(gradients)).Set(BorderRadius.All(7));
		Spawn(Size(10, 10), box);
		_rig.Frame();
		Assert.Equal(new[] { RenderCommandType.Rectangle, RenderCommandType.Rectangle, RenderCommandType.BorderGradient, RenderCommandType.BorderGradient }, Commands.Select(c => c.CommandType));
		// The first is on top.
		Assert.Equal(new[] { gradients[1], gradients[0] }, Commands[2..].Select(c => c.Gradient.Gradient));
		Assert.All(Commands[2..], c => Assert.Equal((3, 7f), (c.Border.Width.Left, c.Gradient.CornerRadius.TopLeft)));

		box.Set(new BorderColor(UiColor.White));
		_rig.Frame();
		Assert.Equal(new[] { RenderCommandType.Border, RenderCommandType.BorderGradient, RenderCommandType.BorderGradient }, Commands[2..].Select(c => c.CommandType));
		box.Unset<BorderGradient>();
		_rig.Frame();
		Assert.Equal(3, Commands.Length);
	}

	[Fact]
	public void A_scroll_position_set_before_the_first_layout_or_while_hidden_holds()
	{
		var rig = new WidgetRig();
		var list = rig.Spawn(c =>
		{
			var l = c.Spawn().Insert(WidgetRig.Box(0, 0, 100, 100) with { Overflow = Overflow.Scroll, FlexDirection = FlexDirection.Column }).Insert(new ScrollPosition { OffsetY = 60 });
			for (var i = 0; i < 20; i++)
				l.AddChild(c.Spawn().Insert(WidgetRig.Row() with { FlexShrink = 0 }));
			return l.Id;
		});
		float Offset() => rig.World.Get<ScrollPosition>(list).OffsetY;
		float Shown() => rig.App.GetResource<UiLayoutContext>().GetScrollContainerData(UiElementId.Of(list).Id).ScrollPosition.Y;
		void Show(bool shown)
		{
			rig.World.Entity(list).Set(rig.World.Get<UiNode>(list) with { Display = shown ? Display.Flex : Display.None });
			rig.Frame();
			rig.Frame();
		}

		Assert.Equal((60, 60), (Offset(), Shown()));
		Show(false);
		Show(true);
		Assert.Equal((60, 60), (Offset(), Shown()));
		Show(false);
		rig.World.Entity(list).Set(new ScrollPosition { OffsetY = 90 });
		Show(true);
		Assert.Equal((90, 90), (Offset(), Shown()));
		rig.World.Entity(list).Set(new ScrollPosition { OffsetY = 9000 });
		rig.Frame();
		Assert.Equal((500, 500), (Offset(), Shown()));
	}
}
