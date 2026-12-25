using System;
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

/// <summary>A <see cref="UiTransform"/> moves what is shown and what the pointer finds, and nothing of the layout.</summary>
[Collection("Ui")]
public class UiTransformTests
{
	private readonly WidgetRig _rig = new();
	private const float Quarter = MathF.PI / 2;

	private EntityView Spawn(float x, float y, float width, float height, EntityView? parent = null, bool paints = true)
	{
		var e = _rig.World.Entity().Set(UiNode.Default with
		{
			PositionType = parent is null ? PositionType.Absolute : PositionType.Relative, RelativeInsets = true,
			Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(width), Height = Val.Px(height),
		});
		if (paints)
			e.Set(new BackgroundColor(UiColor.White));
		if (parent is { } p)
			_rig.World.AddChild(p.ID, e.ID);
		return e;
	}

	private RenderCommand[] Commands() => _rig.App.GetResource<UiRenderCommands>().Span.ToArray();

	private ulong Under(float x, float y)
	{
		ulong hit = 0;
		_rig.App.AddSystem((UiGesturePick pick) => { hit = pick.Compute(new(x, y)).Entity; }).InStage(Stage.Last).Build();
		_rig.Frame();
		return hit;
	}

	private static void Near(Vector2 expected, Vector2 actual) => Assert.True(Vector2.Distance(expected, actual) < 0.01f, $"expected {expected}, was {actual}");

	[Fact]
	public void The_layout_does_not_know_of_it_and_a_UI_without_one_has_none()
	{
		var (parent, sibling) = (Spawn(100, 100, 200, 100), Spawn(400, 100, 50, 50));
		var child = Spawn(0, 0, 40, 20, parent);
		_rig.Frame();
		Assert.All(Commands(), c => Assert.Null(c.Transform));
		var before = child.Get<ComputedNode>();
		Assert.Null(before.Transform);

		parent.Set(new UiTransform { Translation = Val2.Px(10, 20), Rotation = 0.3f });
		_rig.Frame();
		Assert.Equal((before.Position, before.Size), (child.Get<ComputedNode>().Position, child.Get<ComputedNode>().Size));
		Assert.NotNull(child.Get<ComputedNode>().Transform);
		Assert.Null(sibling.Get<ComputedNode>().Transform);

		parent.Unset<UiTransform>();
		_rig.Frame();
		Assert.All(Commands(), c => Assert.Null(c.Transform));
		Assert.Null(child.Get<ComputedNode>().Transform);
	}

	[Fact]
	public void It_scales_then_turns_around_the_middle_then_moves()
	{
		var e = Spawn(100, 100, 40, 20).Set(new UiTransform { Translation = new(Val.Percent(50), Val.Vh(10)), Scale = new(2, 1), Rotation = Quarter });
		_rig.Frame();
		var to = e.Get<ComputedNode>().Transform!.Value;
		// The middle is (120, 110); half of its own width and a tenth of the surface's 600.
		Near(new(140, 170), Vector2.Transform(new(120, 110), to));
		// Its right end goes down, clockwise as the angles of an image.
		Near(new(140, 210), Vector2.Transform(new(140, 110), to));
	}

	[Fact]
	public void Children_go_with_it_and_have_their_own_inside()
	{
		var parent = Spawn(100, 100, 100, 100).Set(UiTransform.FromScale(new(2)));
		var child = Spawn(0, 0, 20, 20, parent).Set(UiTransform.FromXY(Val.Px(5), Val.Px(0)));
		var floating = Spawn(0, 0, 10, 10, parent);
		floating.Get<UiNode>().PositionType = PositionType.Absolute;
		_rig.Frame();
		// The parent reaches from (50, 50) to (250, 250).
		Near(new(60, 50), Vector2.Transform(new(100, 100), child.Get<ComputedNode>().Transform!.Value));
		Near(new(50, 50), Vector2.Transform(new(100, 100), floating.Get<ComputedNode>().Transform!.Value));
	}

	[Fact]
	public void Px_are_scaled_with_the_UI()
	{
		_rig.App.GetResource<UiScale>().Value = 2;
		var e = Spawn(10, 10, 20, 20).Set(UiTransform.FromTranslation(Val2.Px(5, 0)));
		_rig.Frame();
		Near(new(30, 20), Vector2.Transform(new(20, 20), e.Get<ComputedNode>().Transform!.Value));
	}

