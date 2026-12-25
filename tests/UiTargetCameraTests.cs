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

/// <summary>Roots with a <see cref="UiTargetCamera"/> have a surface of their own: its size, its places, and its pointer.</summary>
[Collection("Ui")]
public class UiTargetCameraTests
{
	private const ulong Camera = 900, Other = 901;

	private readonly WidgetRig _rig = new();
	private UiSurface Surface => _rig.App.GetResource<UiSurface>();
	private UiLayoutContext Layout => _rig.App.GetResource<UiLayoutContext>();

	public UiTargetCameraTests()
	{
		_rig.App.AddPlugin(new UiSurfaceBoundsPlugin());
		Surface.Cameras.Add(new(Camera, new(400, 300)));
	}

	private EntityView Spawn(UiNode node, ulong camera = 0, EntityView? parent = null)
	{
		var e = _rig.World.Entity().Set(node).Set(new BackgroundColor(UiColor.White));
		if (camera != 0)
			e.Set(new UiTargetCamera(camera));
		if (parent is { } p)
			_rig.World.AddChild(p.ID, e.ID);
		return e;
	}

	private static UiNode At(Val x, Val y, Val width, Val height)
		=> UiNode.Default with { PositionType = PositionType.Absolute, Left = x, Top = y, Width = width, Height = height };

	private static (float, float, float, float) Box(EntityView e)
	{
		var c = e.Get<ComputedNode>();
		return (c.Position.X, c.Position.Y, c.Size.X, c.Size.Y);
	}

	[Fact]
	public void A_root_is_laid_out_in_the_size_of_its_camera()
	{
		var here = Spawn(UiNode.Default with { Width = Val.Percent(50), Height = Val.Vh(10) });
		var there = Spawn(UiNode.Default with { Width = Val.Percent(50), Height = Val.Vh(10) }, Camera);
		var child = Spawn(At(Val.Vw(10), Val.Px(5), Val.Percent(50), Val.VMin(10)), 0, there);
		var corner = Spawn(UiNode.Default with { PositionType = PositionType.Absolute, Right = Val.Px(0), Bottom = Val.Px(0), Width = Val.Px(20), Height = Val.Px(10) }, Camera);
		_rig.Frame();
		var size = Surface.LogicalSize;
		Assert.Equal((0, 0, size.X / 2, size.Y / 10), Box(here));
		// Beside no root of the other surface: it begins at the left edge of its own.
		Assert.Equal((0, 0, 200, 30), Box(there));
		Assert.Equal((40, 5, 100, 30), Box(child));
		Assert.Equal((380, 290, 20, 10), Box(corner));
		Assert.Equal((0ul, Camera, Camera), (here.Get<ComputedNode>().Camera, there.Get<ComputedNode>().Camera, child.Get<ComputedNode>().Camera));
		Assert.Equal([0ul, Camera, Camera, Camera], _rig.App.GetResource<UiRenderCommands>().Span.ToArray().Select(c => c.Camera).Order());

		// Another size, and back to the surface of all.
		Surface.Cameras[0] = new(Camera, new(800, 100));
		_rig.Frame();
		Assert.Equal((0, 0, 400, 10), Box(there));
		there.Unset<UiTargetCamera>();
		_rig.Frame();
		Assert.Equal((size.X / 2, 0, size.X / 2, size.Y / 10), Box(there));
		Assert.Equal(0ul, child.Get<ComputedNode>().Camera);
	}

	[Fact]
	public void Without_its_camera_it_is_not_there()
	{
		var e = Spawn(At(Val.Px(10), Val.Px(10), Val.Px(50), Val.Px(50)), Camera);
		_rig.Frame();
		Assert.True(Layout.TryGetElementBoundingBox(e.ID, out _));
		Surface.Cameras.Clear();
		_rig.Frame();
		Assert.False(Layout.TryGetElementBoundingBox(e.ID, out _));
		Assert.Empty(_rig.App.GetResource<UiRenderCommands>().Span.ToArray());
		Surface.Cameras.Add(new(Camera, new(400, 300)));
		_rig.Frame();
		Assert.Equal((10, 10, 50, 50), Box(e));
	}

