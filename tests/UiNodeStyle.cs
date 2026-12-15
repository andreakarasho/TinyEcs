using System;
using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

// The Node fields beyond sizing: margins, flex grow / shrink / basis, wrap, align-self, distributed
// justification, stretch, reverse directions, block, grid, absolute insets, box sizing, floats, rtl.
[Collection("ClayUi")]
public class UiNodeStyleTests
{
	private sealed class Ui
	{
		public readonly World World = new();
		public readonly App App;

		public Ui()
		{
			App = new App(World, ThreadingMode.Single);
			App.AddPlugin(new UiPlugin { LogicalSize = new Vector2(400, 300) });
		}

		public ulong Spawn(UiNode n, ulong parent = 0)
		{
			var e = World.Entity().Set(n).Set(new BackgroundColor(UiColor.White));
			if (parent != 0)
				World.Entity(parent).AddChild(e.ID);
			return e.ID;
		}

		public ulong[] Under(UiNode parent, params UiNode[] kids)
		{
			var p = Spawn(parent);
			return kids.Select(k => Spawn(k, p)).ToArray();
		}

		public void Set<T>(ulong e, T value) where T : struct => World.Set(e, value);

		public (float, float, float, float)[] Boxes(params ulong[] es)
		{
			App.Update();
			return es.Select(e =>
			{
				ref var c = ref World.Get<ComputedNode>(e);
				return (c.Position.X, c.Position.Y, c.Size.X, c.Size.Y);
			}).ToArray();
		}
	}

	private static (float, float, float, float)[] Lay(UiNode parent, params UiNode[] kids)
	{
		var ui = new Ui();
		return ui.Boxes(ui.Under(parent, kids));
	}

	private static UiNode Px(float w, float h) => UiNode.Default with { Width = Val.Px(w), Height = Val.Px(h) };
	private static UiNode Tall(float h) => UiNode.Default with { Height = Val.Px(h) };
	private static UiNode Column(float w, float h) => Px(w, h) with { FlexDirection = FlexDirection.Column };
	private static UiNode Grid(float w, float h) => Px(w, h) with { Display = Display.Grid, AlignItems = AlignItems.Stretch };
	private static UiRect Rect(float l, float r, float t, float b) => new(Val.Px(l), Val.Px(r), Val.Px(t), Val.Px(b));

	[Fact]
	public void Margins_offset_and_space_siblings()
		=> Assert.Equal([(10, 5, 50, 20), (67, 0, 30, 20)],
			Lay(Px(400, 300), Px(50, 20) with { Margin = Rect(10, 0, 5, 0) }, Px(30, 20) with { Margin = Rect(7, 0, 0, 0) }));

	[Fact]
	public void An_auto_margin_centers_and_a_zeroed_one_is_none()
	{
		Assert.Equal([(40f, 0f, 20f, 10f)], Lay(Px(100, 50), Px(20, 10) with { Margin = new(Val.Grow, Val.Grow, Val.Auto, Val.Auto) }));
		Assert.Equal([(0f, 0f, 20f, 10f)], Lay(new UiNode { Width = Val.Px(100), Height = Val.Px(50) }, new UiNode { Width = Val.Px(20), Height = Val.Px(10) }));
	}

	[Fact]
	public void Flex_grow_shrink_and_basis()
	{
		UiNode G(float grow) => Tall(10) with { FlexGrow = grow, FlexBasis = Val.Px(0) };
		Assert.Equal([(0, 0, 100, 10), (100, 0, 200, 10)], Lay(Px(300, 50), G(1), G(2)));
		// Without a FlexShrink, a fixed size never shrinks: it overflows.
		var s = Px(80, 10) with { FlexShrink = 1 };
		Assert.Equal([(0, 0, 45, 10), (45, 0, 45, 10), (90, 0, 10, 10)], Lay(Px(100, 50), s, s, Px(10, 10)));
		Assert.Equal(40, Lay(Px(300, 50), Tall(10) with { FlexBasis = Val.Px(40) })[0].Item3);
	}

