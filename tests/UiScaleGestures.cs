using System.Numerics;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

// The gestures at a UiScale: Node values are UiScale times smaller than the layout, which the pick and the boxes are in.
// The layout is laid out for real. The mouse is fed as UiRenderPlugin does, in px of the surface (the same as a Node's),
// or by a host that draws the layout pixel by pixel, in the layout's.
[Collection("Ui")]
public class UiScaleGestureTests
{
	private sealed class Rig
	{
		public readonly App App = new(new World(), ThreadingMode.Single);
		public readonly MouseInput Mouse = new();
		public bool MouseInLayout;
		private float _time;

		public Rig(float scale, params IPlugin[] plugins)
		{
			App.AddResource(Mouse);
			App.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
			App.AddPlugin(new UiWindowPlugin());
			foreach (var p in plugins) App.AddPlugin(p);
			App.GetResource<UiScale>().Value = scale;
		}

		public World World => App.GetWorld();
		public UiLayoutContext Layout => App.GetResource<UiLayoutContext>();

		public void Step(float x, float y, bool down = false, float wheel = 0)
		{
			Mouse.SetSnapshot(new Vector2(x, y), down ? MouseButtons.Left : MouseButtons.None, wheel);
			Mouse.Update(_time += 16f);
			Layout.MouseToLayout = MouseInLayout ? Vector2.One : new Vector2(LayoutSystem.Usable(App.GetResource<UiScale>()));
			var p = App.GetResource<UiPointer>();
			(p.Position, p.Down) = (Mouse.Position * Layout.MouseToLayout, down);
			App.Update();
		}

		public void Drag(float x, float y, float dx, float dy)
		{
			Step(x, y);
			Step(x, y, down: true);
			Step(x + dx, y + dy, down: true);
			Step(x + dx, y + dy);
		}

		public ulong Box(UiNode node, ulong parent = 0)
		{
			var e = World.Entity().Set(node with { PositionType = PositionType.Absolute }).Set(new BackgroundColor(UiColor.White));
			if (parent != 0) World.AddChild(parent, e.ID);
			return e.ID;
		}

		public ulong Window(UiNode node)
		{
			var id = Box(node);
			World.Set<UiMovable>(id);
			World.Set(id, new GlobalZIndex(1));
			Settle();
			return id;
		}

		public ulong Window(float x, float y, float w, float h) => Window(At(x, y, w, h));

		public void Settle()
		{
			for (var i = 0; i < 3; i++) Step(0, 0);
		}

		public UiNode Node(ulong id) => World.Get<UiNode>(id);

		/// The laid-out box on the surface: a Node's px, whatever the scale.
		public (float X, float Y, float W, float H) OnSurface(ulong id)
		{
			var c = World.Get<ComputedNode>(id);
			var s = App.GetResource<UiScale>().Value;
			return (Px(c.Position.X), Px(c.Position.Y), Px(c.Size.X), Px(c.Size.Y));
			float Px(float v) => MathF.Round(v / s, 2);
		}
	}

	[Fact]
	public void A_press_in_another_window_holds_no_grip_at_the_same_place()
	{
		var rig = new Rig(1, new UiResizablePlugin());
		// Not one that moves: those are found by what is on top.
		var box = rig.Box(At(100, 100, 200, 150));
		rig.World.Set(box, new UiResizable { MinW = 120, MinH = 100 });
		rig.Settle();
		rig.Layout.IsMouseOutside = true;
		rig.Drag(295, 245, 20, 20);
		Assert.Equal((100f, 100f, 200f, 150f), rig.OnSurface(box));
		rig.Layout.IsMouseOutside = false;
		rig.Drag(295, 245, 20, 20);
		Assert.Equal((100f, 100f, 220f, 170f), rig.OnSurface(box));
	}

