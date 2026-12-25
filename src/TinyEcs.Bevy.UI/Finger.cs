using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI.Widgets;

namespace TinyEcs.Bevy.UI;

/// <summary>System parameter: the mouse as the UI has it, that is the finger on it, <see cref="UiFinger"/>, while there is one. A gesture that reads this and not <see cref="MouseInput"/>
/// works with both.</summary>
public sealed class UiMouse : ISystemParam
{
	/// <summary>Whether it is that of the finger.</summary>
	internal bool IsFinger { get; private set; }

	/// <summary>The one of the app, or that of the finger. The left button is all that a finger presses, and between two of them it is outside of the window.</summary>
	public MouseInput Value { get; private set; } = null!;

	/// <summary>The scroll box that a finger went down in and may scroll by moving on; 0 for none, and for the mouse.</summary>
	internal ulong ScrollBox { get; private set; }

	/// <inheritdoc/>
	public void Initialize(App app) { }

	/// <inheritdoc/>
	public void Fetch(App app)
	{
		var finger = app.HasResource<UiFinger>() && app.GetResource<UiFinger>() is { IsActive: true } active ? active : null;
		(Value, ScrollBox, IsFinger) = (finger?.Mouse ?? app.GetResource<MouseInput>(), finger?.ScrollBox ?? 0, finger is not null);
	}

	/// <inheritdoc/>
	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.ReadResources.Add(typeof(MouseInput));
		access.ReadResources.Add(typeof(UiFinger));
		return access;
	}
}

/// <summary>
/// Resource: the finger that the UI goes by. It has one pointer, so it is one finger at a time: the first that is put down on an element, until it is lifted. One that is put down where no element
/// is only closes popups and ends the editing of a text, and the next one may go to the UI while it is still down.
/// </summary>
public sealed class UiFinger
{
	// How far a finger moves before it scrolls, in logical pixels of the window. A finger that taps moves a little too.
	private const float Slop = 8;

	private enum Phase : byte { None, Down, Scrolling, Lifted }

	/// <summary>The window of the UI, whose fingers count, beside those of <see cref="UiSurface.Cameras"/>. Host-fed; <c>UiRenderPlugin</c> does it.</summary>
	public ulong Window;
	/// <summary>The primary one, for a <see cref="TouchInput.Window"/> of 0. Host-fed.</summary>
	public ulong PrimaryWindow;

	/// <summary>The <see cref="TouchInput.Id"/> of the finger that is on an element, also while it scrolls; null without one.</summary>
	public ulong? Id => _isOnElement && _phase is Phase.Down or Phase.Scrolling ? _finger.Id : null;

	/// <summary>
	/// Whether a finger went down on an element, wherever it is by now: a game that reads <see cref="Touches"/> leaves it alone. It is so for each finger, not only for <see cref="Id"/>, and
	/// still in the frame in which it is lifted or lost. Of an id that is lifted and put down again in one frame the new finger counts.
	/// </summary>
	public bool IsOnUi(ulong id)
	{
		foreach (var finger in _onUi)
		{
			if (finger.Id == id)
				return true;
		}
		return false;
	}

	internal readonly MouseInput Mouse = new();
	/// <summary>Whether the UI goes by <see cref="Mouse"/>: from the first finger until the real one is used again.</summary>
	internal bool IsActive { get; private set; }
	internal ulong ScrollBox { get; private set; }

	private Phase _phase;
	private readonly List<(ulong Id, bool IsGone)> _onUi = [];
	// As it was last; at first, where it was put down, or lifted if that is known already.
	private Touch _finger;
	private bool _isOnElement, _isUp;
	// What it went down on, 0 when that is not to be scrolled by it. Where it was last, and how far the box was scrolled.
	private ulong _hit;
	private Vector2 _at, _offset;
	// One that came while another was just lifted.
	private Touch? _next;