	[Fact]
	public void Wrap_breaks_into_lines_with_a_gap_per_axis()
	{
		var wrap = Px(100, 0) with { FlexWrap = FlexWrap.Wrap, Height = Val.Auto };
		var k = Px(40, 20);
		Assert.Equal([(0, 0, 40, 20), (40, 0, 40, 20), (0, 20, 40, 20)], Lay(wrap, k, k, k));
		Assert.Equal([(0, 0, 40, 20), (50, 0, 40, 20), (0, 24, 40, 20)],
			Lay(wrap with { Gap = Val.Px(99), ColumnGap = Val.Px(10), RowGap = Val.Px(4) }, k, k, k));
		// One of the two: the other stays Gap.
		Assert.Equal([(0, 0, 40, 20), (46, 0, 40, 20), (0, 21, 40, 20)], Lay(wrap with { Gap = Val.Px(6), RowGap = Val.Px(1) }, k, k, k));
	}

	[Fact]
	public void Align_self_overrides_the_parent()
		=> Assert.Equal([80f, 40f, 0f], Lay(Px(100, 100), Px(20, 20) with { AlignSelf = AlignSelf.End }, Px(20, 20) with { AlignSelf = AlignSelf.Center }, Px(20, 20)).Select(b => b.Item2));

	[Theory]
	[InlineData(JustifyContent.SpaceBetween, 100, 0, 40, 80)]
	[InlineData(JustifyContent.SpaceEvenly, 100, 10, 40, 70)]
	[InlineData(JustifyContent.SpaceAround, 90, 5, 35, 65)]
	public void Distributed_justification(JustifyContent j, float width, float a, float b, float c)
		=> Assert.Equal([a, b, c], Lay(Px(width, 20) with { JustifyContent = j }, Px(20, 20), Px(20, 20), Px(20, 20)).Select(x => x.Item1));

	[Fact]
	public void Stretch_fills_the_cross_axis()
	{
		Assert.Equal([(0f, 0f, 100f, 10f)], Lay(Column(100, 100) with { AlignItems = AlignItems.Stretch }, Tall(10)));
		Assert.Equal([(0f, 0f, 10f, 50f)], Lay(Px(100, 50), UiNode.Default with { Width = Val.Px(10), AlignSelf = AlignSelf.Stretch }));
	}

	[Fact]
	public void Reverse_directions_start_from_the_end_but_for_the_logical_alignments()
	{
		Assert.Equal([(80, 0, 20, 10), (50, 0, 30, 10)], Lay(Px(100, 100) with { FlexDirection = FlexDirection.RowReverse }, Px(20, 10), Px(30, 10)));
		Assert.Equal([(0, 80, 10, 20), (0, 50, 10, 30)], Lay(Px(100, 100) with { FlexDirection = FlexDirection.ColumnReverse }, Px(10, 20), Px(10, 30)));
		float X(JustifyContent j) => Lay(Px(100, 50) with { FlexDirection = FlexDirection.RowReverse, JustifyContent = j }, Px(20, 10))[0].Item1;
		Assert.Equal([80f, 0f, 0f, 80f], [X(JustifyContent.Start), X(JustifyContent.End), X(JustifyContent.LogicalStart), X(JustifyContent.LogicalEnd)]);
		float Y(AlignItems a) => Lay(Px(100, 50) with { FlexWrap = FlexWrap.WrapReverse, AlignItems = a }, Px(20, 10))[0].Item2;
		Assert.Equal([40f, 0f, 0f, 40f], [Y(AlignItems.Start), Y(AlignItems.End), Y(AlignItems.LogicalStart), Y(AlignItems.LogicalEnd)]);
	}

	[Fact]
	public void Baseline_lines_the_items_up_at_their_bottoms()
		=> Assert.Equal([(0, 0, 20, 40), (20, 30, 20, 10)], Lay(Px(100, 100) with { AlignItems = AlignItems.Baseline }, Px(20, 40), Px(20, 10)));

	[Theory]
	[InlineData(AlignContent.Start, 0, 20)]
	[InlineData(AlignContent.Center, 30, 50)]
	[InlineData(AlignContent.End, 60, 80)]
	[InlineData(AlignContent.SpaceBetween, 0, 80)]
	[InlineData(AlignContent.SpaceEvenly, 20, 60)]
	[InlineData(AlignContent.SpaceAround, 15, 65)]
	[InlineData(AlignContent.Stretch, 0, 50)]
	public void Align_content_distributes_the_lines(AlignContent a, float first, float second)
		=> Assert.Equal([first, second], Lay(Px(100, 100) with { FlexWrap = FlexWrap.Wrap, AlignContent = a }, Px(60, 20), Px(60, 20)).Select(b => b.Item2));