	/// Sets the scale to what <paramref name="next"/> returns (0: leaves it) in a system of the stage.
	private static void SetScaleIn(Rig rig, string stage, Func<float> next)
	{
		var system = rig.App.AddSystem((ResMut<UiScale> s) => { if (next() is not 0 and var v) s.Value.Value = v; })
			.InStage(stage switch { "First" => Stage.First, "PreUpdate" => Stage.PreUpdate, _ => Stage.Update });
		(stage == "Update" ? system.Before(UiWindowPlugin.DragLabel) : system).Build();
	}

	[Theory]
	[InlineData("First", false)]
	[InlineData("PreUpdate", false)]
	[InlineData("Update", false)]
	[InlineData("First", true)]
	public void A_scale_set_after_the_mouse_was_fed_does_not_move_a_held_window(string stage, bool hostFeedsAgain)
	{
		float next = 0;
		var rig = new Rig(1);
		SetScaleIn(rig, stage, () => next);
		// A host of its own system in First, which already sees the new scale.
		if (hostFeedsAgain)
			rig.App.AddSystem((ResMut<UiLayoutContext> c, Res<UiScale> s) => { c.Value.MouseToLayout = new Vector2(s.Value.Value); }).InStage(Stage.First).Build();
		var win = rig.Window(100, 50, 80, 80);
		rig.Step(140, 90);
		rig.Step(140, 90, down: true);
		rig.Step(150, 90, down: true);
		next = 2;
		rig.Step(151, 90, down: true);
		Assert.Equal((111f, 50f, 80f, 80f), rig.OnSurface(win));
		rig.Step(151, 90, down: true);
		Assert.Equal((111f, 50f, 80f, 80f), rig.OnSurface(win));
	}

	[Theory]
	[InlineData("First")]
	[InlineData("PreUpdate")]
	[InlineData("Update")]
	public void A_slider_that_sets_the_scale_follows_the_mouse_and_settles(string stage)
	{
		var rig = new Rig(1, new SliderPlugin());
		var track = rig.Box(At(100, 100, 220, 20));
		rig.World.Set(track, new Interaction());
		rig.World.Set(track, new SelfUpdate());
		rig.World.Set(track, new SliderRange(0.5f, 2.5f));
		rig.World.Set(track, new SliderValue(1));
		rig.World.Set(track, new Slider { ThumbLength = 20 });
		var thumb = rig.Box(UiNode.Default, track);
		rig.World.Set<SliderThumb>(thumb);
		rig.World.Set(thumb, new Interaction());
		rig.Settle();
		SetScaleIn(rig, stage, () => rig.World.Get<SliderValue>(track).Value);

		rig.Step(160, 110);
		rig.Step(160, 110, down: true);
		for (var x = 170; x <= 210; x += 10) // 0.01 a px
		{
			rig.Step(x, 110, down: true);
			Assert.Equal(1 + (x - 160) * 0.01f, rig.World.Get<SliderValue>(track).Value, 0.001f);
		}
		for (var i = 0; i < 4; i++)
			rig.Step(210, 110, down: true);
		var laidOut = rig.Layout.LayoutGeneration;
		rig.Step(210, 110, down: true);
		Assert.Equal(laidOut, rig.Layout.LayoutGeneration);
		Assert.Equal(1.5f, rig.App.GetResource<UiScale>().Value, 0.001f);
	}

	// The layout takes 0.01 for a scale it cannot use, and so does the mouse.
	[Theory]
	[InlineData(0f)]
	[InlineData(-1f)]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void An_unusable_scale_does_no_harm_to_a_held_window(float bad)
	{
		var rig = new Rig(1);
		var win = rig.Window(100, 50, 80, 80);
		rig.Step(140, 90);
		rig.Step(140, 90, down: true);
		rig.App.GetResource<UiScale>().Value = bad;
		for (var i = 0; i < 4; i++) rig.Step(150, 90, down: true);
		var laidOut = rig.Layout.LayoutGeneration;
		rig.Step(150, 90, down: true);
		Assert.Equal(laidOut, rig.Layout.LayoutGeneration);
		rig.Step(150, 90);
		rig.App.GetResource<UiScale>().Value = 1;
		rig.Settle();
		Assert.Equal((110f, 50f, 80f, 80f), rig.OnSurface(win));
	}

