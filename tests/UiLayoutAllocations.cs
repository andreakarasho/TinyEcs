using System;
using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using Xunit;
using BevyStage = TinyEcs.Bevy.Stage;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// What a frame that lays out anew allocates, once warm.
[Collection("Ui")]
public class UiLayoutAllocationTests
{
	private struct Moves { public int By; }

	// The change of one frame: every element with Moves, as an animation of its width would.
	private static (App App, UiLayoutContext Context) Make(Action<World> spawn)
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		spawn(app.GetWorld());
		var frame = 0;
		app.AddSystem((Query<Data<UiNode, Moves>> nodes) =>
		{
			frame++;
			foreach (var (e, node, moves) in nodes)
			{
				node.Ref.Width = Val.Px(50 + frame * moves.Ref.By % 40);
				nodes.SetChanged<UiNode>(e.Ref);
			}
		}).InStage(BevyStage.Update).Build();
		return (app, app.GetResource<UiLayoutContext>());
	}

	private static EntityView Add(World world, EntityView parent, UiNode node)
	{
		var child = world.Entity().Set(node).Set(new BackgroundColor(UiColor.White));
		world.AddChild(parent.ID, child.ID);
		return child;
	}

	private static long BytesOfWarmFrames(App app, UiLayoutContext context)
	{
		for (var i = 0; i < 100; i++)
			app.Update();
		var generation = context.LayoutGeneration;
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			app.Update();
		var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		// Or nothing was measured.
		Assert.Equal(generation + 100, context.LayoutGeneration);
		return bytes;
	}

	[Theory]
	[InlineData(FlexDirection.Row)]
	[InlineData(FlexDirection.Column)]
	public void Moving_nodes_allocate_nothing(FlexDirection direction)
	{
		var (app, context) = Make(world =>
		{
			var root = world.Entity().Set(UiNode.Default with { Width = Val.Px(600), Height = Val.Px(400), FlexDirection = direction, Gap = Val.Px(4) });
			for (var i = 0; i < 5; i++)
				Add(world, root, UiNode.Default with { Height = Val.Px(20) }).Set(new Moves { By = i + 1 });
			// A percent, and a text that wraps to its row.
			Add(world, root, UiNode.Default with { Width = Val.Percent(30), Height = Val.Percent(10) }).Set(new Text("some text that wraps"));
			Add(world, root, UiNode.Default with { Width = Val.Grow });
		});
		Assert.Equal(0, BytesOfWarmFrames(app, context));
	}

	[Fact]
	public void Turning_nodes_allocate_nothing()
	{
		var (app, context) = Make(world =>
		{
			var root = world.Entity().Set(UiNode.Default with { Width = Val.Px(600), Height = Val.Px(400), Overflow = Overflow.Clip }).Set(new UiTransform());
			var turns = Add(world, root, UiNode.Default with { Width = Val.Px(50), Height = Val.Px(20), Overflow = Overflow.Clip }).Set(new Text("text")).Set(new UiTransform());
			Add(world, turns, UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(10), Height = Val.Px(10) }).Set(new ClipToParent());
		});
		var angle = 0f;
		app.AddSystem((Query<Data<UiTransform>> all) =>
		{
			foreach (var (e, transform) in all)
			{
				transform.Ref.Rotation = angle += 0.01f;
				all.SetChanged<UiTransform>(e.Ref);
			}
		}).InStage(BevyStage.Update).Build();
		Assert.Equal(0, BytesOfWarmFrames(app, context));
	}

	[Fact]
	public void Moving_nodes_with_absolute_ones_in_them_allocate_nothing()
	{
		var (app, context) = Make(world =>
		{
			for (var i = 0; i < 3; i++)
			{
				var window = world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(i * 50), Height = Val.Px(200) }).Set(new Moves { By = i + 1 });
				var row = Add(world, window, UiNode.Default with { Width = Val.Grow, Height = Val.Px(20) });
				Add(world, row, UiNode.Default with { PositionType = PositionType.Absolute, Right = Val.Px(2), Width = Val.Px(10), Height = Val.Px(10) });
				Add(world, row, UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Percent(50), Height = Val.Px(10) }).Set(new Moves { By = 2 });
			}
		});
		Assert.Equal(0, BytesOfWarmFrames(app, context));
	}

	private sealed class CountingMeasurer : ITextMeasurer
	{
		public int Calls;
		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
		{
			Calls++;
			return new(text.Length * 8, 16);
		}
	}

	/// What did not change comes from the cache.
	[Theory]
	[InlineData(FlexDirection.Row)]
	[InlineData(FlexDirection.Column)]
	public void A_changed_row_of_a_list_measures_no_other(FlexDirection direction)
	{
		Assert.InRange(CallsWith(200), 1, CallsWith(5));

		int CallsWith(int rows)
		{
			var measurer = new CountingMeasurer();
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600), TextMeasurer = measurer });
			var world = app.GetWorld();
			var list = world.Entity().Set(UiNode.Default with { Width = Val.Px(700), Height = Val.Px(500), FlexDirection = FlexDirection.Column, AlignItems = AlignItems.Start, Overflow = Overflow.Scroll });
			var cells = new EntityView[rows];
			for (var i = 0; i < rows; i++)
			{
				var row = Add(world, list, UiNode.Default with { FlexDirection = direction });
				for (var c = 0; c < 4; c++)
					cells[i] = Add(world, row, direction == FlexDirection.Row ? UiNode.Default with { Width = Val.Percent(20) } : UiNode.Default with { Height = Val.Percent(20) }).Set(new Text("a cell"));
			}
			for (var i = 0; i < 5; i++)
				app.Update();
			measurer.Calls = 0;
			cells[2].Set(new Text("another cell"));
			app.Update();
			return measurer.Calls;
		}
	}

	/// The float is in a block of its own, and what is behind that one has to go below it, also when only that changed.
	[Fact]
	public void A_float_in_a_block_that_did_not_change_still_counts_for_the_next()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		var world = app.GetWorld();
		var root = world.Entity().Set(UiNode.Default with { Display = Display.Block, Width = Val.Px(400), Height = Val.Px(400) });
		var inner = Add(world, root, UiNode.Default with { Display = Display.Block });
		Add(world, inner, UiNode.Default with { Float = Float.Left, Width = Val.Px(20), Height = Val.Px(20) });
		var below = Add(world, root, UiNode.Default with { Display = Display.Block, Clear = Clear.Both, Height = Val.Px(10) });
		app.Update();
		Assert.Equal(20, YOfBelow());
		below.Set(UiNode.Default with { Display = Display.Block, Clear = Clear.Both, Height = Val.Px(12) });
		app.Update();
		Assert.Equal(20, YOfBelow());

		float YOfBelow() => app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(below.ID, out var box) ? box.Y : -1;
	}

	/// To align the first lines, a row or a grid lays its children out while it is only measured itself.
	[Theory]
	[InlineData(Display.Grid)]
	[InlineData(Display.Flex)]
	public void What_is_measured_for_a_baseline_does_not_stay(Display display)
	{
		var (kept, text) = Make(600);
		kept.GetResource<UiSurface>().LogicalSize = new Vector2(800, 300);
		for (var i = 0; i < 3; i++)
			kept.Update();
		var (fresh, freshText) = Make(300);
		Assert.Equal(BoxOf(fresh, freshText), BoxOf(kept, text));

		(App, ulong) Make(float height)
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, height) });
			var world = app.GetWorld();
			var around = world.Entity().Set(UiNode.Default with { Width = Val.Percent(50) });
			var row = Add(world, around, UiNode.Default with { Display = display, Width = Val.Percent(100), AlignItems = AlignItems.Baseline })
				.Set(new GridTemplate { Columns = [GridTrack.Auto, GridTrack.Fr(1), GridTrack.Auto] });
			ulong middle = 0;
			for (var i = 0; i < 3; i++)
			{
				var cell = Add(world, row, UiNode.Default with { FlexGrow = i == 1 ? 1 : 0 });
				var text = Add(world, cell, UiNode.Default with { Width = Val.Percent(i == 1 ? 50 : 100) }).Set(new Text(string.Join(' ', Enumerable.Repeat("word", 1 + i))));
				if (i == 1)
					middle = text.ID;
			}
			for (var i = 0; i < 3; i++)
				app.Update();
			return (app, middle);
		}

		static BoundingBox? BoxOf(App app, ulong entity) => app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(entity, out var box) ? box : null;
	}

	/// The box is narrower than its border at first: its inside is 4 px less than none, and then 4 px.
	[Fact]
	public void An_absolute_box_in_one_narrower_than_its_border()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		var world = app.GetWorld();
		var around = world.Entity().Set(UiNode.Default with { Width = Val.Px(120) });
		var node = UiNode.Default with { Width = Val.Percent(10), Padding = UiRect.All(2), Border = UiRect.All(2), BorderInLayout = true };
		var narrow = Add(world, around, node);
		Add(world, around, UiNode.Default with { Width = Val.Px(130) });
		var inside = Add(world, narrow, UiNode.Default with { PositionType = PositionType.Absolute, MaxWidth = Val.Percent(50), Margin = UiRect.All(3) }).Set(new Text("some words"));
		app.Update();
		Assert.Equal(0, WidthOf());
		narrow.Set(node with { Width = Val.Px(8) });
		app.Update();
		Assert.Equal(2, WidthOf());

		float WidthOf() => app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(inside.ID, out var box) ? box.Width : -1;
	}

	/// Styles, lists and what Taffy measured are used again: what one frame left in them must not show in the next.
	/// All of the first five and the first two flex trees differed once.
	[Theory]
	[InlineData(175, false)]
	[InlineData(248, false)]
	[InlineData(346, false)]
	[InlineData(694, false)]
	[InlineData(941, false)]
	[InlineData(1, false)]
	[InlineData(2, false)]
	[InlineData(175, true)]
	[InlineData(372, true)]
	[InlineData(1, true)]
	[InlineData(2, true)]
	[InlineData(3, true)]
	[InlineData(4, true)]
	public void A_tree_that_changed_lays_out_as_a_new_one(int seed, bool isFlex)
	{
		var random = new Random(seed);
		const int count = 25;
		var nodes = new UiNode[count];
		var texts = new string?[count];
		var grid = new GridTemplate { Columns = [GridTrack.Auto, GridTrack.Fr(1), GridTrack.Px(60)] };
		var size = new Vector2(800, 600);
		for (var i = 0; i < count; i++)
		{
			if (random.Next(2) == 0)
				texts[i] = Words();
			nodes[i] = Random(texts[i] != null);
		}
		var kept = Spawn();
		for (var frame = 0; frame < 40; frame++)
		{
			if (random.Next(3) == 0)
				kept.App.GetResource<UiSurface>().LogicalSize = size = new Vector2(random.Next(1, 9) * 100, 600);
			for (var change = random.Next(1, 4); change > 0; change--)
			{
				var i = random.Next(count);
				nodes[i] = Random(texts[i] != null);
				kept.World.Entity(kept.Ids[i]).Set(nodes[i]);
				i = random.Next(count);
				texts[i] = random.Next(2) == 0 ? Words() : null;
				if (texts[i] is { } text) kept.World.Set(kept.Ids[i], new Text(text));
				else kept.World.Unset<Text>(kept.Ids[i]);
			}
			// Twice more: Right and Bottom are from the parent's box of the frame before.
			for (var i = 0; i < 3; i++)
				kept.App.Update();
			var fresh = Spawn();
			for (var i = 0; i < 3; i++)
				fresh.App.Update();
			for (var i = 0; i < count; i++)
				Assert.Equal((frame, i, BoxOf(fresh, i)), (frame, i, BoxOf(kept, i)));
		}

		(App App, World World, ulong[] Ids) Spawn()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = size });
			var (world, ids) = (app.GetWorld(), new ulong[count]);
			for (var i = 0; i < count; i++)
			{
				ids[i] = world.Entity().Set(nodes[i]).Set(new BackgroundColor(UiColor.White)).Set(grid).ID;
				if (texts[i] is { } text)
					world.Set(ids[i], new Text(text));
				if (i > 0)
					world.AddChild(ids[(i - 1) / 3], ids[i]);
			}
			return (app, world, ids);
		}

		static BoundingBox? BoxOf((App App, World World, ulong[] Ids) tree, int i)
			=> tree.App.GetResource<UiLayoutContext>().TryGetElementBoundingBox(tree.Ids[i], out var box) ? box : null;

		string Words() => string.Join(' ', Enumerable.Repeat("word", random.Next(1, 20)));

		UiNode Random(bool isText)
		{
			var node = new UiNode
			{
				Display = isFlex ? Display.Flex : (Display)random.Next(4),
				PositionType = (PositionType)(random.Next(5) / 4),
				FlexDirection = (FlexDirection)random.Next(4),
				JustifyContent = (JustifyContent)random.Next(6),
				AlignItems = random.Next(2) == 0 ? AlignItems.Baseline : (AlignItems)random.Next(4),
				Width = Length(), Height = Length(), MinWidth = Rare(), MaxWidth = Rare(), MinHeight = Rare(), MaxHeight = Rare(),
				Left = Length(), Right = Rare(), Top = Rare(), Bottom = Length(),
				Padding = UiRect.All(random.Next(8)), Margin = UiRect.All(random.Next(8)), Gap = Val.Px(random.Next(8)),
				FlexGrow = random.Next(3) == 0 ? random.Next(3) : null, FlexShrink = random.Next(3) == 0 ? random.Next(2) : null, FlexWrap = (FlexWrap)random.Next(2),
				AlignSelf = (AlignSelf)(random.Next(3) == 0 ? random.Next(6) : 0), JustifySelf = (AlignSelf)(random.Next(3) == 0 ? random.Next(5) : 0),
				Overflow = (Overflow)random.Next(3), BorderInLayout = random.Next(2) == 0, Border = UiRect.All(random.Next(4)),
			};
			if (!isFlex)
			{
				if (random.Next(3) == 0) node.Float = (Float)random.Next(3);
				if (random.Next(3) == 0) node.Clear = (Clear)random.Next(4);
			}
			// Many percents in boxes that are as large as their content, and texts with a largest width.
			if (random.Next(2) == 0) node.Width = random.Next(2) == 0 ? Val.Percent(random.Next(10, 101)) : Val.Auto;
			if (random.Next(2) == 0) node.Height = random.Next(2) == 0 ? Val.Percent(random.Next(10, 101)) : Val.Auto;
			if (random.Next(isText ? 2 : 5) == 0) node.MaxWidth = Val.Percent(random.Next(20, 101));
			if (random.Next(6) == 0) node.FlexBasis = Length();
			return node;
		}

		Val Rare() => random.Next(4) == 0 ? Length() : default;
		Val Length() => random.Next(4) switch { 0 => Val.Px(random.Next(200)), 1 => Val.Percent(random.Next(100)), 2 => Val.Grow, _ => Val.Auto };
	}
}
