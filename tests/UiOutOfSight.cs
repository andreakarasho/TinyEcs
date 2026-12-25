using System;
using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// <summary>What the layout still has but the painter leaves out, as nothing of it can be seen, is not hit where it was last.</summary>
[Collection("Ui")]
public class UiOutOfSightTests
{
	private readonly WidgetRig _rig = new();

	private EntityView Spawn(UiNode node, EntityView? parent = null)
	{
		var e = _rig.World.Entity().Set(node).Set(new BackgroundColor(UiColor.White));
		if (parent is { } p)
			_rig.World.AddChild(p.ID, e.ID);
		return e;
	}

	private ulong Under(float x, float y)
	{
		ulong hit = 0;
		_rig.App.AddSystem((UiGesturePick pick) => { hit = pick.Compute(new(x, y)).Entity; }).InStage(Stage.Last).Build();
		_rig.Frame();
		return hit;
	}

	private (EntityView List, EntityView[] Rows) List()
	{
		var list = Spawn(WidgetRig.Box(0, 0, 200, 200) with { FlexDirection = FlexDirection.Column, Overflow = Overflow.Scroll });
		var rows = Enumerable.Range(0, 60).Select(_ => Spawn(UiNode.Default with { Width = Val.Px(200), Height = Val.Px(20) }, list)).ToArray();
		_rig.Frame();
		return (list, rows);
	}

	private void Scroll(EntityView list, float y)
	{
		_rig.App.GetResource<UiLayoutContext>().SetScrollPosition(list.ID, new(0, y));
		_rig.Frame();
		_rig.Frame();
	}

	[Fact]
	public void The_first_row_of_a_list_that_was_scrolled_away_and_back_is_hit()
	{
		var (list, rows) = List();
		Scroll(list, 500);
		Assert.Equal(rows[25].ID, Under(10, 10));
		Scroll(list, 0);
		Assert.Equal(rows[0].ID, Under(10, 10));
		Assert.Equal(rows[9].ID, Under(10, 190));
	}

	[Fact]
	public void A_box_that_left_the_surface_is_not_hit_where_it_was()
	{
		var box = Spawn(WidgetRig.Box(0, 0, 60, 30));
		Assert.Equal(box.ID, Under(10, 10));
		box.Set(WidgetRig.Box(-70, 0, 60, 30));
		Assert.Equal(0ul, Under(10, 10));
		box.Set(WidgetRig.Box(0, 0, 60, 30));
		Assert.Equal(box.ID, Under(10, 10));
		box.Set(new UiTransform { Translation = new(Val.Percent(-110), Val.Px(0)) });
		Assert.Equal(0ul, Under(10, 10));
		box.Unset<UiTransform>();
		Assert.Equal(box.ID, Under(10, 10));
	}

	/// Its box is the one of the layout, for whoever goes to it by keys.
	[Fact]
	public void A_row_that_was_scrolled_away_has_its_box_and_Tab_reaches_it()
	{
		var (list, rows) = List();
		rows[0].Set(new TabIndex(0));
		rows[2].Set(new TabIndex(0));
		_rig.Press(KeyCode.Tab);
		Assert.Equal(rows[0].ID, _rig.Focus.Entity);
		Scroll(list, 500);
		Assert.Equal(new Vector2(0, -460), rows[2].Get<ComputedNode>().Position);
		_rig.Press(KeyCode.Tab);
		Assert.Equal(rows[2].ID, _rig.Focus.Entity);
	}

	/// The clip has gone and its floating child with it: what is not clipped by it stays.
	[Fact]
	public void A_clip_that_left_the_surface_clips_the_hits_of_what_is_in_it()
	{
		var clip = Spawn(WidgetRig.Box(100, 100, 100, 100) with { Overflow = Overflow.Clip });
		var inside = Spawn(WidgetRig.Box(0, 0, 500, 50), clip).Set(new ClipToParent()).Set(new UiContainsByBounds());
		Assert.Equal(inside.ID, Under(150, 110));
		clip.Set(WidgetRig.Box(-200, 100, 100, 100) with { Overflow = Overflow.Clip });
		Assert.Equal(0ul, Under(150, 110));
		inside.Unset<ClipToParent>();
		Assert.Equal(inside.ID, Under(150, 110));
	}