	private static UiNode At(float x, float y, float w, float h)
		=> UiNode.Default with { Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(w), Height = Val.Px(h) };

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_dragged_window_moves_as_far_as_the_mouse(float scale)
	{
		var rig = new Rig(scale);
		var win = rig.Window(100, 50, 80, 80);
		var drag = rig.App.GetResource<ActiveWindowDrag>();

		rig.Step(140, 90);
		rig.Step(140, 90, down: true);
		Assert.Equal((100f, 50f, 80f, 80f), rig.OnSurface(win)); // the press alone moves nothing
		rig.Step(150, 95, down: true);
		Assert.Equal((110f, 55f, 80f, 80f), rig.OnSurface(win));
		Assert.Equal(new Vector2(10, 5), drag.FrameDelta);
		rig.Step(151, 95, down: true);
		Assert.Equal((111f, 55f, 80f, 80f), rig.OnSurface(win));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_window_dragged_with_a_mouse_in_the_layout_stays_under_it(float scale)
	{
		var rig = new Rig(scale) { MouseInLayout = true };
		var win = rig.Window(100, 50, 80, 80);

		rig.Drag(140 * scale, 90 * scale, 30, 60);
		var at = rig.World.Get<ComputedNode>(win).Position;
		Assert.Equal((100 * scale + 30, 50 * scale + 60), (at.X, at.Y));
	}

	[Theory]
	[InlineData(1f, 2f)]
	[InlineData(2f, 0.5f)]
	[InlineData(1.5f, 1f)]
	public void A_new_scale_between_two_drags_or_inside_one_keeps_the_window_under_the_mouse(float first, float second)
	{
		var rig = new Rig(first);
		var win = rig.Window(100, 50, 80, 80);
		rig.Drag(140, 90, 20, 10);
		Assert.Equal((120f, 60f, 80f, 80f), rig.OnSurface(win));

		rig.App.GetResource<UiScale>().Value = second;
		rig.Settle();
		rig.Drag(160, 100, 20, 10);
		Assert.Equal((140f, 70f, 80f, 80f), rig.OnSurface(win));

		rig.Step(180, 110);
		rig.Step(180, 110, down: true);
		rig.App.GetResource<UiScale>().Value = first;
		rig.Step(190, 115, down: true);
		Assert.Equal((150f, 75f, 80f, 80f), rig.OnSurface(win));
	}

	// A drag writes Left and Top: a window placed otherwise starts from where it is, at every scale as at 1.
	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_window_placed_by_other_edges_or_percent_drags_as_at_scale_1(float scale)
	{
		var rig = new Rig(scale);
		var corner = rig.Window(UiNode.Default with { Right = Val.Px(100), Bottom = Val.Px(100), Width = Val.Px(80), Height = Val.Px(80) });
		Assert.Equal((620f, 420f, 80f, 80f), rig.OnSurface(corner));
		rig.Drag(660, 460, 20, 10);
		Assert.Equal((640f, 430f, 80f, 80f), rig.OnSurface(corner));
		rig.Drag(680, 470, 20, 10);
		Assert.Equal((660f, 440f, 80f, 80f), rig.OnSurface(corner));

		var middle = rig.Window(UiNode.Default with { Left = Val.Percent(50), Top = Val.Percent(50), Width = Val.Px(80), Height = Val.Px(80) });
		Assert.Equal((400f, 300f, 80f, 80f), rig.OnSurface(middle));
		rig.Drag(440, 340, 200, 100);
		Assert.Equal((600f, 400f, 80f, 80f), rig.OnSurface(middle));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_window_handed_to_the_mouse_is_centred_on_it(float scale)
	{
		var rig = new Rig(scale);
		var win = rig.Window(500, 400, 80, 60);
		rig.App.GetResource<ForcedWindowDrag>().Owner = win;
		rig.Step(200, 100, down: true);
		Assert.Equal((160f, 70f, 80f, 60f), rig.OnSurface(win));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void The_resize_grip_is_at_the_corner_and_follows_the_mouse(float scale)
	{
		var rig = new Rig(scale, new UiResizablePlugin());
		var win = rig.Window(100, 100, 200, 150);
		rig.World.Set(win, new UiResizable { MinW = 120, MinH = 100, MaxW = 260, WholePixels = true });

		rig.Drag(291, 241, 7, -9); // the inner corner of the 10 px grip
		Assert.Equal((100f, 100f, 207f, 141f), rig.OnSurface(win));
		rig.Drag(306, 240, 200, -200);
		Assert.Equal((100f, 100f, 260f, 100f), rig.OnSurface(win));
		rig.Drag(359, 199, -300, 0);
		Assert.Equal((100f, 100f, 120f, 100f), rig.OnSurface(win));

		rig.Drag(209, 195, 5, 5); // beside the grip: the window moves
		Assert.Equal((105f, 105f, 120f, 100f), rig.OnSurface(win));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_dropped_window_snaps_flush_and_its_group_moves_as_one(float scale)
	{
		var rig = new Rig(scale, new UiAnchorPlugin());
		var a = rig.Window(100, 100, 50, 50);
		var b = rig.Window(300, 100, 50, 50);
		rig.World.Set(a, new UiAnchorable { Kind = 1 });
		rig.World.Set(b, new UiAnchorable { Kind = 1 });

		rig.Step(320, 120);
		rig.Step(320, 120, down: true);
		for (var i = 0; i < 3; i++) rig.Step(150, 120, down: true); // over a's right half
		var ghost = rig.App.GetResource<UiAnchorPreview>().Entity;
		Assert.Equal((150f, 100f, 50f, 50f), rig.OnSurface(ghost));
		rig.Step(150, 120);
		rig.Settle();
		Assert.Equal((150f, 100f, 50f, 50f), rig.OnSurface(b));

		rig.Drag(120, 120, 30, 20);
		rig.Settle();
		Assert.Equal((130f, 120f, 50f, 50f), rig.OnSurface(a));
		Assert.Equal((180f, 120f, 50f, 50f), rig.OnSurface(b));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_smaller_surface_takes_a_window_just_inside_it(float scale)
	{
		var rig = new Rig(scale, new UiSurfaceBoundsPlugin());
		var win = rig.Window(500, 300, 200, 100);
		rig.App.GetResource<UiSurface>().LogicalSize = new Vector2(400, 300);
		rig.Settle();
		Assert.Equal((200f, 200f, 200f, 100f), rig.OnSurface(win));

		// Larger widgets on the same screen: the surface has fewer px. The boxes are still those of the old scale.
		rig.App.GetResource<UiScale>().Value = scale * 1.25f;
		rig.App.GetResource<UiSurface>().LogicalSize = new Vector2(320, 240);
		rig.Settle();
		Assert.Equal((120f, 140f, 200f, 100f), rig.OnSurface(win));
	}

	private static ulong List(Rig rig, UiScrollbarLane? lane = null)
	{
		var win = rig.Window(100, 100, 200, 200);
		var view = rig.Box(At(0, 0, 200, 100) with { FlexDirection = FlexDirection.Column, OverflowX = Overflow.Scroll, OverflowY = Overflow.Scroll }, win);
		rig.World.Set(view, new ScrollPosition());
		rig.World.Set(view, new UiScrollbar { Style = UiScrollbarStyle.Flat });
		if (lane is { } l) rig.World.Set(view, l);
		var content = rig.World.Entity().Set(UiNode.Default with { Width = Val.Px(400), Height = Val.Px(1000), FlexShrink = 0 }).Set(new BackgroundColor(UiColor.White));
		rig.World.AddChild(view, content.ID);
		rig.Settle();
		return view;
	}

	private static (ScrollbarBar Side, ScrollbarBar Bottom) Bars(Rig rig)
	{
		var bars = rig.App.GetResource<ScrollbarOverlays>().Bars;
		return (Assert.Single(bars, b => !b.Horizontal), Assert.Single(bars, b => b.Horizontal));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_scrollbar_fills_the_room_kept_for_it_and_its_thumb_follows_the_mouse(float scale)
	{
		var rig = new Rig(scale, new UiScrollbarPlugin());
		var view = List(rig);
		var (side, bottom) = Bars(rig);
		Assert.Equal(new Vector4(292, 100, 8, 92) * scale, new Vector4(side.TrackX, side.TrackY, side.TrackWidth, side.TrackHeight));
		Assert.Equal(new Vector4(100, 192, 192, 8) * scale, new Vector4(bottom.TrackX, bottom.TrackY, bottom.TrackWidth, bottom.TrackHeight));
		Assert.Equal(28 * scale, side.ThumbHeight, 0.01f);

		rig.Drag(293, 101, 0, 32); // half of the 64 px the thumb has
		Assert.Equal(side.MaxScroll / 2, rig.World.Get<ScrollPosition>(view).OffsetY, 0.1f);
		Assert.Equal((116f + 16) * scale, Bars(rig).Side.ThumbTop, 0.1f);
		Assert.Equal((100f, 100f, 200f, 200f), rig.OnSurface(rig.World.Get<TinyEcs.Parent>(view).Id));

		rig.Drag(293, 186, 0, 0); // the track under the thumb: a page
		Assert.Equal(side.MaxScroll / 2 + side.PageHeight, rig.World.Get<ScrollPosition>(view).OffsetY, 0.1f);
	}

	[Theory]
	[InlineData(1f, 2f, false)]
	[InlineData(2f, 0.5f, false)]
	[InlineData(1f, 2f, true)]
	public void A_new_scale_keeps_a_held_thumb_under_the_mouse(float first, float second, bool sideways)
	{
		var rig = new Rig(first, new UiScrollbarPlugin());
		var view = List(rig);
		ScrollbarBar Bar() => sideways ? Bars(rig).Bottom : Bars(rig).Side;
		void Hold(float along) => rig.Step(sideways ? along : 293, sideways ? 193 : along, down: true);
		float Offset() => rig.World.Get<ScrollPosition>(view) is var at && sideways ? at.OffsetX : at.OffsetY;
		rig.Step(sideways ? 105 : 293, sideways ? 193 : 105);
		Hold(105);
		Hold(112);
		Assert.Equal(107, Bar().ThumbTop / first, 0.1f);

		rig.App.GetResource<UiScale>().Value = second;
		for (var i = 0; i < 2; i++)
		{
			Hold(112);
			Assert.Equal(107, Bar().ThumbTop / second, 0.1f);
		}
		Hold(113);
		Assert.Equal(108, Bar().ThumbTop / second, 0.1f);
		Hold(400);
		Assert.Equal(Bar().MaxScroll, Offset(), 0.01f);
		Hold(112);
		Assert.Equal(107, Bar().ThumbTop / second, 0.1f);
		Hold(105);
		Assert.Equal(0, Offset(), 0.01f);
	}

	// Fonts have whole sizes: 13 px are 19 at 1.5, so the list is longer at 1 than the scales say.
	[Fact]
	public void A_held_thumb_reaches_the_end_of_text_that_a_new_scale_made_longer()
	{
		var rig = new Rig(1.5f, new UiScrollbarPlugin());
		var view = List(rig);
		var text = rig.World.Entity().Set(UiNode.Default with { FlexShrink = 0 })
			.Set(new Text(string.Join('\n', Enumerable.Repeat("line", 200)))).Set(new TextFont { Size = 13 });
		rig.World.AddChild(view, text.ID);
		rig.Settle();
		rig.Step(293, 105);
		rig.Step(293, 105, down: true);
		rig.App.GetResource<UiScale>().Value = 1;
		for (var i = 0; i < 2; i++) rig.Step(293, 400, down: true);
		Assert.Equal(Bars(rig).Side.MaxScroll, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
	}

	// The drag keeps the travel and the range of the press.
	[Fact]
	public void Content_that_grows_under_a_held_thumb_does_not_move_it_at_scale_1()
	{
		var rig = new Rig(1, new UiScrollbarPlugin());
		var view = List(rig);
		var max = Bars(rig).Side.MaxScroll;
		rig.Step(293, 105);
		rig.Step(293, 105, down: true);
		rig.Step(293, 121, down: true);
		Assert.Equal(max / 4, rig.World.Get<ScrollPosition>(view).OffsetY);
		rig.World.AddChild(view, rig.World.Entity().Set(UiNode.Default with { Width = Val.Px(10), Height = Val.Px(1000), FlexShrink = 0 }).ID);
		for (var i = 0; i < 2; i++) rig.Step(293, 121, down: true);
		Assert.True(Bars(rig).Side.MaxScroll > max * 2);
		Assert.Equal(max / 4, rig.World.Get<ScrollPosition>(view).OffsetY);
		rig.Step(293, 400, down: true);
		Assert.Equal(max, rig.World.Get<ScrollPosition>(view).OffsetY);
	}

	// Offset and range are those of the last layout until the next one.
	[Fact]
	public void A_step_in_the_frame_of_a_new_scale_has_the_units_of_the_offset()
	{
		var rig = new Rig(1, new UiWheelRoutingPlugin(), new UiScrollbarPlugin());
		rig.App.GetResource<UiScrollbarSkin>().Skinned = () => new UiScrollbarArt { ArrowDown = 12 };
		var view = List(rig);
		rig.World.Set(view, new UiScrollbar { Style = UiScrollbarStyle.Skinned });
		rig.Settle();
		rig.App.GetResource<UiScale>().Value = 2;
		rig.Step(75, 75, wheel: -1);
		Assert.Equal(90, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);

		rig.App.GetResource<UiScale>().Value = 1;
		rig.Settle();
		var side = Bars(rig).Side;
		rig.App.GetResource<UiScale>().Value = 2;
		var arrow = new Vector2(side.TrackX + 5, side.TrackY + side.TrackHeight + 5) / 2;
		rig.Step(arrow.X, arrow.Y, down: true);
		Assert.Equal(130, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_lane_beside_the_box_and_the_arrows_have_the_scale(float scale)
	{
		var rig = new Rig(scale, new UiScrollbarPlugin());
		rig.App.GetResource<UiScrollbarSkin>().Skinned = () => new UiScrollbarArt { ArrowUp = 10, ArrowDown = 12, Thumb = 20 };
		var view = List(rig, new UiScrollbarLane { Gap = 6, ExtendTop = 4, ExtendBottom = 8 });
		rig.World.Set(view, new UiScrollbar { Style = UiScrollbarStyle.Skinned });
		rig.Settle();
		var (side, _) = Bars(rig);
		// 100 - 4 + 10 down; 100 + 4 + 8 - 14 for the bottom bar - 22 for the arrows long.
		Assert.Equal(new Vector4(306, 106, 14, 76) * scale, new Vector4(side.TrackX, side.TrackY, side.TrackWidth, side.TrackHeight));
		Assert.Equal((20 * scale, 10 * scale, 12 * scale), (side.ThumbHeight, side.ArrowUp, side.ArrowDown));

		rig.Drag(310, 190, 0, 0); // the lower arrow
		Assert.Equal(ScrollbarGeometry.ArrowStep * scale, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_wheel_notch_scrolls_the_same_content_px(float scale)
	{
		var rig = new Rig(scale, new UiWheelRoutingPlugin());
		var view = List(rig);
		rig.Step(150, 150, wheel: -1);
		Assert.Equal(90 * scale, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
		rig.World.Set(view, new UiWheelStep { Pixels = 20 });
		rig.Step(150, 150, wheel: -1);
		Assert.Equal(110 * scale, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
		rig.Step(350, 150, wheel: -1); // beside the box
		Assert.Equal(110 * scale, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
		Assert.False(rig.Mouse.WheelConsumed);
	}

	// Without the router the layout scrolls what is under the pointer, 30 px a notch.
	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void The_layouts_own_wheel_scrolls_the_same_content_px(float scale)
	{
		var rig = new Rig(scale);
		var view = List(rig);
		rig.Step(150, 150);
		rig.Layout.ScrollDelta = new Vector2(0, -1);
		rig.Step(150, 150);
		Assert.Equal(30 * scale, rig.World.Get<ScrollPosition>(view).OffsetY, 0.01f);
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void A_sliders_thumb_fits_its_track_and_follows_the_mouse(float scale)
	{
		var rig = new Rig(scale, new SliderPlugin());
		var track = rig.Box(At(100, 100, 240, 40) with { Border = UiRect.All(10), BorderInLayout = true });
		rig.World.Set(track, new Interaction());
		rig.World.Set(track, new SelfUpdate());
		rig.World.Set(track, new Slider { ThumbLength = 20 });
		var thumb = rig.Box(UiNode.Default, track);
		rig.World.Set<SliderThumb>(thumb);
		rig.World.Set(thumb, new Interaction());
		rig.Settle();
		Assert.Equal((110f, 110f, 20f, 20f), rig.OnSurface(thumb));

		rig.Drag(120, 120, 50, 0); // a quarter of the 200 px the thumb has
		rig.Settle();
		Assert.Equal(0.25f, rig.World.Get<SliderValue>(track).Value, 0.001f);
		Assert.Equal((160f, 110f, 20f, 20f), rig.OnSurface(thumb));
		rig.Drag(220, 120, 0, 0); // a press on the track takes its middle there
		rig.Settle();
		Assert.Equal(0.5f, rig.World.Get<SliderValue>(track).Value, 0.001f);
	}

	[Theory]
	[InlineData(0.5f, 2f)]
	[InlineData(1f, 1f)]
	[InlineData(1f, 1.5f)]
	public void A_popover_stays_at_its_anchor_in_the_frame_of_a_new_scale(float first, float second)
	{
		var rig = new Rig(first, new PopoverPlugin());
		var anchor = rig.Box(At(100, 100, 80, 20));
		var pop = rig.Box(At(0, 0, 120, 60));
		rig.World.Set(pop, new Popover { Anchor = anchor, Gap = 2 });
		rig.Settle();
		Assert.Equal((100f, 122f, 120f, 60f), rig.OnSurface(pop));

		rig.App.GetResource<UiScale>().Value = second;
		rig.Step(0, 0);
		Assert.Equal((100f, 122f, 120f, 60f), rig.OnSurface(pop));
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1.1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void Nothing_is_laid_out_while_a_held_window_rests(float scale)
	{
		var rig = new Rig(scale, new UiResizablePlugin(), new UiAnchorPlugin(), new UiSurfaceBoundsPlugin(), new UiScrollbarPlugin(), new SliderPlugin());
		var win = rig.World.Get<TinyEcs.Parent>(List(rig)).Id;
		rig.World.Set(win, new UiResizable());
		var track = rig.Box(At(400, 100, 101, 21));
		rig.World.Set(track, new Slider());
		rig.World.Set(track, new SliderValue(0.3f));
		rig.World.Set<SliderThumb>(rig.Box(UiNode.Default, track));
		rig.Settle();

		foreach (var grab in new[] { new Vector2(150, 250), new Vector2(295, 295) })
		{
			rig.Step(grab.X, grab.Y);
			rig.Step(grab.X, grab.Y, down: true);
			for (var i = 0; i < 4; i++) rig.Step(grab.X + 3, grab.Y + 3, down: true);
			var laidOut = rig.Layout.LayoutGeneration;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 3; i++) rig.Step(grab.X + 3, grab.Y + 3, down: true);
			Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
			Assert.Equal(laidOut, rig.Layout.LayoutGeneration);
			rig.Drag(grab.X + 3, grab.Y + 3, -3, -3);
		}
	}
}