	[Fact]
	public void Block_stacks_full_width_around_its_floats()
	{
		var block = Px(100, 100) with { Display = Display.Block };
		Assert.Equal([(0, 0, 100, 10), (0, 10, 100, 10)], Lay(block, Tall(10), Tall(10)));
		UiNode F(Float side) => Px(30, 20) with { Float = side };
		UiNode C(Clear c) => Tall(10) with { Display = Display.Block, Clear = c };
		Assert.Equal([(0, 0, 30, 20), (70, 0, 30, 20), (0, 20, 100, 10)], Lay(block, F(Float.Left), F(Float.Right), C(Clear.Both)));
		Assert.Equal(20, Lay(block, F(Float.Left), C(Clear.Left))[1].Item2);
		Assert.Equal(0, Lay(block, F(Float.Left), C(Clear.None))[1].Item2);
		Assert.Equal(0, Lay(Px(100, 100), F(Float.Right))[0].Item1);
	}

	[Fact]
	public void Absolute_insets_in_px_and_percent()
	{
		UiNode A(Val l, Val t, Val r, Val b, Val w) => Tall(20) with { PositionType = PositionType.Absolute, Left = l, Top = t, Right = r, Bottom = b, Width = w };
		var au = Val.Auto;
		// Padding doesn't move an absolute child: it sits at the parent's edges.
		Assert.Equal([(200, 75, 40, 20), (320, 250, 40, 20), (290, 0, 100, 20), (10, 0, 380, 20)], Lay(Px(400, 300) with { Padding = UiRect.All(8) },
			A(Val.Percent(50), Val.Percent(25), au, au, Val.Px(40)),
			A(au, au, Val.Percent(10), Val.Percent(10), Val.Px(40)),
			A(au, Val.Px(0), Val.Px(10), au, Val.Percent(25)),
			// Both sides: stretched between them.
			A(Val.Px(10), au, Val.Px(10), au, au)));
	}

	[Fact]
	public void Relative_insets_are_opt_in()
	{
		UiNode K(bool on) => Px(20, 20) with { Left = Val.Px(5), Top = Val.Px(7), RelativeInsets = on };
		// The offset one keeps its place in the flow: the next sibling doesn't move.
		Assert.Equal([(0, 0, 20, 20), (25, 7, 20, 20), (40, 0, 20, 20)], Lay(Px(100, 100), K(false), K(true), Px(20, 20)));
	}

	[Fact]
	public void Box_sizing_and_a_border_in_the_layout()
	{
		(float, float, float, float) Run(bool inLayout, BoxSizing sizing)
		{
			var ui = new Ui();
			var p = ui.Spawn(Px(50, 30) with { Border = UiRect.All(3), BorderInLayout = inLayout, BoxSizing = sizing, Padding = UiRect.All(2) });
			var b = ui.Boxes(p, ui.Spawn(Px(5, 5), p));
			return (b[0].Item3, b[0].Item4, b[1].Item1, b[1].Item2);
		}
		Assert.Equal((50, 30, 2, 2), Run(false, BoxSizing.BorderBox));
		Assert.Equal((54, 34, 2, 2), Run(false, BoxSizing.ContentBox));
		Assert.Equal((50, 30, 5, 5), Run(true, BoxSizing.BorderBox));
		Assert.Equal((60, 40, 5, 5), Run(true, BoxSizing.ContentBox));
	}

	[Fact]
	public void A_border_in_the_layout_draws_on_the_outer_edge_and_clips_inside()
	{
		var ui = new Ui();
		var e = ui.Spawn(Px(50, 30) with { Border = UiRect.All(4), BorderInLayout = true, Overflow = Overflow.Clip });
		ui.Set(e, new BorderColor(UiColor.Red));
		ui.Spawn(Px(100, 10), e);
		ui.App.Update();
		var cmds = ui.App.GetResource<UiClayContext>().LastCommands.ToArray();
		var border = cmds.Single(c => c.CommandType == RenderCommandType.Border).BoundingBox;
		Assert.Equal((0, 50), (border.X, border.Width));
		var s = cmds.Single(c => c.CommandType == RenderCommandType.ScissorStart).BoundingBox;
		Assert.Equal((4, 4, 42, 22), (s.X, s.Y, s.Width, s.Height));
	}

