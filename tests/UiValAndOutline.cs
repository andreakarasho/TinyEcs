using System.Linq;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// <summary>Lengths in parts of the surface, and what a node shows outside of its box.</summary>
[Collection("Ui")]
public class UiValAndOutlineTests
{
	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new UiPlugin { LogicalSize = new Vector2(400, 200) });

	private EntityView Spawn(UiNode node) => _app.GetWorld().Entity().Set(node).Set(new BackgroundColor(UiColor.White));

	private (float, float, float, float) Box(EntityView e)
	{
		var c = e.Get<ComputedNode>();
		return (c.Position.X, c.Position.Y, c.Size.X, c.Size.Y);
	}

	[Fact]
	public void Viewport_lengths_are_parts_of_the_surface()
	{
		var e = Spawn(new() { PositionType = PositionType.Absolute, Left = Val.Vw(10), Top = Val.Vh(10), Width = Val.VMin(50), Height = Val.VMax(25) });
		var child = Spawn(new() { Width = Val.Percent(50), Height = Val.Vh(1), Margin = new UiRect(Val.Vw(1), default, default, default) });
		_app.GetWorld().AddChild(e.ID, child.ID);
		_app.Update();
		Assert.Equal((40, 20, 100, 100), Box(e));
		Assert.Equal((44, 20, 48, 2), Box(child)); // half of what the margin leaves

		// Another window, and another scale: the layout's space is the surface times it.
		_app.GetResource<UiSurface>().LogicalSize = new(200, 400);
		_app.GetResource<UiScale>().Value = 2;
		_app.Update();
		Assert.Equal((40, 80, 200, 200), Box(e));
	}

	[Theory]
	[InlineData(1, 1), InlineData(2, 1), InlineData(1, 2)]
	public void A_viewport_length_is_the_same_as_its_pixels(float scale, int axis)
	{
		_app.GetResource<UiScale>().Value = scale;
		UiNode Of(Val v) => new()
		{
			FlexDirection = axis == 1 ? FlexDirection.Column : FlexDirection.Row, Width = v, MinHeight = v, MaxWidth = v, Padding = new(v, v, v, v), Border = new(v, v, v, v), BorderInLayout = true, Gap = v,
		};
		var (a, b) = (Spawn(Of(Val.Vw(5))), Spawn(Of(Val.Px(20))));
		foreach (var e in new[] { a, b })
		{
			for (var i = 0; i < 2; i++)
				_app.GetWorld().AddChild(e.ID, Spawn(new() { Width = Val.Px(7), Height = Val.Px(9) }).ID);
		}
		_app.Update();
		Assert.Equal(a.Get<ComputedNode>().Size, b.Get<ComputedNode>().Size);
		Assert.NotEqual(default, a.Get<ComputedNode>().Size);
	}

	private RenderCommand[] Commands()
	{
		_app.Update();
		return _app.GetResource<UiRenderCommands>().Span.ToArray();
	}

	/// What is around a box is painted also where the box itself is just out of sight, of the surface or of what clips it.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void What_is_around_a_box_out_of_sight_is_painted_where_it_reaches_into_it(bool isClipped)
	{
		var place = UiNode.Default with { Width = Val.Px(100), Height = Val.Px(30), PositionType = PositionType.Absolute, Left = Val.Px(-105) };
		var e = Spawn(place);
		if (isClipped)
		{
			var clip = Spawn(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(50), Overflow = Overflow.Clip });
			e.Get<UiNode>().PositionType = PositionType.Relative;
			e.Get<UiNode>().Margin = new(Val.Px(-105), default, default, default);
			_app.GetWorld().AddChild(clip.ID, e.ID);
		}
		bool Has(RenderCommandType type) => Commands().Any(c => c.CommandType == type);
		Assert.False(Has(RenderCommandType.Outline));
		e.Set(new Outline { Color = UiColor.Blue, Width = 2, Offset = 4 });
		Assert.True(Has(RenderCommandType.Outline));
		e.Set(new Outline { Color = UiColor.Blue, Width = 2, Offset = 2 });
		Assert.False(Has(RenderCommandType.Outline));
		e.Set(new BoxShadow { Color = UiColor.Blue, OffsetX = 3, BlurRadius = 5 });
		Assert.True(Has(RenderCommandType.Shadow));
	}

	[Fact]
	public void An_outline_is_around_the_box_after_the_border_and_outside_of_the_clip()
	{
		var e = Spawn(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(30), Overflow = Overflow.Clip, Border = UiRect.All(1) })
			.Set(new BorderColor(UiColor.Red)).Set(new BorderRadius { TopLeft = 5 });
		Assert.DoesNotContain(Commands(), c => c.CommandType == RenderCommandType.Outline);

		e.Set(new Outline { Color = UiColor.Blue, Width = 2, Offset = 3 });
		var commands = Commands();
		Assert.Equal([RenderCommandType.Rectangle, RenderCommandType.ScissorStart, RenderCommandType.ScissorEnd, RenderCommandType.Border, RenderCommandType.Outline], commands.Select(c => c.CommandType));
		var outline = commands[^1];
		Assert.Equal((-5f, -5f, 60f, 40f), (outline.BoundingBox.X, outline.BoundingBox.Y, outline.BoundingBox.Width, outline.BoundingBox.Height));
		Assert.Equal((UiColor.Blue, 2, 2), (outline.Border.Color, outline.Border.Width.Left, outline.Border.Width.Bottom));
		Assert.Equal((10f, 0f), (outline.Border.CornerRadius.TopLeft, outline.Border.CornerRadius.TopRight));
		Assert.Equal((0, 0, 50, 30), Box(e));

		e.Set(new Outline { Color = UiColor.Blue });
		Assert.DoesNotContain(Commands(), c => c.CommandType == RenderCommandType.Outline);
		e.Set(new Outline { Color = UiColor.Blue, Width = 1 });
		Assert.Contains(Commands(), c => c.CommandType == RenderCommandType.Outline);
		e.Unset<Outline>();
		Assert.DoesNotContain(Commands(), c => c.CommandType == RenderCommandType.Outline);
	}

	[Fact]
	public void A_conic_gradient_turns_clockwise_from_its_start()
	{
		var g = new Gradient { Conic = true, Center = new(0.5f, 0.5f), Stops = [(0, new(0, 0, 0)), (1, new(200, 0, 0))] };
		float At(float x, float y) => g.ColorAt(x, y, 100, 100).R;
		Assert.Equal((25, 75, 125, 175), (At(60, 40), At(60, 60), At(40, 60), At(40, 40)));
		g.Degrees = 90;
		Assert.Equal((175, 25, 75, 125), (At(60, 40), At(60, 60), At(40, 60), At(40, 40)));
		g.Degrees = -630;
		Assert.Equal(175, At(60, 40), 0.01f);
	}
}