	internal void Update(Touches touches, MouseInput mouse, float now, UiGestureGate gate, UiFingerQueries queries)
	{
		FindThoseOnUi(touches, queries);
		if (_phase == Phase.None && !IsActive && !touches.AnyJustPressed())
			return;
		Mouse.DoubleClickDelta = mouse.DoubleClickDelta;
		if (_next is { } waiting)
			_next = touches.WasLost(waiting) ? null : touches.GetLifted(waiting) ?? waiting;

		var isDown = false;
		var isInside = false;
		switch (_phase)
		{
			case Phase.Down or Phase.Scrolling:
				Touch? lifted = _isUp ? _finger : touches.GetLifted(_finger);
				var isLifted = !_isOnElement || lifted is not null;
				var here = lifted ?? touches.GetHeld(_finger);
				if (here is { } touch)
				{
					// First the way, as all of a flick may come in the frame in which it is lifted.
					(_finger, _at) = (touch, touch.Position);
					if (_phase == Phase.Down && Vector2.Distance(_at, _finger.StartPosition) > Slop && gate.IsFree)
						BeginScroll(queries);
					if (_phase == Phase.Scrolling)
						Scroll(queries);
				}
				// One that is lost lets go outside, and so clicks nothing.
				isInside = _phase == Phase.Down && (isLifted || here is not null);
				isDown = isInside && !isLifted;
				if (isLifted || here is null)
				{
					(_phase, ScrollBox) = (Phase.Lifted, 0);
					_next = Pick(touches, queries);
				}
				break;
			// A frame outside, so that the next finger comes from nowhere, as this one did.
			case Phase.Lifted:
				_phase = Phase.None;
				_next ??= Pick(touches, queries);
				break;
			default:
				var found = _next ?? Pick(touches, queries);
				_next = null;
				if (found is { } finger && !mouse.IsPressed(MouseButton.Left) && !mouse.IsPressedOnce(MouseButton.Left))
				{
					Begin(finger, touches.GetHeld(finger) is null, queries);
					isDown = isInside = true;
				}
				else if (mouse.PositionOffset != Vector2.Zero || mouse.Wheel != 0 || mouse.IsPressedOnce(MouseButton.Left) || mouse.IsPressedOnce(MouseButton.Right) || mouse.IsPressedOnce(MouseButton.Middle))
					IsActive = false;
				break;
		}
		if (!IsActive)
			return;
		Mouse.SetSnapshot(_at, isDown ? MouseButtons.Left : MouseButtons.None, inside: isInside, window: _finger.Window);
		Mouse.Update(now);
	}

	// Of those that were put down in this frame the first on an element, or else the first.
	private Touch? Pick(Touches touches, UiFingerQueries queries)
	{
		Touch? first = null;
		foreach (ref readonly var touch in touches.IterJustPressed())
		{
			if (!IsInWindow(touch, queries) || touches.WasLost(touch))
				continue;
			if (IsOnUi(touch.Id))
				return touches.GetLifted(touch) ?? touch;
			first ??= touches.GetLifted(touch) ?? touch;
		}
		return first;
	}

	private ulong WindowOf(in Touch touch) => touch.Window == 0 ? PrimaryWindow : touch.Window;

	private bool IsInWindow(in Touch touch, UiFingerQueries queries) => WindowOf(touch) == Window || queries.HasSurfaceIn(WindowOf(touch));

	private UiHit HitAt(in Touch touch, UiFingerQueries queries) => queries.HitAt(touch.StartPosition, WindowOf(touch), WindowOf(touch) == Window);

	private void FindThoseOnUi(Touches touches, UiFingerQueries queries)
	{
		for (var i = _onUi.Count - 1; i >= 0; i--)
		{
			var (id, isGone) = _onUi[i];
			if (isGone || touches.JustPressed(id))
				_onUi.RemoveAt(i);
			else
				_onUi[i] = (id, touches.GetPressed(id) is null);
		}
		foreach (ref readonly var touch in touches.IterJustPressed())
		{
			if (IsInWindow(touch, queries) && HitAt(touch, queries).Found)
				_onUi.Add((touch.Id, touches.GetPressed(touch.Id) is null));
		}
	}

	private void Begin(in Touch finger, bool isUp, UiFingerQueries queries)
	{
		var hit = HitAt(finger, queries);
		(IsActive, _phase, _finger, _isUp, _isOnElement) = (true, Phase.Down, finger, isUp, hit.Found);
		_at = finger.StartPosition;
		_hit = hit.Found && !hit.ModalBlock && !queries.NeedsDrag(hit.Entity) ? hit.Entity : 0;
		ScrollBox = queries.ScrollBoxAbove(_hit, true, true, out _);
	}

	private void BeginScroll(UiFingerQueries queries)
	{
		var way = Vector2.Abs(queries.Picks.WayInElement(_hit, _at - _finger.StartPosition));
		var box = queries.ScrollBoxAbove(_hit, way.X > way.Y, way.X <= way.Y, out _offset);
		if (box == 0)
			return;
		(ScrollBox, _phase) = (box, Phase.Scrolling);
	}

	private void Scroll(UiFingerQueries queries) => queries.ScrollTo(ScrollBox, _offset - queries.Picks.WayInElement(ScrollBox, (_at - _finger.StartPosition) * queries.Picks.MouseToLayout));
}

/// <summary>What <see cref="UiFinger"/> asks of the elements.</summary>
internal sealed class UiFingerQueries : CompositeSystemParam
{
	public readonly UiGesturePick Picks;
	private readonly Res<UiLayoutContext> _layout;
	private readonly Res<UiSurface> _surface;
	private readonly Res<InputFocus> _focus;
	private readonly Query<Data<ScrollPosition>> _scrolls;
	private readonly Query<Data<Slider>> _sliders;
	private readonly Query<Data<EditableText>> _editables;
	private readonly Query<Data<TextFieldGeom>> _fields;