	[Fact]
	public void Grow_shares_the_main_axis_and_stretches_across()
	{
		var g1 = UiNode.Default with { Width = Val.Grow, Height = Val.Grow };
		// Grows from its min; capped across, it takes 100% of the sized parent and is centered.
		var g2 = g1 with { MinWidth = Val.Px(20), MaxHeight = Val.Px(30) };
		Assert.Equal([(10, 40, 40, 40), (55, 10, 55, 100), (115, 45, 75, 30)],
			Lay(Px(200, 120) with { Padding = UiRect.All(10), Gap = Val.Px(5), AlignItems = AlignItems.Center }, Px(40, 40), g1, g2));
	}

	[Fact]
	public void A_scrollbar_width_takes_space_in_the_layout()
	{
		UiNode List(float w) => Column(100, 50) with { Overflow = Overflow.Scroll, AlignItems = AlignItems.Stretch, ScrollbarWidth = w };
		Assert.Equal(100, Lay(List(0), Tall(200))[0].Item3);
		Assert.Equal(90, Lay(List(10), Tall(200))[0].Item3);
		// A row that scrolls down: its percent children share what the gutter leaves.
		Assert.Equal(50, Lay(Px(120, 50) with { Overflow = Overflow.Scroll, ScrollbarWidth = 20 }, Tall(10) with { Width = Val.Percent(50) })[0].Item3);

		// The bar takes that width where the layout left it, and no padding.
		var ui = new Ui();
		ui.App.AddPlugin(new UiScrollbarPlugin());
		var l = ui.Spawn(List(10));
		ui.Set(l, new ScrollPosition());
		ui.Set(l, new UiScrollbar { Style = UiScrollbarStyle.Flat, Width = 3 });
		var k = ui.Spawn(Tall(200), l);
		ui.App.Update();
		Assert.Equal(90, ui.Boxes(k)[0].Item3);
		var bar = Assert.Single(ui.App.GetResource<ScrollbarOverlays>().Bars);
		Assert.Equal((90, 10), (bar.TrackX, bar.TrackWidth));
		Assert.Equal(Val.Px(0), ui.World.Get<UiNode>(l).Padding.Right);
	}

	[Fact]
	public void An_element_without_pointer_events_lets_the_pick_through()
	{
		var ui = new Ui();
		var under = ui.Spawn(Px(50, 50));
		var over = ui.Spawn(Px(50, 50) with { PositionType = PositionType.Absolute });
		UiHit Pick()
		{
			UiHit hit = default;
			var done = false;
			ui.App.AddSystem((UiGesturePick pick) =>
			{
				if (!done) hit = pick.Compute(new Vector2(10, 10));
				done = true;
			}).InStage(Stage.Last).SingleThreaded().Build();
			ui.App.Update();
			return hit;
		}
		ui.App.Update();
		Assert.Equal(over, Pick().Entity);
		ui.World.Add<UiPointerEventsNone>(over);
		Assert.Equal(under, Pick().Entity);
	}

	[Fact]
	public void Overflow_per_axis()
	{
		var list = UiNode.Default with { Overflow = Overflow.Scroll };
		Assert.Equal((Overflow.Clip, Overflow.Scroll), list.OverflowAxes);
		Assert.True(list.ScrollsY && !list.ScrollsX && list.Clips);
		var sideways = UiNode.Default with { OverflowX = Overflow.Scroll, OverflowY = Overflow.Clip };
		Assert.True(sideways.ScrollsX && !sideways.ScrollsY && sideways.Clips);
		Assert.False(UiNode.Default.Clips || default(UiNode).Clips);
	}

