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
			// What the passes after the first are for: a percent, and a text that wraps to its row.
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

	/// Percents in rows as wide as their content begin anew when something in their row changed: only those.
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

	/// An absolute box that does not stretch is as wide as its text, also when it had a width before.
	[Fact]
	public void An_absolute_box_that_does_not_stretch_forgets_its_width()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		var world = app.GetWorld();
		var root = world.Entity().Set(UiNode.Default with { Width = Val.Px(800), Height = Val.Px(400) });
		var node = UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(0), Right = Val.Px(0), JustifySelf = AlignSelf.Start };
		var kept = Add(world, root, node with { Width = Val.Px(24) }).Set(new Text("some words that wrap when there is no room for them"));
		app.Update();
		kept.Set(node);
		var fresh = Add(world, root, node).Set(new Text("some words that wrap when there is no room for them"));
		for (var i = 0; i < 3; i++)
			app.Update();
		var context = app.GetResource<UiLayoutContext>();
		Assert.True(context.TryGetElementBoundingBox(kept.ID, out var a) && context.TryGetElementBoundingBox(fresh.ID, out var b) && a.Width == b.Width && a.Width > 100);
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

	/// The text begins anew in the cell as it was before: once more when the cell has its new width.
	[Theory]
	[InlineData(ValType.Percent, 40, 0)]
	[InlineData(ValType.Percent, 100, 0)]
	[InlineData(ValType.Grow, 0, 0)]
	[InlineData(ValType.Percent, 40, 1)]
	public void A_text_in_a_cell_grows_with_the_window(ValType type, float percent, int boxesBetween)
	{
		var (kept, box) = Make(200);
		kept.GetResource<UiSurface>().LogicalSize = new Vector2(800, 600);
		for (var i = 0; i < 3; i++)
			kept.Update();
		var (fresh, freshBox) = Make(800);
		Assert.Equal(WidthOf(fresh, freshBox), WidthOf(kept, box));

		(App, ulong) Make(float width)
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(width, 600) });
			var world = app.GetWorld();
			var around = world.Entity().Set(UiNode.Default with { Width = Val.Percent(100), Height = Val.Px(400) });
			around = Add(world, around, UiNode.Default with { Width = type == ValType.Grow ? Val.Grow : Val.Percent(percent), AlignItems = AlignItems.Start });
			for (var i = 0; i < boxesBetween; i++)
				around = Add(world, around, UiNode.Default with { MaxWidth = Val.Percent(90) });
			var text = Add(world, around, UiNode.Default with { MaxWidth = Val.Percent(80) }).Set(new Text(string.Join(' ', Enumerable.Repeat("word", 40))));
			for (var i = 0; i < 3; i++)
				app.Update();
			return (app, text.ID);
		}
	}

	private static float WidthOf(App app, ulong entity) => app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(entity, out var box) ? box.Width : -1;

	/// Its height is that of its content, whatever Height says: FlexBasis goes before it.
	[Fact]
	public void A_column_with_a_basis_in_percent_does_not_grow_with_each_change()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		var world = app.GetWorld();
		var root = world.Entity().Set(UiNode.Default with { FlexDirection = FlexDirection.Column });
		var column = Add(world, root, UiNode.Default with { FlexDirection = FlexDirection.Column, Height = Val.Px(156), FlexShrink = 0, FlexBasis = Val.Percent(32) });
		var first = Add(world, column, UiNode.Default with { Height = Val.Percent(70), Width = Val.Px(20) }).Set(new Text("text"));
		Add(world, column, UiNode.Default with { Height = Val.Percent(70), Width = Val.Px(20) }).Set(new Text("text"));
		app.Update();
		var height = HeightOf();
		for (var i = 1; i < 10; i++)
		{
			first.Set(UiNode.Default with { Height = Val.Percent(70), Width = Val.Px(20 + i) });
			app.Update();
			Assert.Equal(height, HeightOf());
		}

		float HeightOf() => app.GetResource<UiLayoutContext>().TryGetElementBoundingBox(column.ID, out var box) ? box.Height : -1;
	}

	/// Styles and lists are used again: what one frame left in them must not show in the next.
	[Theory]
	[InlineData(5, 300, false)]
	[InlineData(1, 60, true)]
	[InlineData(2, 60, true)]
	[InlineData(3, 60, true)]
	[InlineData(4, 60, true)]
	public void A_tree_that_changed_lays_out_as_a_new_one(int seed, int frames, bool isFlex)
	{
		var random = new Random(seed);
		const int count = 25;
		var nodes = new UiNode[count];
		var texts = new string?[count];
		var grid = new GridTemplate { Columns = [GridTrack.Fr(1), GridTrack.Px(60)] };
		var kept = Spawn();
		for (var frame = 0; frame < frames; frame++)
		{
			for (var change = random.Next(1, 4); change > 0; change--)
			{
				var i = random.Next(count);
				nodes[i] = Random();
				kept.World.Entity(kept.Ids[i]).Set(nodes[i]);
				i = random.Next(count);
				texts[i] = random.Next(2) == 0 ? string.Join(' ', Enumerable.Repeat("word", random.Next(1, 20))) : null;
				if (texts[i] is { } text) kept.World.Set(kept.Ids[i], new Text(text));
				else kept.World.Unset<Text>(kept.Ids[i]);
			}
			// Twice more: Right and Bottom are from the parent's box of the frame before.
			for (var i = 0; i < 3; i++)
				kept.App.Update();
			var fresh = Spawn();
			for (var i = 0; i < 3; i++)
				fresh.App.Update();
			AssertSame(fresh);
			// Nor does a layout anew move what did not change.
			kept.App.GetResource<UiLayoutContext>().MarkLayoutDirty();
			kept.App.Update();
			AssertSame(fresh);

			void AssertSame((App App, World World, ulong[] Ids) fresh)
			{
				for (var i = 0; i < count; i++)
					Assert.Equal((frame, i, BoxOf(fresh, i)), (frame, i, BoxOf(kept, i)));
			}
		}

		(App App, World World, ulong[] Ids) Spawn()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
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

		UiNode Random() => new()
		{
			Display = isFlex ? Display.Flex : (Display)random.Next(4),
			PositionType = (PositionType)(random.Next(4) / 3),
			FlexDirection = (FlexDirection)random.Next(4),
			JustifyContent = (JustifyContent)random.Next(6),
			AlignItems = (AlignItems)random.Next(4),
			Width = Length(), Height = Length(), MinWidth = Length(), MaxHeight = Length(), Left = Length(), Bottom = Length(),
			Padding = UiRect.All(random.Next(8)), Margin = UiRect.All(random.Next(8)), Gap = Val.Px(random.Next(8)),
			FlexGrow = random.Next(3) == 0 ? random.Next(3) : null, FlexWrap = (FlexWrap)random.Next(2),
			Overflow = (Overflow)random.Next(3), BorderInLayout = random.Next(2) == 0, Border = UiRect.All(random.Next(4)),
		};

		Val Length() => random.Next(4) switch { 0 => Val.Px(random.Next(200)), 1 => Val.Percent(random.Next(100)), 2 => Val.Grow, _ => Val.Auto };
	}
}
