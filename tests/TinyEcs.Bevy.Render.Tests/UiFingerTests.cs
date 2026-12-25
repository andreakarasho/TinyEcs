using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.UI.Widgets;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The UI in a window of 200 by 100, used with fingers.</summary>
public class UiFingerTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<string> _log = [];
	private readonly Dictionary<ulong, string> _names = [];
	private float _now;

	public UiFingerTests()
	{
		World.Entity().Set(new Window { LogicalSize = new(200, 100), ScaleFactor = 1 }).Set<PrimaryWindow>();
		_app.AddPlugin(new UiPlugin { LogicalSize = new(200, 100) });
		_app.AddPlugin(new UiRenderPlugin());
		_app.AddPlugin(new UiWindowPlugin());
		_app.AddPlugin(new UiScrollbarPlugin());
		_app.AddPlugin(new UiWheelRoutingPlugin());
		_app.AddPlugin(new UiTextEditPlugin());
		_app.AddPlugin(new UiWidgetsPlugin());
		Log<UiOver>("over");
		Log<UiOut>("out");
		Log<UiPointerDown>("down");
		Log<UiPointerUp>("up");
		Log<UiClick>("click");
	}

	private World World => _app.GetWorld();
	private Touches Touches => _app.GetResource<Touches>();
	private MouseInput Mouse => _app.GetResource<MouseInput>();

	private void Log<T>(string what) where T : struct => _app.AddObserver<On<T>>(trigger => _log.Add($"{_names.GetValueOrDefault(trigger.EntityId)} {what}"));

	private EntityView Node(string name, float left, float top, float width, float height, EntityView? parent = null)
	{
		var node = World.Entity().Set(new Node { PositionType = PositionType.Absolute, Left = Val.Px(left), Top = Val.Px(top), Width = Val.Px(width), Height = Val.Px(height) })
			.Set(new BackgroundColor(new(255, 0, 0, 255))).Set(new Interaction());
		_names[node.ID] = name;
		parent?.AddChild(node.ID);
		return node;
	}

	/// <summary>Four rows of 20 in a box of 60 by 40.</summary>
	private EntityView List(float left, float top, EntityView? parent = null, Overflow overflow = Overflow.Scroll)
	{
		var list = Node("list", left, top, 60, 40, parent).Set(new ScrollPosition());
		ref var node = ref World.Get<Node>(list.ID);
		(node.Overflow, node.FlexDirection) = (overflow, FlexDirection.Column);
		for (var i = 0; i < 4; i++)
		{
			var row = World.Entity().Set(new Node { Width = Val.Px(60), Height = Val.Px(20), FlexShrink = 0 }).Set(new BackgroundColor(new(1, 1, 1, 1))).Set(new Interaction());
			_names[row.ID] = $"row{i}";
			list.AddChild(row.ID);
		}
		return list;
	}

	private static TouchInput At(TouchPhase phase, float x, float y, ulong id = 1, ulong window = 0) => new() { Phase = phase, Id = id, Position = new(x, y), Window = window };
	private static TouchInput Down(float x, float y, ulong id = 1) => At(TouchPhase.Started, x, y, id);
	private static TouchInput Move(float x, float y, ulong id = 1) => At(TouchPhase.Moved, x, y, id);
	private static TouchInput Up(float x, float y, ulong id = 1) => At(TouchPhase.Ended, x, y, id);

	private string[] Frame(params TouchInput[] fed)
	{
		_app.GetResource<Time>().Total = _now += 100;
		Mouse.Update(_now);
		foreach (var input in fed)
			Touches.Feed(input);
		_log.Clear();
		_app.Update();
		return [.. _log];
	}

	private string[] Tap(float x, float y, ulong id = 1) => [.. Frame(Down(x, y, id)), .. Frame(Up(x, y, id)), .. Frame()];

	private float Scrolled(EntityView list) => World.Get<ScrollPosition>(list.ID).OffsetY;

	[Fact]
	public void ATapClicksAndLeaves()
	{
		Node("a", 10, 10, 50, 20).Set(new Button());
		var activated = 0;
		_app.AddObserver<On<Activate>>(_ => activated++);
		Frame();
		var finger = _app.GetResource<UiFinger>();
		Assert.Equal(["a down", "a over"], Frame(Down(20, 20)));
		Assert.Equal(1ul, finger.Id);
		Assert.Empty(Frame());
		Assert.Equal(["a click", "a up"], Frame(Up(21, 20)));
		Assert.Null(finger.Id);
		// There is no finger that hovers.
		Assert.Equal(["a out"], Frame());
		Assert.Equal((1, 0ul), (activated, _app.GetResource<UiLayoutContext>().HoveredEntity));
		// The game sees no mouse of it.
		Assert.Equal((Vector2.Zero, false), (Mouse.Position, Mouse.IsReleased(MouseButton.Left)));
	}

	[Fact]
	public void ATapBetweenTwoFramesClicksToo()
	{
		Node("a", 10, 10, 50, 20);
		Frame();
		Assert.Equal(["a down", "a over"], Frame(Down(20, 20), Up(20, 20)));
		Assert.Equal(["a click", "a up"], Frame());
		Assert.Equal(["a out"], Frame());
	}

	[Fact]
	public void AFingerThatIsLostClicksNothing()
	{
		Node("a", 10, 10, 50, 20);
		Frame();
		Frame(Down(20, 20));
		Assert.Equal(["a out", "a up"], Frame(At(TouchPhase.Canceled, 20, 20)));
		Assert.Empty(Frame());
		Frame(Down(20, 20));
		Touches.ResetAll();
		Assert.DoesNotContain("a click", Frame());
	}

	[Fact]
	public void OneFingerAtATime()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Frame();
		Frame(Down(20, 20, 1));
		Assert.Empty(Frame(Down(110, 20, 2)));
		Assert.Equal(["a click", "a up"], Frame(Up(20, 20, 1)));
		Assert.Equal(["a out"], Frame(Up(110, 20, 2)));
		Assert.Empty(Frame());
		// The thumb on the world leaves the UI to the others, and of two that come at once the one on an element is the pointer.
		Frame(Down(10, 80, 3));
		Frame();
		Frame();
		Assert.Null(_app.GetResource<UiFinger>().Id);
		Assert.Contains("a click", Tap(20, 20, 4));
		Frame(Up(10, 80, 3));
		Assert.Contains("b down", Frame(Down(10, 80, 5), Down(110, 20, 6)));
	}

	[Fact]
	public void AGameLeavesAloneWhatIsOnTheUi()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Frame();
		var finger = _app.GetResource<UiFinger>();
		bool[] On(params ulong[] ids) => [.. ids.Select(finger.IsOnUi)];
		// All of them, not only the one that the UI goes by, and also in the frame in which they are lifted.
		Frame(Down(20, 20, 1), Down(110, 20, 2), Down(10, 80, 3));
		Assert.Equal([true, true, false], On(1, 2, 3));
		Frame(Up(20, 20, 1), Down(20, 20, 4));
		Assert.Equal([true, true, false, true], On(1, 2, 3, 4));
		Frame(Move(10, 80, 2), Move(20, 20, 3));
		Assert.Equal([false, true, false, true], On(1, 2, 3, 4));
		Frame(At(TouchPhase.Canceled, 10, 80, 2), Up(20, 20, 3), Up(20, 20, 4));
		Assert.Equal([true, false, true], On(2, 3, 4));
		Frame();
		Assert.Equal([false, false, false], On(2, 3, 4));
		// A tap between two frames, and an id that comes back: the new one counts.
		Frame(Down(20, 20, 5), Up(20, 20, 5));
		Assert.Equal([true], On(5));
		Frame(Down(20, 20, 5));
		Frame(Up(20, 20, 5), Down(10, 80, 5));
		Assert.Equal([false], On(5));
		Frame(Up(10, 80, 5), Down(20, 20, 5));
		Assert.Equal([true], On(5));
		Touches.ResetAll();
		Frame();
		Frame();
		Assert.Equal([false], On(5));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFlickWithinAFrameScrollsAndClicksNothing(bool isAllInOne)
	{
		var list = List(10, 10);
		Frame();
		Frame();
		List<string> heard = isAllInOne ? [.. Frame(Down(20, 40), Move(20, 25), Up(20, 20))] : [.. Frame(Down(20, 40)), .. Frame(Move(20, 25), Up(20, 20))];
		heard.AddRange([.. Frame(), .. Frame()]);
		Assert.DoesNotContain("row1 click", heard);
		Assert.Equal(20, Scrolled(list));
		// As one that waited for another to be lifted.
		Frame(Down(150, 80));
		heard = [.. Frame(Up(150, 80), Down(20, 40, 2), Up(20, 30, 2)), .. Frame(), .. Frame(), .. Frame()];
		Assert.DoesNotContain(heard, what => what.EndsWith("click"));
		Assert.Equal(30, Scrolled(list));
	}

	[Fact]
	public void AnIdThatComesBackAndIsLiftedInTheSameFrameClicksTwice()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Frame();
		Frame(Down(20, 20));
		Assert.Equal(["a click", "a up"], Frame(Up(20, 20), Down(110, 20), Up(110, 20)));
		Assert.Equal(["a out", "b down", "b over", "b click", "b up", "b out"], (string[])[.. Frame(), .. Frame(), .. Frame(), .. Frame()]);
		// One that scrolled stays where it was last.
		var list = List(10, 40);
		Frame();
		Frame();
		Frame(Down(20, 70));
		Frame(Move(20, 50));
		Frame(Up(20, 50), Down(110, 20), Up(110, 20));
		Assert.Equal(20, Scrolled(list));
	}

	[Fact]
	public void ASecondLiftOfAFingerSwallowsNoClick()
	{
		Node("a", 10, 10, 50, 20);
		Frame();
		Frame(Down(20, 20));
		Assert.Equal(["a click", "a up"], Frame(Up(20, 20), Up(20, 20)));
	}

	[Fact]
	public void OneThatIsLostClicksNothingBesideAnother()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Frame();
		foreach (var id in new ulong[] { 1, 2 })
		{
			Frame(Down(20, 20, 1));
			List<string> heard = [.. Frame(Up(20, 20, 1), Down(110, 20, id), At(TouchPhase.Canceled, 110, 20, id)), .. Frame(), .. Frame(), .. Frame()];
			Assert.Contains("a click", heard);
			Assert.DoesNotContain("b click", heard);
		}
		// The first is lost, and the second one with its id goes on.
		Frame(Down(20, 20));
		Assert.DoesNotContain("a click", Frame(At(TouchPhase.Canceled, 20, 20), Down(110, 20), Up(110, 20)));
		Assert.Contains("b click", (string[])[.. Frame(), .. Frame(), .. Frame()]);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFormOfTextFieldsIsScrolledAgainAndAgain(bool isUiTextField)
	{
		var form = Node("form", 10, 10, 100, 60).Set(new ScrollPosition());
		ref var node = ref World.Get<Node>(form.ID);
		(node.Overflow, node.FlexDirection) = (Overflow.Scroll, FlexDirection.Column);
		for (var i = 0; i < 6; i++)
		{
			var field = World.Entity().Set(new Node { Width = Val.Px(90), Height = Val.Px(20), FlexShrink = 0 }).Set(new BackgroundColor(new(1, 1, 1, 1))).Set(new Interaction());
			form.AddChild(field.ID);
			if (!isUiTextField)
				field.Set(new Text("some text")).Set(new TextInput()).Set(new EditableText());
			else
				_app.AddSystem((Commands commands, Res<ActiveTextEdit> active) => { UiTextField.Spawn(commands, active.Value.Measurer, commands.Entity(field.ID), new() { Initial = "some text", FlowRow = true }); })
					.InStage(Stage.Startup).Build();
		}
		var (focus, edit) = (_app.GetResource<InputFocus>(), _app.GetResource<ActiveTextEdit>());
		Frame();
		Frame();
		for (var i = 1; i <= 2; i++)
		{
			Frame(Down(20, 50));
			Frame(Move(20, 40));
			Frame(Move(20, 30));
			Frame(Up(20, 30));
			Frame();
			Frame();
			Assert.Equal((0ul, 20 * i), (focus.Entity, (int)Scrolled(form)));
		}
		// A tap has the caret where it was.
		Frame(Down(14, 50));
		Assert.Equal(0ul, focus.Entity);
		Frame(Up(14, 50));
		Assert.NotEqual(0ul, focus.Entity);
		Frame();
		Frame();
		Assert.True(edit.Entity == focus.Entity && edit.State.Cursor < 3, $"{edit.State.Cursor}");
	}

	[Fact]
	public void QuickTapsAreAllHeard()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Frame();
		Frame(Down(20, 20));
		// The next one comes in the frame in which this one is lifted, with the same id.
		List<string> heard = [.. Frame(Up(20, 20), Down(110, 20)), .. Frame(), .. Frame(), .. Frame(Up(110, 20)), .. Frame()];
		Assert.Equal(["a click", "a up", "a out", "b down", "b over", "b click", "b up", "b out"], heard);
	}

	[Fact]
	public void TheMouseAndFingersTakeTurns()
	{
		Node("a", 10, 10, 50, 20);
		Node("b", 100, 10, 50, 20);
		Mouse.SetSnapshot(new(110, 20), MouseButtons.None);
		Assert.Equal(["b over"], [.. Frame(), .. Frame()]);
		Assert.Equal(["a down", "a over", "b out", "a click", "a up", "a out"], Tap(20, 20));
		Assert.Empty(Frame());
		// It rests on b, and is there again when it moves.
		Mouse.SetSnapshot(new(111, 20), MouseButtons.None);
		Assert.Equal(["b over"], [.. Frame(), .. Frame()]);
		Mouse.SetSnapshot(new(111, 20), MouseButtons.Left);
		Assert.Equal(["b down"], Frame());
		Assert.Empty(Tap(20, 20));
		Mouse.SetSnapshot(new(111, 20), MouseButtons.None);
		Assert.Equal(["b click", "b up"], Frame());
	}

	[Fact]
	public void AFingerGoesByWhereABoxIsTurnedTo()
	{
		var list = List(10, 10).Set(UiTransform.FromRotation(MathF.PI / 2));
		Frame();
		Frame();
		Assert.Contains("row1 down", Frame(Down(30, 10)));
		// What was up is to the right now.
		Frame(Move(45, 11));
		Assert.Equal(15, Scrolled(list), 0.01f);
	}

	[Fact]
	public void DraggingWhatIsInABoxScrollsIt()
	{
		var list = List(10, 10);
		Frame();
		Frame();
		Assert.Contains("row1 down", Frame(Down(20, 40)));
		Assert.Empty(Frame(Move(21, 33)));
		Assert.Equal(0, Scrolled(list));
		// The press is given up, and what is under the finger goes with it.
		Assert.Equal(["row1 out", "row1 up"], Frame(Move(20, 25)));
		Assert.Equal(15, Scrolled(list));
		Frame(Move(20, 1));
		Assert.Equal(39, Scrolled(list));
		Frame(Move(20, -30));
		Assert.Equal(40, Scrolled(list)); // no further than there is
		Frame(Move(20, 20));
		Assert.Equal(20, Scrolled(list));
		Assert.Equal(1ul, _app.GetResource<UiFinger>().Id);
		Assert.Empty(Frame(Up(20, 20)));
		Assert.Empty(Frame());
		Assert.Equal(20, Scrolled(list));
		Assert.Contains("row1 click", Tap(20, 15));
	}

	[Fact]
	public void ABoxScrollsOnlyWhereItCan()
	{
		var list = List(10, 10);
		Frame();
		Frame();
		Frame(Down(20, 40));
		// Sideways it has nothing: it is still a press.
		Assert.Empty(Frame(Move(35, 40)));
		Assert.Contains("row1 click", Frame(Up(35, 40)));
		Assert.Equal(0, Scrolled(list));
		var clipped = List(100, 10, overflow: Overflow.Clip);
		Frame();
		Frame();
		Frame(Down(110, 40));
		Frame(Move(110, 20));
		Assert.Equal(0, Scrolled(clipped));
	}

	[Fact]
	public void ASliderInABoxIsMovedAndNotTheBox()
	{
		var list = List(10, 10);
		var slider = World.Entity().Set(new Node { Width = Val.Px(60), Height = Val.Px(20), FlexShrink = 0 }).Set(new BackgroundColor(new(1, 1, 1, 1))).Set(new Interaction())
			.Set(new Slider()).Set(new SliderValue(0)).Set(new SliderRange(0, 100)).Set(new SelfUpdate());
		list.AddChild(slider.ID);
		Frame();
		list.Set(new ScrollPosition { OffsetY = 60 });
		Frame();
		Frame();
		Frame(Down(15, 40));
		Frame(Move(55, 30));
		Frame(Move(60, 25));
		Assert.Equal(60, Scrolled(list));
		Assert.True(World.Get<SliderValue>(slider.ID).Value > 50);
	}

	[Fact]
	public void AWindowIsMovedByItsFrameAndItsListIsScrolled()
	{
		var window = Node("window", 20, 10, 100, 80).Set(new UiMovable()).Set(new GlobalZIndex(1));
		var list = List(5, 30, window);
		Frame();
		Frame();
		Frame(Down(30, 20));
		Frame(Move(40, 25));
		Frame(Up(40, 25));
		Assert.Equal((Val.Px(30), Val.Px(15)), (World.Get<Node>(window.ID).Left, World.Get<Node>(window.ID).Top));
		Frame();
		Frame(Down(45, 75));
		Frame(Move(45, 55));
		Assert.Equal(20, Scrolled(list));
		Assert.Equal((Val.Px(30), Val.Px(15)), (World.Get<Node>(window.ID).Left, World.Get<Node>(window.ID).Top));
	}

	[Fact]
	public void AScrollbarIsDragged()
	{
		var list = List(10, 10).Set(new UiScrollbar());
		Frame();
		Frame();
		// Its bar is at the right.
		Frame(Down(68, 15));
		Frame(Move(68, 25));
		Frame(Move(68, 30));
		Assert.True(Scrolled(list) > 15, $"{Scrolled(list)}");
	}

	[Fact]
	public void ATapBesideAPopupClosesIt()
	{
		var popup = Node("popup", 10, 10, 50, 20).Set(new UiPopup());
		Frame();
		Tap(20, 20);
		Assert.True(World.Exists(popup.ID));
		Frame(Down(150, 80));
		Assert.False(World.Exists(popup.ID));
	}

	[Fact]
	public void ATextFieldTakesTheCaretAndASelection()
	{
		var field = Node("field", 10, 10, 100, 20).Set(new Text("some text")).Set(new TextInput()).Set(new EditableText());
		var (focus, edit) = (_app.GetResource<InputFocus>(), _app.GetResource<ActiveTextEdit>());
		Frame();
		Tap(20, 20);
		Assert.Equal(field.ID, focus.Entity);
		Frame();
		Frame(Down(11, 20));
		Frame(Move(60, 20));
		Frame(Move(100, 20));
		Assert.True(edit.State.SelectEnd != edit.State.SelectStart);
		Frame(Up(100, 20));
		Frame();
		Frame(Down(150, 80));
		Assert.Equal(0ul, focus.Entity);
	}

	[Fact]
	public void FingersOnAnotherWindowAreNotOfThisUi()
	{
		Node("a", 10, 10, 50, 20);
		var other = World.Entity().Set(new Window { LogicalSize = new(200, 100) }).ID;
		Frame();
		Assert.Empty(Frame(At(TouchPhase.Started, 20, 20, window: other)));
		Assert.Contains("a down", Frame(At(TouchPhase.Started, 20, 20, 2, _app.GetResource<UiFinger>().PrimaryWindow)));
	}

	[Fact]
	public void AFingerThatRestsAllocatesNothing()
	{
		List(10, 10);
		Frame();
		Frame(Down(20, 40));
		for (var frame = 0; frame < 60; frame++)
			Step();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var frame = 0; frame < 60; frame++)
			Step();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

		void Step()
		{
			_app.GetResource<Time>().Total = _now += 16;
			Mouse.Update(_now);
			Touches.Feed(Move(20, 40));
			_app.Update();
		}
	}
}