	[Fact]
	public void Grid_tracks_and_placement()
	{
		var ui = new Ui();
		var grid = ui.Spawn(Grid(300, 100));
		ui.Set(grid, new GridTemplate { Columns = [GridTrack.Px(50), GridTrack.Fr(1), GridTrack.Percent(20)], Rows = [GridTrack.Px(30), GridTrack.Auto] });
		var a = ui.Spawn(UiNode.Default, grid);
		var b = ui.Spawn(UiNode.Default, grid);
		ui.Set(b, new GridPlacement { ColumnStart = 2, ColumnSpan = 2, RowStart = 1, RowSpan = 1 });
		var c = ui.Spawn(Px(20, 15), grid);
		// Explicitly placed past the template: an implicit auto row.
		var d = ui.Spawn(UiNode.Default, grid);
		ui.Set(d, new GridPlacement { ColumnStart = 2, ColumnSpan = 1, RowStart = 2, RowSpan = 2 });
		var got = ui.Boxes(a, b, c, d);
		Assert.Equal([(0, 0, 50, 30), (50, 0, 250, 30), (0, 30, 20, 15)], got[..3]);
		Assert.Equal((50, 30, 190), (got[3].Item1, got[3].Item2, got[3].Item3));

		// Replacing the template relayouts; so does dropping it.
		ui.Set(grid, new GridTemplate { Columns = [GridTrack.Px(80), GridTrack.Fr(1), GridTrack.Percent(20)] });
		Assert.Equal(80, ui.Boxes(a)[0].Item3);
	}

	[Fact]
	public void Grid_auto_tracks_and_flow()
	{
		var ui = new Ui();
		var grid = ui.Spawn(Grid(100, 100));
		ui.Set(grid, new GridTemplate { AutoRows = [GridTrack.Px(10), GridTrack.Px(20)], AutoColumns = [GridTrack.Px(30)], AutoFlow = GridAutoFlow.Column, Rows = [GridTrack.Px(5), GridTrack.Px(6)] });
		Assert.Equal([(0, 0, 30, 5), (0, 5, 30, 6), (30, 0, 30, 5)], ui.Boxes(ui.Spawn(UiNode.Default, grid), ui.Spawn(UiNode.Default, grid), ui.Spawn(UiNode.Default, grid)));
	}

	[Fact]
	public void Grid_minmax_fit_content_and_dense()
	{
		var ui = new Ui();
		var grid = ui.Spawn(Grid(200, 50));
		ui.Set(grid, new GridTemplate { Columns = [GridTrack.MinMax(new(GridBreadthKind.Px, 30), new(GridBreadthKind.Fr, 1)), GridTrack.FitContent(Val.Px(50))] });
		var a = ui.Spawn(UiNode.Default, grid);
		var b = ui.Spawn(UiNode.Default, grid);
		ui.Spawn(Px(80, 10), b);
		var got = ui.Boxes(a, b);
		// The fit-content track stops at its limit; the minmax's fr takes the rest.
		Assert.Equal((150, 150, 50), (got[0].Item3, got[1].Item1, got[1].Item3));

		ui = new Ui();
		grid = ui.Spawn(Px(30, 50) with { Display = Display.Grid });
		ui.Set(grid, new GridTemplate { Columns = [GridTrack.Px(10), GridTrack.Px(10), GridTrack.Px(10)], AutoFlow = GridAutoFlow.RowDense });
		ui.Spawn(Px(10, 10), grid);
		ui.Set(ui.Spawn(Px(10, 10), grid), new GridPlacement { ColumnSpan = 3 });
		Assert.Equal((10, 0, 10, 10), ui.Boxes(ui.Spawn(Px(10, 10), grid))[0]);
	}

	[Fact]
	public void Grid_repeat_keeps_counts_and_fits_auto_ones()
	{
		var track = GridTrack.MinMax(new(GridBreadthKind.Px, 44), new(GridBreadthKind.Fr, 1));
		(Ui, ulong, ulong[]) Make(float width, GridTrack columns, int kids)
		{
			var ui = new Ui();
			var g = ui.Spawn(Grid(width, 50));
			ui.Set(g, new GridTemplate { Columns = [columns] });
			return (ui, g, Enumerable.Range(0, kids).Select(_ => ui.Spawn(Tall(10), g)).ToArray());
		}
		var (ui, g, es) = Make(100, GridTrack.Repeat(3, track), 3);
		Assert.Equal(88, ui.Boxes(es)[2].Item1);

		// The relayout follows the container: the grid's tracks are recomputed at each width.
		(ui, g, es) = Make(100, GridTrack.AutoRepeat(false, [track]), 3);
		Assert.Equal([(0, 0, 50, 10), (50, 0, 50, 10), (0, 25, 50, 10)], ui.Boxes(es));
		ui.Set(g, Grid(150, 50));
		Assert.Equal([(0, 0, 50, 10), (50, 0, 50, 10), (100, 0, 50, 10)], ui.Boxes(es));

		// Fit collapses the empty tracks, so the items share the whole width.
		(ui, g, es) = Make(200, GridTrack.AutoRepeat(true, [track]), 1);
		Assert.Equal(200, ui.Boxes(es)[0].Item3);
	}

