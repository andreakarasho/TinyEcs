using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Widgets;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

[Collection("Ui")]
public class UiNavigationTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<(ulong Entity, KeyCode Key)> _keys = [];
	private readonly List<ulong> _clicks = [];
	private int _pad = -1;
	private float _ms;

	public UiNavigationTests()
	{
		_app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		_app.AddPlugin(new UiWidgetsPlugin());
		_app.AddPlugin(new DirectionalNavigationPlugin());
		_app.AddObserver<On<FocusedKey>>(trigger => _keys.Add((trigger.EntityId, trigger.Event.Key)));
		_app.AddObserver<On<UiClick>>(trigger => _clicks.Add(trigger.EntityId));
	}

	private World World => _app.GetWorld();
	private ulong Focus { get => _app.GetResource<InputFocus>().Entity; set => _app.GetResource<InputFocus>().Entity = value; }
	private KeyboardInput Keyboard => _app.GetResource<KeyboardInput>();
	private GamepadInput Pads => _app.GetResource<GamepadInput>();

	private EntityView Box(float left, float top, float width = 50, float height = 20, EntityView? parent = null, bool tab = true)
	{
		var box = World.Entity().Set(new UiNode { PositionType = PositionType.Absolute, Left = Val.Px(left), Top = Val.Px(top), Width = Val.Px(width), Height = Val.Px(height) })
			.Set(new BackgroundColor(new(1, 1, 1, 1)));
		if (tab)
			box.Set(new TabIndex(0));
		parent?.AddChild(box.ID);
		return box;
	}

	private void Frame(float ms = 16, params KeyCode[] keys)
	{
		_ms += ms;
		(_app.GetResource<Time>().Total, _app.GetResource<Time>().Frame) = (_ms, ms / 1000);
		Keyboard.SetSnapshot(keys);
		Keyboard.Update(_ms);
		Pads.Update(_ms);
		_app.Update();
	}

	private ulong Press(KeyCode key)
	{
		Frame(16, key);
		Frame();
		return Focus;
	}

	private ulong Press(GamepadButton button)
	{
		if (_pad < 0)
		{
			_pad = Pads.Connect("Pad");
			Frame();
		}
		Pads.Set(_pad, button, 1);
		Frame();
		Pads.Set(_pad, button, 0);
		Frame();
		return Focus;
	}

	[Fact]
	public void ArrowsGoToWhatLiesThere()
	{
		var middle = Box(200, 200).ID;
		var (up, down, left, right) = (Box(200, 100).ID, Box(200, 300).ID, Box(100, 200).ID, Box(300, 200).ID);
		Focus = middle;
		Frame();
		foreach (var (there, back, to) in new[] { (KeyCode.Up, KeyCode.Down, up), (KeyCode.Down, KeyCode.Up, down), (KeyCode.Left, KeyCode.Right, left), (KeyCode.Right, KeyCode.Left, right) })
		{
			Assert.Equal(to, Press(there));
			Assert.Equal(to, Press(there)); // nothing beyond it, and it does not start over
			Assert.Equal(middle, Press(back));
		}
		foreach (var (there, back, to) in new[] { (GamepadButton.DPadUp, GamepadButton.DPadDown, up), (GamepadButton.DPadRight, GamepadButton.DPadLeft, right) })
		{
			Assert.Equal(to, Press(there));
			Assert.Equal(middle, Press(back));
		}
	}

	[Fact]
	public void WithoutAFocusNothingMovesAndTheGameKeepsTheKeys()
	{
		Box(0, 0);
		var heard = false;
		_app.AddSystem((Res<KeyboardInput> keyboard) => heard |= keyboard.Value.IsPressedOnce(KeyCode.Right)).InStage(Stage.Update).Build();
		Frame();
		Assert.Equal((0ul, true), (Press(KeyCode.Right), heard));
		heard = false;
		Focus = Box(0, 50).ID;
		Frame();
		Press(KeyCode.Right);
		Assert.False(heard);
	}

	[Fact]
	public void WhatIsStraightGoesBeforeWhatIsNearerButAside()
	{
		var from = Box(0, 200).ID;
		var straight = Box(200, 200).ID;
		var aside = Box(100, 330).ID;
		var config = _app.GetResource<AutoNavigationConfig>();
		Focus = from;
		Frame();
		Assert.Equal(straight, Press(KeyCode.Right));
		config.PreferAligned = false;
		Focus = from;
		Assert.Equal(aside, Press(KeyCode.Right));
		config.MinAlignmentFactor = 0.5f;
		Focus = from;
		Assert.Equal(straight, Press(KeyCode.Right));
		config.MaxSearchDistance = 149;
		Focus = from;
		Assert.Equal(from, Press(KeyCode.Right));
		config.MaxSearchDistance = 150;
		Assert.Equal(straight, Press(KeyCode.Right));
	}

	[Fact]
	public void WhatCannotHaveTheFocusIsPassedOver()
	{
		var from = Box(0, 0).ID;
		Box(100, 0, tab: false);
		Box(200, 0).Set(new InteractionDisabled());
		World.Get<UiNode>(Box(300, 0).ID).Display = Display.None;
		Box(400, 0).Set(new TabIndex(-1));
		Box(450, 0, 0, 0);
		var marked = Box(500, 0, tab: false).Set(new AutoDirectionalNavigation()).ID;
		// Neither what holds it nor what it holds.
		var around = Box(600, 0, 150, 100);
		var inside = Box(50, 0, parent: around).ID;
		Focus = from;
		Frame();
		Assert.Equal(marked, Press(KeyCode.Right));
		Assert.Contains(Press(KeyCode.Right), new[] { around.ID, inside });
		Focus = inside;
		Assert.Equal(marked, Press(KeyCode.Left));
	}

	[Fact]
	public void AModalKeepsItInside()
	{
		Box(300, 0);
		var dialog = Box(0, 0, 200, 100, tab: false).Set(new UiModal());
		var (a, b) = (Box(0, 0, parent: dialog).ID, Box(100, 0, parent: dialog).ID);
		Focus = a;
		Frame();
		Assert.Equal(b, Press(KeyCode.Right));
		Assert.Equal(b, Press(KeyCode.Right));

		dialog.Unset<UiModal>();
		dialog.Set(new TabGroup { Modal = true });
		Assert.Equal(b, Press(KeyCode.Right));
		dialog.Set(new TabGroup());
		Assert.NotEqual(b, Press(KeyCode.Right));
	}

	[Fact]
	public void WaysOfYourOwnGoFirst()
	{
		var (a, b, c) = (Box(0, 0).ID, Box(100, 0).ID, Box(200, 0).ID);
		var map = _app.GetResource<DirectionalNavigationMap>();
		map.AddLoopingEdges([a, c, b], CompassOctant.East);
		Focus = a;
		Frame();
		Assert.Equal(c, Press(KeyCode.Right));
		Assert.Equal(b, Press(KeyCode.Right));
		Assert.Equal(a, Press(KeyCode.Right));
		Assert.Equal(b, Press(KeyCode.Left));
		map.BlockEdge(b, CompassOctant.West);
		Assert.Equal(b, Press(KeyCode.Left));
		Assert.True(map.TryGetNeighbor(b, CompassOctant.West, out var none) && none == 0);
		map.Remove(c);
		Assert.False(map.TryGetNeighbor(a, CompassOctant.East, out _));
		Focus = a;
		Assert.Equal(b, Press(KeyCode.Right)); // by place again
		map.Clear();
		Assert.Equal(a, Press(KeyCode.Left));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void HeldItGoesOn(bool stick)
	{
		var ids = Enumerable.Range(0, 8).Select(i => Box(i * 100, 0).ID).ToArray();
		Focus = ids[0];
		_pad = Pads.Connect("Pad");
		Frame();
		if (stick)
			Pads.Set(_pad, GamepadAxis.LeftStickX, 0.8f);
		KeyCode[] held = stick ? [] : [KeyCode.Right];
		Frame(16, held);
		Assert.Equal(ids[1], Focus);
		Frame(390, held);
		Assert.Equal(ids[1], Focus);
		Frame(10, held);
		Assert.Equal(ids[2], Focus);
		// A stick that trembles at the edge is still held.
		if (stick)
			Pads.Set(_pad, GamepadAxis.LeftStickX, 0.5f);
		Frame(90, held);
		Assert.Equal(ids[2], Focus);
		Frame(10, held);
		Assert.Equal(ids[3], Focus);
		if (stick)
			Pads.Set(_pad, GamepadAxis.LeftStickX, 0.3f);
		Frame(500);
		Assert.Equal(ids[3], Focus);
		if (stick)
			Pads.Set(_pad, GamepadAxis.LeftStickX, 0.5f);
		Frame(16);
		Assert.Equal(ids[3], Focus);
	}

	[Fact]
	public void AStickNearADiagonalKeepsItsWay()
	{
		var ids = Enumerable.Range(0, 9).Select(i => Box(i % 3 * 100, i / 3 * 100).ID).ToArray();
		Focus = ids[0];
		_pad = Pads.Connect("Pad");
		Frame();
		void Stick(float x, float y)
		{
			Pads.Set(_pad, GamepadAxis.LeftStickX, x);
			Pads.Set(_pad, GamepadAxis.LeftStickY, y);
			Frame();
		}
		for (var i = 0; i < 20; i++)
			Stick(i % 2 == 0 ? 0.72f : 0.69f, i % 2 == 0 ? -0.69f : -0.72f);
		Assert.Equal(ids[1], Focus);
		// Rolled on it goes the other way, but only once it is far out.
		Stick(0.45f, -0.55f);
		Assert.Equal(ids[1], Focus);
		Stick(0.5f, -0.85f);
		Assert.Equal(ids[4], Focus);
		Stick(0.72f, -0.69f);
		Assert.Equal(ids[4], Focus);
		Stick(-0.9f, 0);
		Assert.Equal(ids[3], Focus);
	}

	[Fact]
	public void APadThatRestsAsideDoesNotDisturbTheOther()
	{
		var ids = Enumerable.Range(0, 9).Select(i => Box(i % 3 * 100, i / 3 * 100).ID).ToArray();
		Focus = ids[0];
		(_pad, var other) = (Pads.Connect("Pad"), Pads.Connect("Other"));
		Frame();
		foreach (var (rests, used) in new[] { (_pad, other), (other, _pad) })
		{
			Focus = ids[0];
			Pads.Set(rests, GamepadAxis.LeftStickY, -0.45f);
			Pads.Set(used, GamepadAxis.LeftStickX, 0.9f);
			for (var i = 0; i < 10; i++)
				Frame();
			Assert.Equal(ids[1], Focus);
			// Held on, it repeats.
			Frame(400);
			Frame();
			Assert.Equal(ids[2], Focus);
			Pads.Set(used, GamepadAxis.LeftStickX, 0);
			Frame();
			Frame(500);
			Assert.Equal(ids[2], Focus);
			Pads.Set(rests, GamepadAxis.LeftStickY, 0);
			Frame();
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFocusThatNobodySeesIsNone(bool isBehindAModal)
	{
		var menu = Box(0, 0, 300, 200, tab: false);
		var button = Box(0, 0, parent: menu).Set(new Button()).ID;
		Box(100, 0);
		var (activated, heard) = (0, new List<KeyCode>());
		_app.AddObserver<On<Activate>>(_ => activated++);
		_app.AddSystem((Res<KeyboardInput> keyboard) =>
		{
			foreach (var key in new[] { KeyCode.Right, KeyCode.Enter })
				if (keyboard.Value.IsPressedOnce(key))
					heard.Add(key);
		}).InStage(Stage.Update).Build();
		Focus = button;
		Frame();
		Press(KeyCode.Enter);
		Press(GamepadButton.South);
		Assert.Equal(2, activated);
		Assert.Empty(heard);

		var dialog = isBehindAModal ? Box(400, 0, tab: false).Set(new UiModal()).ID : 0;
		if (!isBehindAModal)
			World.Get<UiNode>(menu.ID).Display = Display.None;
		_keys.Clear();
		_clicks.Clear();
		Press(KeyCode.Enter);
		Assert.Equal(button, Press(KeyCode.Right));
		Press(GamepadButton.South);
		Assert.Equal(button, Press(GamepadButton.DPadRight));
		Assert.Equal([KeyCode.Enter, KeyCode.Right], heard);
		Assert.Equal(2, activated);
		Assert.True(_keys.Count == 0 && _clicks.Count == 0);

		if (isBehindAModal)
			World.Delete(dialog);
		else
			World.Get<UiNode>(menu.ID).Display = Display.Flex;
		Press(KeyCode.Enter);
		Assert.Equal(3, activated);
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(true, true)]
	[InlineData(false, false)]
	public void APadChoosesInAGroupThatHasTheFocus(bool isRadio, bool isColumn)
	{
		var group = Box(0, 0, 100, 100).Set(new SelfUpdate());
		World.Get<UiNode>(group.ID).FlexDirection = isColumn ? FlexDirection.Column : FlexDirection.Row;
		_ = isRadio ? group.Set(new RadioGroup()) : group.Set(new TabList());
		var items = Enumerable.Range(0, 3).Select(i =>
		{
			var item = World.Entity().Set(new UiNode { Width = Val.Px(30), Height = Val.Px(20) });
			_ = isRadio ? item.Set(new RadioButton()) : item.Set(new Tab());
			group.AddChild(item.ID);
			return item.ID;
		}).ToArray();
		var (below, beside) = (Box(0, 200).ID, Box(200, 0).ID);
		bool IsChosen(int i) => isRadio ? World.Has<Checked>(items[i]) : World.Has<Selected>(items[i]);
		Focus = group.ID;
		Frame();
		var (next, back, away) = isColumn ? (GamepadButton.DPadDown, GamepadButton.DPadUp, GamepadButton.DPadRight) : (GamepadButton.DPadRight, GamepadButton.DPadLeft, GamepadButton.DPadDown);
		Assert.Equal((group.ID, true), (Press(next), IsChosen(0)));
		Assert.Equal((group.ID, true), (Press(next), IsChosen(1)));
		Assert.Equal((group.ID, true), (Press(back), IsChosen(0)));
		Assert.Equal(isColumn ? beside : below, Press(away));
	}

	[Fact]
	public void AWayOfYourOwnToWhatIsNotThereIsNone()
	{
		var (a, b, c) = (Box(0, 0).ID, Box(100, 0), Box(200, 0).ID);
		var map = _app.GetResource<DirectionalNavigationMap>();
		map.AddEdge(a, b.ID, CompassOctant.East);
		Focus = a;
		Frame();
		Assert.Equal(b.ID, Press(KeyCode.Right));
		foreach (var takeAway in new Action[]
		{
			() => b.Set(new InteractionDisabled()),
			() => { b.Unset<InteractionDisabled>(); World.Get<UiNode>(b.ID).Display = Display.None; },
			() => b.Delete(),
		})
		{
			takeAway();
			Focus = a;
			Frame();
			Assert.Equal(c, Press(KeyCode.Right)); // by place
		}
	}

	[Fact]
	public void SouthClicksAndEastIsForTheGame()
	{
		var button = Box(0, 0).Set(new Button()).ID;
		var activated = 0;
		_app.AddObserver<On<Activate>>(_ => activated++);
		Focus = button;
		Frame();
		Press(GamepadButton.South);
		Assert.Equal((1, button), (activated, Assert.Single(_clicks)));
		Press(GamepadButton.East);
		Assert.Empty(_keys);
		World.Set(button, new InteractionDisabled());
		Press(GamepadButton.South);
		Assert.Single(_clicks);
		Focus = 0;
		Press(GamepadButton.South);
		Assert.Single(_clicks);
	}

	[Fact]
	public void APadMovesASliderAlongItsAxis()
	{
		var slider = Box(0, 0, 100).Set(new Slider()).Set(new SliderValue(5)).Set(new SliderRange(0, 10)).Set(new SelfUpdate()).ID;
		var (below, beside) = (Box(0, 100).ID, Box(200, 0).ID);
		Focus = slider;
		Frame();
		Assert.Equal(slider, Press(GamepadButton.DPadRight));
		Assert.Equal(6, World.Get<SliderValue>(slider).Value);
		Assert.Equal(slider, Press(KeyCode.Right));
		Assert.Equal(7, World.Get<SliderValue>(slider).Value);
		Assert.Equal(below, Press(GamepadButton.DPadDown));
		Assert.NotEqual(beside, Focus);
	}

	[Fact]
	public void APadWalksAListAndAMenuAndEastClosesIt()
	{
		var list = Box(0, 0, 100, 100).Set(new ListBox()).ID;
		var opener = Box(200, 0).ID;
		var menu = Box(200, 200, 100, 60, tab: false).Set(new MenuPopup());
		var (one, two) = (Box(0, 0, parent: menu).Set(new MenuItem()).ID, Box(0, 30, parent: menu).Set(new MenuItem()).ID);
		Focus = list;
		Frame();
		Press(GamepadButton.DPadDown);
		Assert.Equal((list, KeyCode.Down), Assert.Single(_keys));
		Assert.Equal(opener, Press(GamepadButton.DPadRight));
		_keys.Clear();
		Focus = one;
		Assert.Equal(two, Press(GamepadButton.DPadDown));
		Press(GamepadButton.East);
		Assert.Equal((two, KeyCode.Escape), _keys.Last(key => key.Key == KeyCode.Escape && key.Entity == two));
	}

	[Fact]
	public void AScrollBoxBringsIntoViewWhereItGoes()
	{
		var from = Box(0, 0).ID;
		var list = World.Entity().Set(new UiNode
		{
			PositionType = PositionType.Absolute, Left = Val.Px(100), Top = Val.Px(0), Width = Val.Px(100), Height = Val.Px(50),
			Overflow = Overflow.Scroll, FlexDirection = FlexDirection.Column,
		}).Set(new ScrollPosition()).Set(new BackgroundColor(new(1, 1, 1, 1)));
		var rows = Enumerable.Range(0, 5).Select(_ =>
		{
			var row = World.Entity().Set(new UiNode { Width = Val.Px(100), Height = Val.Px(20), FlexShrink = 0 }).Set(new TabIndex(0)).ID;
			list.AddChild(row);
			return row;
		}).ToArray();
		var below = Box(100, 80).ID;
		Frame();
		Focus = rows[0];
		Frame();
		Assert.Equal((rows[1], 0), (Press(KeyCode.Down), World.Get<ScrollPosition>(list.ID).OffsetY));
		Assert.Equal((rows[2], 10), (Press(KeyCode.Down), World.Get<ScrollPosition>(list.ID).OffsetY));
		Assert.Equal((rows[3], 30), (Press(KeyCode.Down), World.Get<ScrollPosition>(list.ID).OffsetY));
		// From outside what is scrolled away is not to be found, even where nothing else lies.
		Focus = below;
		Assert.Equal(rows[3], Press(KeyCode.Up));
		Assert.Equal(rows[2], Press(KeyCode.Up));
		Assert.Equal((rows[1], 20), (Press(KeyCode.Up), World.Get<ScrollPosition>(list.ID).OffsetY));
		Assert.Equal(from, Press(KeyCode.Left));
	}

	[Fact]
	public void WhetherToShowTheFocus()
	{
		var visible = _app.GetResource<InputFocusVisible>();
		ulong press = 0;
		_app.AddSystem((Commands commands) =>
		{
			if (press != 0)
				commands.Entity(press).EmitTrigger(new UiPointerDown(), propagate: true);
			press = 0;
		}).InStage(Stage.Update).Build();
		var a = Box(0, 0).Set(new Interaction()).Set(new Focusable()).ID;
		var b = Box(100, 0).ID;
		Focus = a;
		Frame();
		Assert.False(visible.Value);
		Press(KeyCode.Right);
		Assert.True(visible.Value);
		press = a;
		Frame();
		Assert.Equal((a, false), (Focus, visible.Value));
		Press(KeyCode.Tab);
		Assert.Equal((b, true), (Focus, visible.Value));
	}

	[Fact]
	public void AGameThatDrivesAnElementItselfKeepsItsKeys()
	{
		var a = Box(0, 0).Set(new UiFocusPassthrough()).ID;
		Box(100, 0);
		Focus = a;
		Frame();
		Assert.Equal((a, a), (Press(KeyCode.Right), Press(GamepadButton.DPadRight)));
		Press(GamepadButton.South);
		Assert.Empty(_clicks);
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		var ids = Enumerable.Range(0, 8).Select(i => Box(i * 100, 0).ID).ToArray();
		Focus = ids[0];
		_pad = Pads.Connect("Pad");
		Frame();
		var navigations = 0;
		_app.AddSystem((AutoDirectionalNavigator navigator) =>
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			if (navigator.Navigate(navigator.Focus.Value.Entity == ids[7] ? CompassOctant.West : CompassOctant.East) != 0)
				navigations++;
			if (_ms > 1000)
				Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 100; i++)
			Frame();
		Assert.Equal(100, navigations);
	}
}