	/// A pill in a box of 60 by 30, and one round corner.
	[Fact]
	public void What_is_beyond_a_rounded_corner_is_not_hit()
	{
		var behind = Spawn(WidgetRig.Box(0, 0, 300, 300));
		var pill = Spawn(WidgetRig.Box(100, 100, 60, 30)).Set(BorderRadius.All(500));
		var one = Spawn(WidgetRig.Box(100, 200, 60, 30)).Set(new BorderRadius { TopRight = 10 });
		Assert.Equal(behind.ID, Under(103, 103));
		Assert.Equal(behind.ID, Under(157, 127));
		Assert.Equal(pill.ID, Under(101, 115));
		Assert.Equal(pill.ID, Under(115, 101));
		Assert.Equal(pill.ID, Under(106, 106));
		Assert.Equal(one.ID, Under(101, 201));
		Assert.Equal(behind.ID, Under(158, 201));
		Assert.Equal(one.ID, Under(155, 205));
	}

	/// What a round box clips is cut off at its edges only, not at its corners: so the painter does it.
	[Fact]
	public void The_corners_of_a_clip_do_not_clip()
	{
		var clip = Spawn(WidgetRig.Box(100, 100, 60, 30) with { Overflow = Overflow.Clip }).Set(BorderRadius.All(15));
		var inside = Spawn(UiNode.Default with { Width = Val.Px(60), Height = Val.Px(30) }, clip);
		Assert.Equal(inside.ID, Under(101, 101));
	}

	/// A dialog that is closed by hiding it, in each way that there is.
	[Fact]
	public void A_modal_that_nobody_sees_lets_the_rest_be_used()
	{
		var behind = Spawn(WidgetRig.Box(0, 0, 50, 50));
		var modal = Spawn(WidgetRig.Box(100, 100, 50, 50)).Set<UiModal>();
		Assert.Equal(modal.ID, Under(10, 10));
		modal.Set(Visibility.Hidden);
		_rig.Frame();
		Assert.Equal(behind.ID, Under(10, 10));
		modal.Set(Visibility.Inherited);
		_rig.Frame();
		Assert.Equal(modal.ID, Under(10, 10));
		modal.Set(WidgetRig.Box(100, 100, 50, 50) with { Display = Display.None });
		_rig.Frame();
		Assert.Equal(behind.ID, Under(10, 10));
		modal.Set(WidgetRig.Box(100, 100, 50, 50)).Set(new UiTargetCamera(12345));
		_rig.Frame();
		Assert.Equal(behind.ID, Under(10, 10));
	}

	[Fact]
	public void A_window_in_a_turned_parent_follows_the_mouse()
	{
		var parent = Spawn(WidgetRig.Box(100, 100, 200, 200)).Set(UiTransform.FromRotation(MathF.PI / 2));
		var window = Spawn(WidgetRig.Box(50, 50, 40, 40), parent).Set<UiMovable>().Set(new GlobalZIndex(1));
		_rig.Frame();
		_rig.Frame();
		var from = Shown();
		_rig.Frame(from);
		_rig.Frame(from, down: true);
		_rig.Frame(from + new Vector2(30, 10), down: true);
		_rig.Frame(from + new Vector2(30, 10));
		_rig.Frame();
		Assert.True(Vector2.Distance(from + new Vector2(30, 10), Shown()) < 1, $"{from} to {Shown()}");

		// Its middle on the surface.
		Vector2 Shown()
		{
			var box = window.Get<ComputedNode>();
			return Vector2.Transform(box.Position + box.Size / 2, box.Transform!.Value);
		}
	}