	[Fact]
	public void The_pointer_finds_what_is_on_the_surface_that_it_is_on()
	{
		var here = Spawn(At(Val.Px(0), Val.Px(0), Val.Px(100), Val.Px(100)));
		var there = Spawn(At(Val.Px(50), Val.Px(0), Val.Px(100), Val.Px(100)), Camera);
		foreach (var e in new[] { here, there })
			e.Set(new Interaction());
		_rig.Frame();
		var pointer = _rig.App.GetResource<UiPointer>();

		ulong Hovered(float x, ulong camera)
		{
			(pointer.Position, Layout.PointerCamera) = (new(x, 20), camera);
			_rig.App.Update();
			return Layout.HoveredEntity;
		}
		Assert.Equal(here.ID, Hovered(60, 0));
		Assert.Equal(there.ID, Hovered(60, Camera));
		Assert.Equal(0ul, Hovered(20, Camera));
		Assert.Equal(0ul, Hovered(60, Other));
	}

	[Fact]
	public void The_wheel_scrolls_on_the_surface_that_it_is_on()
	{
		EntityView List(ulong camera)
		{
			var list = Spawn(At(Val.Px(0), Val.Px(0), Val.Px(100), Val.Px(100)) with { Overflow = Overflow.Scroll }, camera).Set(new ScrollPosition());
			Spawn(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(500) }, 0, list);
			return list;
		}
		var (here, there) = (List(0), List(Camera));
		_rig.Frame();
		_rig.Frame();
		(_rig.App.GetResource<UiPointer>().Position, Layout.PointerCamera, Layout.ScrollDelta) = (new(20, 20), Camera, new(0, -1));
		_rig.App.Update();
		Layout.ScrollDelta = default;
		Assert.Equal(0, here.Get<ScrollPosition>().OffsetY);
		Assert.True(there.Get<ScrollPosition>().OffsetY > 0);
	}

	[Fact]
	public void A_popover_stays_on_the_surface_of_its_anchor()
	{
		var anchor = Spawn(At(Val.Px(350), Val.Px(250), Val.Px(40), Val.Px(40)), Camera);
		var popover = Spawn(At(default, default, Val.Px(100), Val.Px(60)), Camera).Set(new Popover { Anchor = anchor.ID, Side = PopoverSide.Bottom });
		_rig.Frame();
		_rig.Frame();
		_rig.Frame();
		var (x, y, w, h) = Box(popover);
		Assert.InRange(x + w, 0, 400);
		Assert.InRange(y + h, 0, 250); // above it, as there is no room below
	}

	[Fact]
	public void A_window_that_a_camera_leaves_no_room_for_comes_back_into_view()
	{
		var window = Spawn(At(Val.Px(300), Val.Px(200), Val.Px(80), Val.Px(80)), Camera).Set(new UiMovable());
		
		_rig.Frame();
		Assert.Equal((300, 200, 80, 80), Box(window));
		Surface.Cameras[0] = new(Camera, new(200, 150));
		_rig.Frame();
		_rig.Frame();
		Assert.Equal((120, 70, 80, 80), Box(window));
	}

	/// The place in a window of what the mouse says is on the surface of a camera that shows a part of the window.
	[Fact]
	public void Gestures_go_by_where_the_surface_begins()
	{
		var window = Spawn(At(Val.Px(20), Val.Px(20), Val.Px(80), Val.Px(80)), Camera).Set(new UiMovable()).Set(new GlobalZIndex(1));
		
		_rig.Frame();
		(Layout.PointerCamera, Layout.MouseOrigin) = (Camera, new(500, 0));
		var mouse = _rig.App.GetResource<MouseInput>();
		var time = 0f;
		void Step(float x, float y, MouseButtons down)
		{
			mouse.SetSnapshot(new(x, y), down);
			mouse.Update(time += 16);
			_rig.App.Update();
		}
		Step(530, 30, MouseButtons.None);
		Step(530, 30, MouseButtons.Left);
		Step(560, 50, MouseButtons.Left);
		Step(560, 50, MouseButtons.Left);
		Assert.Equal((50, 40, 80, 80), Box(window));
	}
}