	[Fact]
	public void Grid_negative_lines_named_lines_and_areas()
	{
		var ui = new Ui();
		var grid = ui.Spawn(Grid(90, 60));
		var (c, r) = (GridTrack.Px(30), GridTrack.Px(20));
		ui.Set(grid, new GridTemplate { Columns = [c, c, c], Rows = [r, r, r], ColumnNames = [["left"], ["mid"], [], ["right"]], Areas = [new("foot", 3, 4, 1, 4)] });
		// -1 is the last line: the whole row.
		var full = ui.Spawn(UiNode.Default, grid);
		ui.Set(full, new GridPlacement { ColumnStart = 1, ColumnEnd = -1, RowStart = 1, RowSpan = 1 });
		var named = ui.Spawn(UiNode.Default, grid);
		ui.Set(named, new GridPlacementNames { ColumnStart = "mid", ColumnEnd = "right" });
		ui.Set(named, new GridPlacement { RowStart = 2, RowSpan = 1 });
		var area = ui.Spawn(UiNode.Default, grid);
		ui.Set(area, GridPlacementNames.Area("foot"));
		Assert.Equal([(0, 0, 90, 20), (30, 20, 60, 20), (0, 40, 90, 20)], ui.Boxes(full, named, area));

		// A names change alone relayouts, and so does its removal.
		ui.Set(named, new GridPlacementNames { ColumnStart = "left", ColumnEnd = "mid" });
		Assert.Equal((0, 20, 30, 20), ui.Boxes(named)[0]);
		ui.Set(named, new GridPlacementNames { ColumnStart = "left", ColumnEnd = "right" });
		Assert.Equal(90, ui.Boxes(named)[0].Item3);
		ui.World.Unset<GridPlacementNames>(named);
		Assert.Equal(30, ui.Boxes(named)[0].Item3);
	}

	[Fact]
	public void Justify_items_and_self_place_grid_items()
	{
		var ui = new Ui();
		var grid = ui.Spawn(Px(100, 50) with { Display = Display.Grid, JustifyItems = AlignItems.Center });
		ui.Set(grid, new GridTemplate { Columns = [GridTrack.Fr(1)] });
		// Two auto rows stretch over the 50.
		Assert.Equal([(40, 0, 20, 10), (80, 25, 20, 10)], ui.Boxes(ui.Spawn(Px(20, 10), grid), ui.Spawn(Px(20, 10) with { JustifySelf = AlignSelf.End }, grid)));
	}

	[Fact]
	public void Rtl_mirrors_flex_and_block()
	{
		Assert.Equal([(80, 0, 20, 10), (50, 0, 30, 10)], Lay(Px(100, 50) with { Direction = UiDirection.Rtl }, Px(20, 10), Px(30, 10)));
		Assert.Equal(80, Lay(Px(100, 50) with { Direction = UiDirection.Rtl, Display = Display.Block }, Px(20, 10))[0].Item1);
	}

	[Fact]
	public void A_gradient_paints_over_the_background_first_on_top()
	{
		var ui = new Ui();
		var e = ui.Spawn(Px(50, 30));
		var (a, b) = (new Gradient { Degrees = 90, Stops = [(0, UiColor.Red), (1, UiColor.Blue)] }, new Gradient { Degrees = 0, Stops = [(0, UiColor.White), (1, UiColor.Black)] });
		ui.Set(e, new UiGradient([a, b]));
		ui.App.Update();
		var cmds = ui.App.GetResource<UiClayContext>().LastCommands.ToArray();
		Assert.Equal([RenderCommandType.Rectangle, RenderCommandType.Gradient, RenderCommandType.Gradient], cmds.Select(c => c.CommandType));
		Assert.Same(a, cmds[2].Gradient.Gradient);
		Assert.Equal((127.5f, 127.5f), (a.ColorAt(25, 10, 50, 30).R, a.ColorAt(25, 10, 50, 30).B));
		Assert.Equal(UiColor.Black, b.ColorAt(10, 0, 50, 30));
	}
}