	[Fact]
	public void A_clip_that_was_never_in_sight_clips_the_hits_of_what_is_in_it()
	{
		// It paints nothing, and is beyond the left edge from the start.
		var clip = _rig.World.Entity().Set(WidgetRig.Box(-200, 100, 100, 100) with { Overflow = Overflow.Clip });
		var inside = Spawn(WidgetRig.Box(0, 0, 500, 50), clip).Set(new ClipToParent()).Set(new UiContainsByBounds());
		Assert.Equal(0ul, Under(150, 110));
		inside.Unset<ClipToParent>();
		Assert.Equal(inside.ID, Under(150, 110));
	}

	/// Without anything painted: a control is hit all the same, in front of what is behind it.
	[Fact]
	public void A_control_that_paints_nothing_is_hit()
	{
		var behind = Spawn(WidgetRig.Box(0, 0, 100, 30));
		_rig.World.AddChild(behind.ID, _rig.World.Entity().Set(WidgetRig.Box(0, 0, 100, 30)).ID);
		Assert.Equal(behind.ID, Under(10, 10));
		Check<Button>(default);
		Check<Checkbox>(default);
		Check<RadioButton>(default);
		Check(new Slider());
		Check<ListItem>(default);
		Check<Tab>(default);
		Check<MenuButton>(default);
		Check<MenuItem>(default);
		Check(new UiHoverTint());
		Check<TextInput>(default);

		void Check<T>(T control) where T : struct
		{
			var other = _rig.World.Entity().Set(WidgetRig.Box(0, 0, 100, 30)).Set(control);
			_rig.World.AddChild(behind.ID, other.ID);
			_rig.Frame();
			Assert.True(other.ID == Under(10, 10), typeof(T).Name);
			other.Delete();
			_rig.Frame();
		}
	}

	[Fact]
	public void A_tint_that_is_transparent_on_hover_stays()
	{
		_rig.App.AddPlugin(new UiHoverTintPlugin());
		var node = Spawn(WidgetRig.Box(0, 0, 100, 30)).Set(Interaction.None).Set(new UiHoverTint { Normal = UiColor.White, Hover = default });
		_rig.Frame();
		_rig.Frame(new(10, 10));
		_rig.Frame();
		for (var i = 0; i < 6; i++)
		{
			_rig.Frame();
			Assert.Equal(Interaction.Hovered, node.Get<Interaction>());
			Assert.Equal(0, node.Get<BackgroundColor>().Value.A);
		}
	}

	/// Nothing of it can be drawn, so there is nothing to hit, and the layout comes to rest.
	[Fact]
	public void A_transform_that_is_no_number_shows_nothing()
	{
		var behind = Spawn(WidgetRig.Box(0, 0, 50, 50));
		var broken = Spawn(WidgetRig.Box(0, 0, 50, 50) with { Overflow = Overflow.Clip });
		var child = Spawn(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(50) }, broken);
		Assert.Equal(child.ID, Under(10, 10));
		foreach (var transform in new[] { UiTransform.FromRotation(float.NaN), UiTransform.FromXY(Val.Px(float.NaN), default), UiTransform.FromScale(new(float.NaN, 1)) })
		{
			broken.Set(transform);
			_rig.Frame();
			_rig.Frame();
			Assert.Equal(behind.ID, Under(10, 10));
			var context = _rig.App.GetResource<UiLayoutContext>();
			var generation = context.LayoutGeneration;
			for (var i = 0; i < 3; i++)
				_rig.Frame();
			Assert.Equal(generation, context.LayoutGeneration);
		}
		broken.Set(new UiTransform());
		Assert.Equal(child.ID, Under(10, 10));
	}

	[Fact]
	public void A_list_at_rest_does_not_lay_out_again_for_what_is_out_of_sight()
	{
		var (list, _) = List();
		Scroll(list, 500);
		var context = _rig.App.GetResource<UiLayoutContext>();
		_rig.Frame();
		var generation = context.LayoutGeneration;
		for (var i = 0; i < 5; i++)
			_rig.Frame();
		Assert.Equal(generation, context.LayoutGeneration);
	}
}