	[Fact]
	public void The_pointer_finds_what_is_shown()
	{
		// 100 x 20 stands upright after a quarter turn: from (140, 60) to (160, 160).
		var e = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter));
		_rig.Frame();
		Assert.Equal(e.ID, Under(150, 65));
		Assert.Equal(0ul, Under(105, 110));
	}

	[Fact]
	public void Nothing_is_found_of_what_has_no_size_left()
	{
		Spawn(100, 100, 100, 100).Set(UiTransform.FromScale(new(0, 1)));
		_rig.Frame();
		Assert.Equal(0ul, Under(150, 150));
	}

	[Fact]
	public void A_clip_turns_with_its_node()
	{
		var clip = Spawn(100, 100, 100, 20, paints: false).Set(UiTransform.FromRotation(Quarter));
		clip.Get<UiNode>().Overflow = Overflow.Clip;
		var child = Spawn(0, 0, 100, 100, clip);
		_rig.Frame();
		// The child would reach from (60, 60) to (160, 160).
		Assert.Equal(child.ID, Under(150, 150));
		Assert.Equal(0ul, Under(100, 150));
	}

	[Fact]
	public void A_float_that_is_clipped_has_each_clip_in_its_place()
	{
		var outer = Spawn(0, 0, 100, 100);
		outer.Get<UiNode>().Overflow = Overflow.Clip;
		var inner = Spawn(0, 0, 50, 50, outer).Set(UiTransform.FromRotation(0.5f));
		inner.Get<UiNode>().Overflow = Overflow.Clip;
		var floating = Spawn(0, 0, 10, 10, inner).Set(new ClipToParent());
		floating.Get<UiNode>().PositionType = PositionType.Absolute;
		_rig.Frame();
		var id = floating.Get<ComputedNode>().ElementId;
		var own = Commands().Where(c => c.Id == id).ToArray();
		Assert.Equal([RenderCommandType.ScissorStart, RenderCommandType.ScissorStart, RenderCommandType.Rectangle, RenderCommandType.ScissorEnd, RenderCommandType.ScissorEnd], own.Select(c => c.CommandType));
		Assert.Null(own[0].Transform);
		Assert.Equal(100, own[0].BoundingBox.Width);
		Assert.NotNull(own[1].Transform);
		Assert.Equal(50, own[1].BoundingBox.Width);
		Assert.NotNull(floating.Get<ComputedNode>().Transform);
	}

	[Fact]
	public void What_is_moved_into_the_surface_is_painted_and_what_is_moved_out_is_not()
	{
		var into = Spawn(-200, 0, 50, 50).Set(UiTransform.FromXY(Val.Px(200), default));
		var outOf = Spawn(0, 100, 50, 50).Set(UiTransform.FromXY(Val.Px(-200), default));
		_rig.Frame();
		Assert.True(into.Has<ComputedNode>());
		Assert.False(outOf.Has<ComputedNode>());
	}

	[Fact]
	public void Its_box_on_the_surface_is_upright()
	{
		var e = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter));
		_rig.Frame();
		var layout = _rig.App.GetResource<UiLayoutContext>();
		Assert.True(layout.TryGetElementBounds(e.ID, out var bounds));
		Near(new(140, 60), new(bounds.X, bounds.Y));
		Near(new(20, 100), new(bounds.Width, bounds.Height));
		Assert.True(layout.TryGetElementBoundingBox(e.ID, out var box));
		Assert.Equal((100f, 20f), (box.Width, box.Height));
		Near(new(100, 110), layout.ToElement(e.ID, new(150, 60)));
		Assert.False(layout.TryGetElementBounds(12345, out _));
	}

	[Fact]
	public void The_position_in_an_element_is_that_of_its_own_axes()
	{
		var e = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter)).Set(new Interaction());
		_rig.Frame(new(150, 85));
		_rig.Frame(new(150, 85));
		Near(new(0.25f, 0.5f), e.Get<RelativeCursorPosition>().Normalized);
	}

	[Fact]
	public void A_slider_that_stands_upright_is_dragged_downwards()
	{
		var slider = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter)).Set(new Slider { TrackClick = SliderTrackClick.Snap }).Set(new SliderValue(0)).Set(new SliderRange(0, 100)).Set(new SelfUpdate()).Set(new Interaction());
		_rig.Frame();
		_rig.Frame(new(150, 110));
		_rig.Frame(new(150, 110), true);
		_rig.Frame(new(150, 110), true);
		var middle = slider.Get<SliderValue>().Value;
		Assert.InRange(middle, 45, 55);
		_rig.Frame(new(150, 130), true);
		_rig.Frame(new(150, 130), true);
		Assert.InRange(slider.Get<SliderValue>().Value, middle + 15, middle + 30);
	}

	[Fact]
	public void The_wheel_scrolls_a_box_where_it_is_shown()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddResource(new KeyboardInput());
		var mouse = new MouseInput();
		app.AddResource(mouse);
		app.AddPlugin(new UiPlugin { LogicalSize = new(400, 400) });
		app.AddPlugin(new UiWheelRoutingPlugin());
		var world = app.GetWorld();
		var box = world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(50), Height = Val.Px(50), Overflow = Overflow.Scroll })
			.Set(new ScrollPosition()).Set(UiTransform.FromXY(Val.Px(200), default));
		world.AddChild(box.ID, world.Entity().Set(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(500) }).Set(new BackgroundColor(UiColor.Red)).ID);
		app.Update();

		void Turn(float x)
		{
			mouse.SetSnapshot(new(x, 25), MouseButtons.None, -1);
			mouse.Update(0);
			app.Update();
		}
		Turn(25);
		Assert.Equal(0, box.Get<ScrollPosition>().OffsetY);
		Turn(225);
		Assert.True(box.Get<ScrollPosition>().OffsetY > 0);
	}

	/// The ring of a button that has the focus.
	[Fact]
	public void An_outline_goes_with_its_node()
	{
		var button = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter)).Set(new Button()).Set(new TabIndex(0));
		_rig.Press(KeyCode.Tab);
		Assert.Equal(button.ID, _rig.Focus.Entity);
		button.Set(new Outline { Color = UiColor.Red, Width = 2, Offset = 1 });
		_rig.Frame();
		var to = button.Get<ComputedNode>().Transform;
		var ring = Commands().Single(c => c.CommandType != RenderCommandType.Rectangle);
		Assert.Equal(to, ring.Transform);
		Assert.Equal((97, 97, 106, 26), (ring.BoundingBox.X, ring.BoundingBox.Y, ring.BoundingBox.Width, ring.BoundingBox.Height));
	}

	/// A tooltip is where what it is of is shown. In the same turned box as that, it goes by their own axes.
	[Fact]
	public void A_popover_is_beside_what_its_anchor_looks_like()
	{
		var anchor = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter)); // shown from (140, 60) to (160, 160)
		var popover = Spawn(0, 0, 30, 10).Set(new Popover { Anchor = anchor.ID, Side = PopoverSide.Bottom });
		var box = Spawn(300, 300, 200, 100).Set(UiTransform.FromRotation(0.7f));
		var (inner, beside) = (Spawn(0, 0, 100, 20, box), Spawn(0, 0, 30, 10, box).Set(new Popover { Side = PopoverSide.Bottom }));
		beside.Get<Popover>().Anchor = inner.ID;
		for (var i = 0; i < 4; i++)
			_rig.Frame();
		Assert.Equal(new(140, 160), popover.Get<ComputedNode>().Position);
		Assert.Equal(new(300, 320), beside.Get<ComputedNode>().Position);

		// Of one that is nowhere it stays, and the layout comes to rest.
		anchor.Set(UiTransform.FromRotation(float.NaN));
		_rig.Frame();
		_rig.Frame();
		var context = _rig.App.GetResource<UiLayoutContext>();
		var generation = context.LayoutGeneration;
		_rig.Frame();
		_rig.Frame();
		Assert.Equal((generation, new Vector2(140, 160)), (context.LayoutGeneration, popover.Get<ComputedNode>().Position));
	}

	[Fact]
	public void A_screen_reader_gets_the_box_that_is_shown()
	{
		_rig.App.AddPlugin(new UiAccessibilityPlugin());
		_rig.App.GetResource<AccessibilityRequested>().Value = true;
		var button = Spawn(100, 100, 100, 20).Set(UiTransform.FromRotation(Quarter)).Set(new Button());
		_rig.Frame();
		_rig.Frame();
		var read = Assert.Single(_rig.App.GetResource<AccessibilityTree>().Elements.ToArray(), e => e.Entity == button.ID);
		Near(new(140, 60), read.Position);
		Near(new(20, 100), read.Size);
	}

	[Fact]
	public void It_changes_nothing_when_it_is_the_identity()
	{
		var e = Spawn(100, 100, 100, 20).Set(UiTransform.Identity);
		_rig.Frame();
		Assert.All(Commands(), c => Assert.Null(c.Transform));
		Assert.Null(e.Get<ComputedNode>().Transform);
		Assert.Equal(new UiTransform(), UiTransform.Identity);
	}
}