	public UiFingerQueries()
	{
		Picks = Add(new UiGesturePick());
		_layout = Add(new Res<UiLayoutContext>());
		_surface = Add(new Res<UiSurface>());
		_focus = Add(new Res<InputFocus>());
		_scrolls = Add(new Query<Data<ScrollPosition>>());
		_sliders = Add(new Query<Data<Slider>>());
		_editables = Add(new Query<Data<EditableText>>());
		_fields = Add(new Query<Data<TextFieldGeom>>());
	}

	// By the layout of the last frame, which is what the user sees.
	public UiHit HitAt(Vector2 position, ulong window, bool isOfAll)
		=> Picks.SurfaceAt(_surface.Value, window, position, isOfAll) is { } on ? Picks.Below((position - on.Position) * Picks.MouseToLayout, int.MaxValue, on.Camera) : UiHit.None;

	public bool HasSurfaceIn(ulong window)
	{
		foreach (var surface in _surface.Value.Cameras)
			if (surface.Window == window)
				return true;
		return false;
	}

	/// <summary>Whether a drag there is for the element: a slider, or the text that is being edited.</summary>
	public bool NeedsDrag(ulong entity)
	{
		if (WidgetTree.Nearest(entity, _sliders, Picks.Parents) != 0)
			return true;
		var field = _focus.Value.Entity;
		if (field == 0 || !_editables.Contains(field))
			return false;
		if (_fields.TryGet(field, out var row))
		{
			var (_, geom) = row;
			if (WidgetTree.IsDescendantOrSelf(entity, geom.Ref.Frame, Picks.Parents))
				return true;
		}
		return WidgetTree.IsDescendantOrSelf(entity, field, Picks.Parents);
	}

	/// <summary>The nearest one, itself included, that has something to scroll in one of the directions.</summary>
	public ulong ScrollBoxAbove(ulong entity, bool sideways, bool upAndDown, out Vector2 offset)
	{
		offset = default;
		for (var depth = 0; depth < 64 && entity != 0; depth++)
		{
			if (_scrolls.TryGet(entity, out var row) && _layout.Value.TryGetScrollData(entity, out var data)
				&& (sideways && data.Config.Horizontal && data.MaxScrollX > 0 || upAndDown && data.Config.Vertical && data.MaxScrollY > 0))
			{
				var (_, scroll) = row;
				offset = new(scroll.Ref.OffsetX, scroll.Ref.OffsetY);
				return entity;
			}
			if (!Picks.Parents.TryGet(entity, out var above))
				break;
			var (_, parent) = above;
			entity = parent.Ref.Id;
		}
		return 0;
	}

	public void ScrollTo(ulong box, Vector2 offset)
	{
		if (!_scrolls.TryGet(box, out var row) || !_layout.Value.TryGetScrollData(box, out var data))
			return;
		var (_, scroll) = row;
		var x = data.Config.Horizontal ? Math.Clamp(offset.X, 0, data.MaxScrollX) : scroll.Ref.OffsetX;
		var y = data.Config.Vertical ? Math.Clamp(offset.Y, 0, data.MaxScrollY) : scroll.Ref.OffsetY;
		if (scroll.Ref.OffsetX == x && scroll.Ref.OffsetY == y)
			return;
		(scroll.Ref.OffsetX, scroll.Ref.OffsetY) = (x, y);
		_scrolls.SetChanged<ScrollPosition>(box);
	}
}

/// <summary>
/// Lets the UI be used with a finger, <see cref="Touches"/>: it taps, drags windows and sliders, puts the caret into a text, and scrolls a box by dragging what is in it. <c>UiRenderPlugin</c> adds it.
/// A host that paints by itself adds it, sets the windows of <see cref="UiFinger"/> before <see cref="Set"/>, and feeds <see cref="UiPointer"/> from <see cref="UiMouse"/> after it.
/// </summary>
public sealed class UiFingerPlugin : IPlugin
{
	/// <summary>In <see cref="InputPlugin.FeedStage"/>, after <see cref="InputPlugin.TouchSet"/>.</summary>
	public static readonly SystemSet Set = new("ui:finger");

	/// <inheritdoc/>
	public void Build(App app)
	{
		app.AddPlugin(new InputPlugin());
		app.AddPlugin(new TimePlugin());
		if (!app.HasResource<UiGestureGate>()) app.AddResource(new UiGestureGate());
		if (!app.HasResource<InputFocus>()) app.AddResource(new InputFocus());
		app.AddResource(new UiFinger());
		app.ConfigureSets(Set).After(InputPlugin.TouchSet).After(InputPlugin.FeedSet);
		app.AddSystem((ResMut<UiFinger> finger, Res<Touches> touches, Res<MouseInput> mouse, Res<Time.Real> time, Res<UiGestureGate> gate, UiFingerQueries queries) =>
			finger.Value.Update(touches.Value, mouse.Value, time.Value.Total, gate.Value, queries))
			.InStage(InputPlugin.FeedStage).InSet(Set).Build();
	}
}
