// stb_textedit integration for the shared editable text fields (anything
// UiTextField spawns, and self-editable nodes). Routes the mouse, keys and
// composed chars of the ONE focused field (InputFocus) into the ActiveTextEdit
// state machine (see ActiveTextEdit.cs for the buffer, the measurement seams and
// the row table), then writes the edited value back to the field.
//
// Rendering: UiTextField gives each field two absolute overlay nodes — a
// selection rect (behind the glyphs) and a 2px caret bar — positioned every
// frame by measuring the display text up to the cursor / selection bounds with
// the bound ITextEditMeasurer. Only the focused field's overlays are shown.
//
// A SELF-EDITABLE node (one entity with Text + EditableText and no overlay
// children) shares this editor, but gets its caret / selection painted from
// geometry instead of entities: see SelfEditOverlay. With EditableText.Multiline
// it becomes a multi-line code editor: Enter and Tab are text, arrows walk rows,
// and the overlay lays out per rendered row.
//
// Keys are read RAW: UiFocusPlugin consumes the keys a focused field claims
// (Stage.First) so the host's game readers never see them, and the editor is the
// one reader that must.
//
// Fields with bespoke editors carry TextInput but NOT EditableText, so they keep
// their own readers + flex caret (TextCaret) and are untouched here.

using System.Text;
using TinyEcs.Bevy.Input;
using StbTextEdit;

namespace TinyEcs.Bevy.UI;

// RouteKeys' auto-repeat for the keys that are read as STATE edges rather than
// composed text. Typed characters already repeat because the platform re-delivers
// text input on every OS repeat tick; Enter, Tab, the arrows, Delete, Home/End,
// Page*, the Ctrl word moves and undo/redo are read off KeyboardInput, whose only
// edge is a press — one fire per physical press, however long it is held.
//
// The OS repeat flag never reaches us (the backend feeds a held-key SET once a
// frame). Hence a timer, on Res<Time.Real>'s engine clock (never a wall clock — a
// paused clock pauses it), with the Windows defaults: one fire on the press, then
// nothing for DelayMs, then every IntervalMs. One key at a time, like a real
// keyboard's typematic.
public sealed class KeyRepeat
{
    public const float DelayMs = 400f;
    public const float IntervalMs = 33f;

    public ulong Entity;
    private KeyCode _held;
    private float _nextAt;

    public void Clear() { Entity = 0; _held = KeyCode.None; _nextAt = 0f; }

    public bool Edge(KeyboardInput kb, float nowMs, KeyCode key)
    {
        // A fresh press always fires and takes ownership — pressing a second key
        // mid-hold makes THAT one the repeating key, as the OS does.
        if (kb.IsPressedOnceRaw(key))
        {
            _held = key;
            _nextAt = nowMs + DelayMs;
            return true;
        }
        if (_held != key) return false;
        // IsPressed is "down in both of the last two snapshots", so it is true from
        // the frame after the press edge until the release.
        if (!kb.IsPressedRaw(key)) { _held = KeyCode.None; return false; }
        if (nowMs < _nextAt) return false;
        _nextAt = nowMs + IntervalMs;
        return true;
    }
}

public sealed class UiTextEditPlugin : IPlugin
{
    // Caret blink half-period (ms of engine clock). Shared by the entity-based
    // host overlays and the resource-based self-editable overlay so every field
    // in the client blinks in lockstep.
    public const float CaretBlinkMs = 530f;

    /// <param name="hold">ActiveTextEdit.CaretBlinkHold — pins the blink phase for
    /// deterministic screenshots.</param>
    public static bool CaretOn(float totalMs, bool? hold = null)
    {
        if (hold.HasValue) return hold.Value;
        return (int)(totalMs / CaretBlinkMs) % 2 == 0;
    }

    // Tab width in a multiline field. Spaces, not '\t': bitmap fonts often have
    // no tab advance, so a literal tab would render as a single blank glyph and
    // the caret column math would disagree with what is drawn.
    public const int TabSpaces = 4;

    public void Build(App app)
    {
        app.AddPlugin(new TimePlugin());
        if (!app.HasResource<ActiveTextEdit>()) app.AddResource(new ActiveTextEdit());
        if (!app.HasResource<UiClipboard>()) app.AddResource(new UiClipboard());
        var edit = app.GetResource<ActiveTextEdit>();
        edit.ClipboardStore = app.GetResource<UiClipboard>();
        // Caret math measures with the layout's own measurer when a UI is
        // installed; a UI-less app keeps the fallback (or a test's seams).
        if (app.HasResource<UiTextMeasure>())
            edit.Bind(TextEditMeasurer.For(app.GetResource<UiTextMeasure>().Measurer));
        // The geometry SYSTEM needs the layout (RunIf below); the resource is
        // registered unconditionally so RouteMouse resolves in UI-less apps.
        if (!app.HasResource<SelfEditOverlay>()) app.AddResource(new SelfEditOverlay());
        if (!app.HasResource<TextCompletion>()) app.AddResource(new TextCompletion());
        app.AddPlugin(new UiFocusPlugin());

        // Mirror MaskedText.Value into Text as mask chars before layout reads Text.
        app.AddSystem((Query<Data<Text, MaskedText>> q) => SyncMaskedText(q)).InStage(Stage.PreUpdate).Build();
        // Blink the flex caret glyph of bespoke fields that still use TextCaret.
        // EditableText fields get a measured caret + selection instead.
        app.AddSystem((Res<Time.Real> time, Res<InputFocus> focus, Query<Data<Text, TextCaret>> carets) => CaretBlink(time, focus, carets))
            .InStage(Stage.PreUpdate).Build();

        Action<Res<InputFocus>, ResMut<ActiveTextEdit>,
            Query<Data<Text>, Filter<With<EditableText>, Without<MaskedText>, Without<MultilineText>>>,
            Query<Data<MaskedText>, Filter<With<EditableText>>>,
            Query<Data<TextFont>, With<EditableText>>,
            Query<Data<MultilineText>, With<EditableText>>,
            Query<Data<EditableText, TextWrap>, Filter<Optional<TextWrap>>>,
            Res<SelfEditOverlay>, Res<Time.Real>> syncFn = SyncActiveEditor;
        Action<UiMouse, Res<Time.Real>, ResMut<ActiveTextEdit>, Res<SelfEditOverlay>,
            Query<Data<ComputedNode>>, Query<Data<TextFieldGeom>>, UiNodeScale> mouseFn =
            (mouse, time, edit, selfEdit, computedQ, geomQ, scale) => RouteMouse(mouse.Value, time, edit, selfEdit, computedQ, geomQ, scale);
        // Not RunIf: one that does not run would find the characters of another window later, and go on with a held key.
        Action<Commands, Res<KeyboardInput>, Res<Time.Real>, ResMut<ActiveTextEdit>, Local<KeyRepeat>,
            Res<TextCompletion>, Res<InputFocus>> keysFn = (commands, kb, time, edit, repeat, completion, focus) =>
            {
                if (focus.Value.IsKeyboardElsewhere) repeat.Value.Clear();
                else RouteKeys(commands, kb, time, edit, repeat, completion);
            };
        Action<EventReader<CharInput>, Res<KeyboardInput>,
            ResMut<ActiveTextEdit>, Res<InputFocus>> charsFn = (chars, kb, edit, focus) =>
            {
                if (!focus.Value.IsKeyboardElsewhere) RouteChars(chars, kb, edit);
            };
        Action<Commands, ResMut<ActiveTextEdit>,
            Query<Data<Text>, Filter<With<EditableText>, Without<MaskedText>, Without<MultilineText>>>,
            Query<Data<MaskedText>, Filter<With<EditableText>>>,
            Query<Data<MultilineText>, With<EditableText>>,
            Query<Data<ReadOnlyText>>, Query<Data<TextLimit>>> writeBackFn = WriteBack;
        Action<Res<ActiveTextEdit>, Res<Time.Real>,
            Query<Data<Node, TextEditCaret>>,
            Query<Data<Node, TextEditSelection>>,
            Query<Data<MultilineText>>> overlayFn = PositionOverlays;
        Action<Query<Data<Node, TextFont, MultilineText>>, Res<ActiveTextEdit>> sizeFn = SizeMultilineGlyphs;
        Action<Query<Data<Node, EditableText>,
            Filter<With<Text>, Without<MultilineText>, Without<TextFieldGeom>>>> clipFn = ClipEditorContent;

        // PreUpdate: sync focus, follow the caret, then position overlays.
        app.AddSystem(syncFn).InStage(Stage.PreUpdate).Build();
        Action<ResMut<ActiveTextEdit>, Res<UiScale>, Query<Data<TextSpacing>, Without<MultilineText>>> layoutStyleFn = SyncLayoutStyle;
        app.AddSystem(layoutStyleFn).InStage(Stage.PreUpdate).RunIfResourceExists<UiScale>().Chain().Build();
        Action<Res<ActiveTextEdit>, Query<Data<TextFieldGeom>>, Query<Data<Node>>,
            Query<Data<ComputedNode>>, UiNodeScale> followFn = FollowCaret;
        app.AddSystem(followFn).InStage(Stage.PreUpdate).Chain().Build();
        app.AddSystem(overlayFn).InStage(Stage.PreUpdate).Chain().Build();

        // Caret + selection geometry for SELF-EDITABLE nodes (no caret/selection
        // children). Reads the layout, so only where a UI is installed.
        Action<Res<InputFocus>, Res<ActiveTextEdit>, Res<Time.Real>, Res<UiLayoutContext>,
            ResMut<SelfEditOverlay>,
            Query<Data<Node>, Filter<With<EditableText>, Without<TextFieldGeom>>>,
            Query<Data<TextFont>>,
            Query<Data<TextColor>>> selfEditGeomFn = SelfEditOverlaySystem.Build;
        app.AddSystem(selfEditGeomFn).InStage(Stage.PreUpdate).RunIfResourceExists<UiLayoutContext>().Chain().Build();

        // A multiline self-editable field lives inside a scroll body; the field
        // can't scroll its own glyphs, so keep the caret line in the container's
        // viewport. After the geometry pass (it reads the caret band), before
        // layout consumes ScrollPosition.
        Action<Res<SelfEditOverlay>, Res<ActiveTextEdit>, Res<UiLayoutContext>,
            Local<SelfEditCaretScroll.FollowState>,
            Query<Data<TinyEcs.Parent>>,
            Query<Data<Node, ScrollPosition>>> caretScrollFn = SelfEditCaretScroll.Run;
        app.AddSystem(caretScrollFn).InStage(Stage.PreUpdate).RunIfResourceExists<UiLayoutContext>().Chain().Build();

        // Update: route mouse, keys, chars, write the buffer back.
        app.AddSystem(mouseFn).InStage(Stage.Update).Build();
        // Single-threaded: it uses the clipboard, which an OS backend ties to the main thread.
        app.AddSystem(keysFn).InStage(Stage.Update).Label(RouteKeysLabel).Chain().SingleThreaded().Build();
        app.AddSystem(charsFn).InStage(Stage.Update).Label(RouteCharsLabel).Chain().Build();
        app.AddSystem(writeBackFn).InStage(Stage.Update).Label(WriteBackLabel).Chain().Build();
        // After WriteBack so the wrapped glyph box tracks the just-edited text.
        app.AddSystem(sizeFn).InStage(Stage.Update).Chain().Build();
        app.AddSystem(clipFn).InStage(Stage.Update).Chain().Build();

        // Click-to-focus for an element that is its OWN editable target. A
        // UiTextField field can't use this — its hittable parts (frame, row,
        // overlays) are not the glyph, so they focus it through the per-part
        // observers that capture the glyph id. An element carrying EditableText
        // itself has no such indirection — the shape a remote UI builder makes:
        // one node with Text + EditableText, and no way to attach an observer.
        //
        // The same press also BLURS such a field when it lands anywhere else —
        // what every desktop toolkit does, and what the field's own window cannot
        // do for itself when its owner can't observe presses. Focus goes to 0;
        // a host that keeps a default keyboard sink reclaims it.
        //
        // UiTextField fields are excluded (TextFieldGeom): their hittable parts
        // are separate entities that re-focus the glyph through their own
        // observers, so a press on the field's own frame/row/overlay would blur
        // and refocus on the same press — and clicking away from one is the
        // owner's business.
        app.AddObserver<On<UiPointerDown>, ResMut<InputFocus>, ResMut<ActiveTextEdit>,
            Query<Data<EditableText>>, Query<Data<TextFieldGeom>>, Query<Data<UiKeepFocusOnClickAway>>,
            Query<Data<UiNoBlur>>, Query<Data<TinyEcs.Parent>>, UiMouse>(
            (trigger, focused, edit, editableQ, geomQ, stickyQ, noBlurQ, parentQ, mouse) =>
            {
                if (editableQ.Contains(trigger.EntityId))
                {
                    FocusAt(trigger.EntityId, trigger.Event.Position, isPress: true, mouse, focused.Value, edit.Value);
                    return;
                }

                // A press on a suggestion row (or inside one) completes the word in the
                // field that already holds focus; it must not blur it.
                if (PressKeepsFocus(trigger.EntityId, noBlurQ, parentQ))
                    return;

                BlurSelfEditable(focused.Value, editableQ, geomQ, stickyQ);
            });

        app.AddObserver<On<UiClick>, ResMut<InputFocus>, ResMut<ActiveTextEdit>, Query<Data<EditableText>>, UiMouse>((trigger, focused, edit, editableQ, mouse) =>
        {
            if (editableQ.Contains(trigger.EntityId))
                FocusAt(trigger.EntityId, trigger.Event.Position, isPress: false, mouse, focused.Value, edit.Value);
        });

        // ...and a press on no element at all (bare canvas, or another window of the program) blurs it the same way.
        app.AddSystem((Res<UiPointer> pointer, UiMouse mouse, Res<UiLayoutContext> ctx, Local<bool> prevDown, ResMut<InputFocus> focused,
                Query<Data<EditableText>> editableQ, Query<Data<TextFieldGeom>> geomQ, Query<Data<UiKeepFocusOnClickAway>> stickyQ) =>
            {
                var down = pointer.Value.Down;
                var edge = down && !prevDown.Value;
                prevDown.Value = down;
                if (ctx.Value.IsMouseOutside ? focused.Value.IsKeyboardElsewhere && mouse.Value.IsPressedOnce(MouseButton.Left) : edge && ctx.Value.PressedEntity == 0)
                    BlurSelfEditable(focused.Value, editableQ, geomQ, stickyQ);
            })
            .InStage(UiPlugin.UiStage).InSet(UiPlugin.PostLayoutSet)
            .RunIfResourceExists<UiLayoutContext>()
            .Build();
    }

    // Focuses a field, with the caret there: by a press, or by the tap of a finger, whose press may still become a swipe that scrolls. In the field that has the focus already, a finger is as a mouse.
    internal static void FocusAt(ulong field, System.Numerics.Vector2 at, bool isPress, UiMouse mouse, InputFocus focused, ActiveTextEdit edit)
    {
        var waitsForTap = mouse.IsFinger && focused.Entity != field;
        if (isPress == waitsForTap)
            return;
        focused.Entity = field;
        (edit.PendingClickEntity, edit.PendingClickX, edit.PendingClickY) = (field, at.X, at.Y);
    }

    private static void BlurSelfEditable(InputFocus focused, Query<Data<EditableText>> editableQ,
        Query<Data<TextFieldGeom>> geomQ, Query<Data<UiKeepFocusOnClickAway>> stickyQ)
    {
        var current = focused.Entity;
        if (current == 0 || !editableQ.Contains(current)
            || geomQ.Contains(current) || stickyQ.Contains(current))
            return;
        focused.Entity = 0;
    }

    /// <summary>Stage.Update labels, for hosts that feed the editor (a completion
    /// pick, a clipboard request) or stamp TextConsumed late.</summary>
    public const string RouteKeysLabel = "ui:text_route_keys";
    public const string RouteCharsLabel = "ui:text_route_chars";
    public const string WriteBackLabel = "ui:text_write_back";

    // No Changed<MaskedText> filter: a producer may mutate MaskedText.Value through
    // a random-access query Get, which does not bump the change tick. Only
    // password fields carry both Text + MaskedText, so the scan is effectively free.
    private static void SyncMaskedText(Query<Data<Text, MaskedText>> query)
    {
        foreach (var (ent, text, masked) in query)
        {
            var value = masked.Ref.Value ?? string.Empty;
            var current = text.Ref.Value ?? string.Empty;

            // The mask is always a uniform run of MaskChar, so length + char
            // identity proves equality without allocating the candidate string
            // — this scan is unconditional, so an unconditional write would hold
            // the UI relayout gate open forever.
            if (current.Length == value.Length)
            {
                var same = true;
                for (var i = 0; i < current.Length; i++)
                    if (current[i] != masked.Ref.MaskChar) { same = false; break; }
                if (same) continue;
            }

            text.Ref.Value = value.Length == 0
                ? string.Empty
                : new string(masked.Ref.MaskChar, value.Length);
            query.SetChanged<Text>(ent.Ref);
        }
    }

    // Blink the caret glyph for any TextCaret entity: "_" while its linked input
    // is focused and in the on-phase, otherwise empty so it occupies no width.
    private static void CaretBlink(Res<Time.Real> time, Res<InputFocus> focused, Query<Data<Text, TextCaret>> carets)
    {
        var on = (int)(time.Value.Total / CaretBlinkMs) % 2 == 0;
        var focusEnt = focused.Value.Entity;
        foreach (var (ent, text, caret) in carets)
        {
            var want = (caret.Ref.Target == focusEnt && on) ? "_" : string.Empty;
            if (text.Ref.Value == want) continue;
            text.Ref.Value = want;
            carets.SetChanged<Text>(ent.Ref);
        }
    }

    // The pressed element, or any ancestor of it, carries UiNoBlur. Walks Parent
    // upward because the owner tags the suggestion ROW, while the press lands on
    // whatever child (the label, a hover tint) the pointer hit. Bounded so a
    // malformed parent cycle can't hang the observer.
    private static bool PressKeepsFocus(ulong entity, Query<Data<UiNoBlur>> noBlur, Query<Data<TinyEcs.Parent>> parents)
    {
        var e = entity;
        for (var depth = 0; depth < 32 && e != 0; depth++)
        {
            if (noBlur.Contains(e)) return true;
            if (!parents.Contains(e)) return false;
            var (_, parent) = parents.Get(e);
            e = parent.Ref.Id;
        }
        return false;
    }

    // Mouse caret placement + drag-select. A press recorded by the field's
    // observer (PendingClick) sets the caret at the clicked glyph; holding +
    // moving extends the selection. localX is in the glyph's logical text space:
    // ComputedNode.Position, the mouse, and the handler's measured widths are
    // all logical px, so the glyph origin is just the frame's x + its border in the
    // layout + the content row's left offset.
    public static void RouteMouse(
        Res<MouseInput> mouse,
        Res<Time.Real> time,
        ResMut<ActiveTextEdit> edit,
        Res<SelfEditOverlay> selfEdit,
        Query<Data<ComputedNode>> computedQ,
        Query<Data<TextFieldGeom>> geomQ,
        Query<Data<Node>> nodeQ) => RouteMouse(mouse.Value, time, edit, selfEdit, computedQ, geomQ, (UiNodeScale?)null);

    private static void RouteMouse(
        MouseInput mouse,
        Res<Time.Real> time,
        ResMut<ActiveTextEdit> edit,
        Res<SelfEditOverlay> selfEdit,
        Query<Data<ComputedNode>> computedQ,
        Query<Data<TextFieldGeom>> geomQ,
        UiNodeScale? scale)
    {
        var a = edit.Value;
        var pos = mouse.Position * selfEdit.Value.MouseToLayout - selfEdit.Value.MouseOrigin;
        // Recorded whether or not a field is focused: the press that matters for a
        // seeded caret (see SeedClickFrames) lands BEFORE the field exists.
        if (mouse.IsPressedOnce(MouseButton.Left) && !selfEdit.Value.IsMouseOutside)
        {
            a.LastPressX = pos.X;
            a.LastPressY = pos.Y;
            a.LastPressTime = time.Value.Total;
            a.LastPressConsumed = false;
        }
        if (a.Entity == 0)
        {
            a.PendingClickEntity = 0;
            a.SeedClickFrames = 0;
            return;
        }

        // Text origin (top-left of the rendered glyphs) in layout units.
        // Multiline: a multiline field's frame is an absolute, contentless wrapper
        // that gets NO ComputedNode, so the frame path (below) dropped every click
        // — caret never moved, no drag-select. The glyph itself always renders, so
        // it has a ComputedNode whose Position is exactly the text's top-left, and
        // a real Y for mapping the click to the right wrapped line.
        // Single-line: keep the original frame + OffsetX path unchanged.
        float glyphLogicalX, glyphLogicalY;
        ComputedNode shown = default; // whose space these are in
        if (a.CustomMultiline)
        {
            if (!computedQ.TryGet(a.Entity, out var glyphRow)) { a.PendingClickEntity = 0; return; }
            var (_, glyphCn) = glyphRow;
            shown = glyphCn.Ref;
            glyphLogicalX = glyphCn.Ref.Position.X;
            glyphLogicalY = glyphCn.Ref.Position.Y;
        }
        else if (geomQ.TryGet(a.Entity, out var geomRow))
        {
            var (_, geom) = geomRow;
            if (!computedQ.TryGet(geom.Ref.Frame, out var frameRow)) { a.PendingClickEntity = 0; return; }
            var (_, frameCn) = frameRow;
            shown = frameCn.Ref;
            glyphLogicalX = frameCn.Ref.Position.X + (geom.Ref.OffsetX - geom.Ref.Scroll) * a.Scale;
            if (scale != null)
                glyphLogicalX += scale.BorderOf(geom.Ref.Frame).Left * scale.Boxes;
            glyphLogicalY = 0;
        }
        else if (selfEdit.Value.Active && selfEdit.Value.Entity == a.Entity)
        {
            // Self-editable node: no frame + content-row indirection to walk —
            // SelfEditOverlaySystem already resolved where the renderer draws the
            // glyphs, padding and cross-axis centring included.
            var so = selfEdit.Value;
            glyphLogicalX = so.TextX;
            glyphLogicalY = so.TextY;
            if (computedQ.TryGet(a.Entity, out var ownRow))
            {
                var (_, ownCn) = ownRow;
                shown = ownCn.Ref;
            }

            // Focus arrived by resource with a fresh press on record: if that press
            // fell inside this field's box, it IS the click — the node under the
            // cursor was swapped for this one before the press could be routed.
            if (a.SeedClickFrames > 0)
            {
                a.SeedClickFrames = 0;
                var last = shown.ToLocal(new(a.LastPressX, a.LastPressY));
                if (a.PendingClickEntity != a.Entity
                    && last.X >= so.ContentLeft && last.X <= so.ContentRight
                    && last.Y >= so.ContentTop && last.Y <= so.ContentBottom)
                {
                    a.PendingClickEntity = a.Entity;
                    a.PendingClickX = a.LastPressX;
                    a.PendingClickY = a.LastPressY;
                }
            }
        }
        else
        {
            a.PendingClickEntity = 0;
            // Geometry not resolved yet (the overlay binds a frame after focus): keep
            // the seed alive a little, drop it for a field that never gets one.
            if (a.SeedClickFrames > 0) a.SeedClickFrames--;
            return;
        }
        if (!a.Multiline || a.CustomMultiline) a.SeedClickFrames = 0;

        // stb maps the click via LayoutRow at this y; single-line is one row at
        // y=0, multiline needs the real row (line) the cursor was dropped on.
        float LocalY(float screenY) => a.Multiline ? screenY - glyphLogicalY : 0;

        if (!mouse.IsPressed(MouseButton.Left))
            a.MouseSelecting = false;

        if (a.PendingClickEntity == a.Entity)
        {
            a.PendingClickEntity = 0;
            a.LastPressConsumed = true;
            a.RowGoalX = null;
            var click = shown.ToLocal(new(a.PendingClickX, a.PendingClickY));
            TextEdit.Click(a, a.State, click.X - glyphLogicalX, LocalY(click.Y));
            switch (NextClickRank(a, time.Value.Total, mouse.DoubleClickDelta))
            {
                case 2:
                    // Double-click selects the word under the caret. Leave
                    // MouseSelecting false so the held second click doesn't fall
                    // into the drag branch below and collapse the word back to a
                    // caret.
                    SelectWordAt(a);
                    a.MouseSelecting = false;
                    break;
                case 3:
                    // Triple-click: single-line fields select the whole
                    // field, multiline select the line under the caret.
                    // Same MouseSelecting hygiene as the double.
                    SelectTripleAt(a);
                    a.MouseSelecting = false;
                    break;
                default:
                    a.MouseSelecting = true;
                    break;
            }
        }
        else if (a.MouseSelecting && mouse.IsPressed(MouseButton.Left))
        {
            a.RowGoalX = null;
            pos = shown.ToLocal(pos);
            TextEdit.Drag(a, a.State, pos.X - glyphLogicalX, LocalY(pos.Y));
        }
    }

    // Keep ActiveTextEdit pointed at the focused EditableText field: (re)load the
    // buffer when focus moves to a new field, resync if the field's text was
    // changed externally (e.g. ChatPlugin clears it on submit), clear when focus
    // leaves all editable fields.
    public static void SyncActiveEditor(
        Res<InputFocus> focused,
        ResMut<ActiveTextEdit> edit,
        Query<Data<Text>, Filter<With<EditableText>, Without<MaskedText>, Without<MultilineText>>> textQ,
        Query<Data<MaskedText>, Filter<With<EditableText>>> maskedQ,
        Query<Data<TextFont>, With<EditableText>> fontQ,
        Query<Data<MultilineText>, With<EditableText>> multiQ,
        Query<Data<EditableText, TextWrap>, Filter<Optional<TextWrap>>> flagQ,
        Res<SelfEditOverlay> selfEdit,
        Res<Time.Real> time)
    {
        var e = focused.Value.Entity;
        var a = edit.Value;

        bool isMulti = e != 0 && multiQ.Contains(e);
        bool isMasked = e != 0 && !isMulti && maskedQ.Contains(e);
        bool isPlain = e != 0 && !isMulti && !isMasked && textQ.Contains(e);
        // Focus is on nothing, or on something that is not (or no longer) an
        // editable field — its entity may have been despawned out from under us.
        // Unbind, buffer included: see ActiveTextEdit.Unbind.
        if (!isMulti && !isMasked && !isPlain) { a.Unbind(); return; }

        // A plain-Text field asking for the multi-line editor (the code-field
        // shape). Masked fields never qualify: a password has no lines.
        bool selfMulti = false, noWrap = false;
        if (isPlain && flagQ.TryGet(e, out var flagRow))
        {
            var (_, flag, wrap) = flagRow;
            selfMulti = flag.Ref.Multiline;
            noWrap = wrap.IsValid() && wrap.Ref.Kind != TextWrapKind.Words;
        }
        bool wantMulti = isMulti || selfMulti;
        // A self-editable field wraps at the width of its content box, as the layout
        // wraps it, so the row table the caret uses IS the rendered one. Re-read every
        // frame (the field can be resized by its owner) and fall back to "no wrap"
        // until the geometry pass has seen the field, which is what a code field asks
        // for anyway. Not at the width of its TEXT command: that is the widest row of
        // the text of a frame ago, and a word typed since would not fit in it.
        a.Wrap = null;
        a.WrapStyle = null;
        if (selfMulti)
        {
            var so = selfEdit.Value;
            var width = so.ContentRight - so.ContentLeft;
            a.Wrap = !noWrap && so.Active && so.Entity == e && width > 0 ? width + SelfEditGeometry.WidthMargin : int.MaxValue;
            a.WrapWidth = (int)a.Wrap;
        }

        string current;
        if (isMulti)
        {
            var (_, m) = multiQ.Get(e);
            current = m.Ref.Value ?? string.Empty; a.WrapWidth = m.Ref.WrapWidth;
            a.WrapStyle = m.Ref.Style;
            if (a.WrapStyle != null) a.ForgetRows();
        }
        else if (isMasked)
        {
            var (_, mt) = maskedQ.Get(e);
            current = mt.Ref.Value ?? string.Empty; a.MaskChar = mt.Ref.MaskChar;
        }
        else { var (_, t) = textQ.Get(e); current = t.Ref.Value ?? string.Empty; }

        bool newField = a.Entity != e;
        // `current` is already the real value for every path (masked reads
        // MaskedText.Value, not the rendered mask), so a plain buffer compare
        // detects external writes (a chat line cleared on submit).
        bool externallyChanged = !newField && !string.Equals(current, a.Value, StringComparison.Ordinal);
        // The owner can flip EditableText.Multiline on a field it already has; stb's
        // single-line mode is baked at Initialize, so treat it as a rebind.
        bool modeChanged = !newField && a.Multiline != wantMulti;

        if (newField || externallyChanged || modeChanged)
        {
            // Not when the program answers what was just typed.
            bool hold = externallyChanged && a.Followed == a.Caret;
            a.Entity = e;
            a.Masked = isMasked;
            a.Multiline = wantMulti;
            a.CustomMultiline = isMulti;
            ushort fid = a.DefaultFontId, fsize = 0;
            if (fontQ.TryGet(e, out var fontRow)) { var (_, f) = fontRow; fid = f.Ref.FontId; fsize = f.Ref.Size; }
            a.FontId = fid;
            a.FontSize = fsize;
            a.SetBuffer(current);
            a.State.Initialize(singleLine: !wantMulti);
            a.State.RowCountPerPage = ActiveTextEdit.RowsPerPage;
            a.State.Cursor = a.Buffer.Length;
            a.KeepHistory();
            a.Held = hold ? a.Caret : null;
            if (newField)
            {
                // A click that moves focus here must not pair with a click on the
                // previous field as a double — restart the click streak.
                a.LastClickTime = float.NegativeInfinity;
                a.ClickStreak = 0;
                a.HighSurrogate = '\0';
                // No press was routed to this field, yet one just happened: the caller
                // swapped the node under the cursor and focused the replacement by
                // resource. RouteMouse seats the caret from that press once the box
                // is known, instead of leaving it parked at the buffer end.
                a.SeedClickFrames = a.PendingClickEntity != e && !a.LastPressConsumed
                    && time.Value.Total - a.LastPressTime <= ActiveTextEdit.SeedClickWindowMs
                    ? ActiveTextEdit.SeedClickMaxFrames : 0;
            }
        }
        // The field's font can change while it stays focused (a chat line that
        // follows a font setting live); keep caret/selection measurement on it.
        else if (fontQ.TryGet(e, out var liveFontRow))
        {
            var (_, f) = liveFontRow;
            a.FontId = f.Ref.FontId;
            a.FontSize = f.Ref.Size;
        }
    }

    // The bound field's letters and lines are measured as the layout sets them. A MultilineText is drawn by its host,
    // in the font's own spacing.
    private static void SyncLayoutStyle(ResMut<ActiveTextEdit> edit, Res<UiScale> scale, Query<Data<TextSpacing>, Without<MultilineText>> spacings)
    {
        var a = edit.Value;
        a.Scale = MathF.Max(0.01f, scale.Value.Value);
        (a.LetterSpacing, a.LineSpacing) = (0, 0);
        if (spacings.TryGet(a.Entity, out var row))
        {
            var (_, spacing) = row;
            (a.LetterSpacing, a.LineSpacing) = (spacing.Ref.Letters * a.Scale, spacing.Ref.LineHeight * a.Scale);
        }
    }

    public static void RouteKeys(
        Commands commands,
        Res<KeyboardInput> kb,
        Res<Time.Real> time,
        ResMut<ActiveTextEdit> edit,
        Local<KeyRepeat> repeat,
        Res<TextCompletion> completion)
    {
        var a = edit.Value;
        var rep = repeat.Value;
        if (a.Entity == 0) { rep.Clear(); return; }
        // A field that takes focus mid-hold must not inherit the previous field's
        // armed repeat: the key that moved focus (a Tab out of a form, an Enter
        // that opened a window) is still physically down, and its next repeat tick
        // would fire into the field that just arrived.
        if (rep.Entity != a.Entity) { rep.Clear(); rep.Entity = a.Entity; }

        // The press edge, plus OS-cadence auto-repeat while the key stays held.
        // Typed characters repeat for free (the platform re-delivers text input per OS repeat,
        // and backends re-synthesize '\b' for a held Backspace); every key handled HERE
        // is read as a state edge instead, so without this it fires exactly once
        // per press and a held Enter / arrow / Delete does nothing.
        bool Edge(KeyCode k) => rep.Edge(kb.Value, time.Value.Total, k);

        bool shift = Modifier(kb.Value, KeyCode.LeftShift, KeyCode.RightShift);
        bool ctrl = !AltGr(kb.Value) && Modifier(kb.Value, KeyCode.LeftControl, KeyCode.RightControl);

        // They show the caret, also when it is at the end they go to. With Ctrl the last four do nothing.
        foreach (var key in ctrl ? s_caretKeys.AsSpan(0, 4) : s_caretKeys)
            if (kb.Value.IsPressedOnceRaw(key)) a.Held = a.Followed = null;

        if (ctrl)
        {
            // Latch the chord's letter for RouteChars (see the leak note there).
            foreach (var chord in s_chordKeys)
                if (kb.Value.IsPressedOnceRaw(chord) || kb.Value.IsPressedRaw(chord)) { a.ChordKey = chord; break; }

            if (kb.Value.IsPressedOnceRaw(KeyCode.A)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.TextStart); TextEdit.Key(a, a.State, TextEditKey.TextEnd, shift: true); }
            if (kb.Value.IsPressedOnceRaw(KeyCode.C)) DoCopy(a);
            if (kb.Value.IsPressedOnceRaw(KeyCode.X)) DoCut(a);
            if (kb.Value.IsPressedOnceRaw(KeyCode.V)) DoPaste(a);
            if (Edge(KeyCode.Z)) TextEdit.Key(a, a.State, shift ? TextEditKey.Redo : TextEditKey.Undo);
            // Ctrl+Y is the OTHER redo every Windows editor ships; Ctrl+Shift+Z is
            // the one this editor already had. Both, so neither muscle memory loses.
            if (Edge(KeyCode.Y)) TextEdit.Key(a, a.State, TextEditKey.Redo);
            // Word moves stop where VS Code's do (`foo.bar`: `bar`, `.`, `foo`).
            if (Edge(KeyCode.Left)) MoveCaret(a, WordLeft(a.Buffer, a.State.Cursor, false), shift);
            if (Edge(KeyCode.Right)) MoveCaret(a, WordRight(a.Buffer, a.State.Cursor, false), shift);
            // Ctrl+Home/End = document start/end (plain Home/End are per line).
            if (Edge(KeyCode.Home)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.TextStart, shift); }
            if (Edge(KeyCode.End)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.TextEnd, shift); }
            // Ctrl+Backspace / Ctrl+Delete: delete to the word boundary. No selection ->
            // extend one from the caret first; an existing selection is deleted as-is
            // (what every editor does). RouteChars drains the '\b' char while Ctrl is
            // down, so this cannot double-delete.
            if (Edge(KeyCode.Back))
            {
                a.RowGoalX = null;
                if (a.State.SelectStart == a.State.SelectEnd) SelectWordBackAt(a);
                TextEdit.Key(a, a.State, TextEditKey.Backspace);
            }
            if (Edge(KeyCode.Delete))
            {
                a.RowGoalX = null;
                if (a.State.SelectStart == a.State.SelectEnd)
                {
                    int c = a.State.Cursor;
                    SetSelection(a, c, WordRight(a.Buffer, c, true));
                }
                TextEdit.Key(a, a.State, TextEditKey.Delete);
            }
            // VS Code's line keys: Ctrl+Enter / Ctrl+Shift+Enter open a line below / above, Ctrl+Shift+K deletes the
            // line(s), Ctrl+L selects them, Ctrl+] / Ctrl+[ (in)dent them.
            if (a.Multiline)
            {
                if (Edge(KeyCode.Enter)) OpenLine(a, shift);
                if (Edge(KeyCode.K) && shift) DeleteLines(a);
                if (Edge(KeyCode.L)) SelectLines(a);
                if (Edge(KeyCode.OemCloseBrackets)) ShiftLines(a, false);
                if (Edge(KeyCode.OemOpenBrackets)) ShiftLines(a, true);
            }
            return;
        }

        if (Edge(KeyCode.Left)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.Left, shift); }
        if (Edge(KeyCode.Right)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.Right, shift); }
        if (Edge(KeyCode.Home))
        {
            a.RowGoalX = null;
            if (!(a.Multiline && SmartHome(a, shift))) TextEdit.Key(a, a.State, TextEditKey.LineStart, shift);
        }
        if (Edge(KeyCode.End)) { a.RowGoalX = null; TextEdit.Key(a, a.State, TextEditKey.LineEnd, shift); }
        if (Edge(KeyCode.Delete)) TextEdit.Key(a, a.State, TextEditKey.Delete);
        bool alt = Modifier(kb.Value, KeyCode.LeftAlt, KeyCode.RightAlt);
        // Multiline fields: arrows move between rows, Enter inserts a newline.
        // Enter newline comes from the key (not the char path): backends also
        // synthesize Enter as a TextInput '\r' (char 13), but RouteChars drops
        // '\r' so it doesn't double up here.
        if (a.Multiline)
        {
            // While a completion offer is live, Up/Down walk the SUGGESTIONS (wrapping)
            // instead of the rows, and Tab finishes whichever one is highlighted. The
            // list is short (its owner caps it), so Page* still move the caret.
            var items = CompletionLive(a, completion.Value);
            SyncCompletionSelection(a, items, completion.Value.Prefix);
            // Alt+Up / Down move the line(s), Shift+Alt+Up / Down copy them (VS Code).
            if (Edge(KeyCode.Up))
            {
                if (alt) { if (shift) CopyLines(a, false); else MoveLines(a, false); }
                else if (items != null) StepCompletion(a, items, -1);
                else MoveRows(a, -1, shift);
            }
            if (Edge(KeyCode.Down))
            {
                if (alt) { if (shift) CopyLines(a, true); else MoveLines(a, true); }
                else if (items != null) StepCompletion(a, items, 1);
                else MoveRows(a, 1, shift);
            }
            if (Edge(KeyCode.PageUp)) MoveRows(a, -ActiveTextEdit.RowsPerPage, shift);
            if (Edge(KeyCode.PageDown)) MoveRows(a, ActiveTextEdit.RowsPerPage, shift);
            // Shift+Enter is the same newline: a multiline field has no "submit", so there is no second meaning to
            // give it. The new line keeps the indent, one more after an opening bracket.
            if (Edge(KeyCode.Enter)) NewlineIndented(a);
            // Tab indents instead of moving focus — UiFocusPlugin consumed Tab for
            // the multiline field, so Tab navigation yields. Backends that deliver
            // Tab as char 9 (and Delete/Home/End as 127/2/3) are dropped by
            // ClassifyChar, so this can't double.
            // Over a selection across lines, Tab / Shift+Tab (in)dent every line.
            if (Edge(KeyCode.Tab))
            {
                if (shift) ShiftLines(a, true);
                else if (SpansLines(a)) ShiftLines(a, false);
                else if (!TryComplete(a, completion.Value, a.CompletionSelected)) Indent(a);
            }
        }
        else if (kb.Value.IsPressedOnceRaw(KeyCode.Enter))
            commands.Entity(a.Entity).EmitTrigger(new TextEditSubmit { Value = a.Buffer.ToString() }, propagate: true);
        // Backspace is handled in RouteChars (backends deliver it as the '\b'
        // text-input char); handling KeyCode.Back here too would double-delete.
    }

    // Finish the word in front of the caret with the item at <paramref name="index"/>,
    // plus a space so the next token starts clean. Returns false — the caller falls
    // through (Tab indents) — for every offer that no longer describes what is on
    // screen. <paramref name="index"/> is the highlighted suggestion: Tab passes
    // a.CompletionSelected (what Up/Down moved to), a mouse pick passes the clicked row.
    //
    // The prefix is re-checked against the BUFFER rather than trusted: the owner
    // publishes the offer off a caret snapshot it read one or more frames ago, and
    // between then and this keypress the player may have typed, deleted, clicked
    // elsewhere or closed the field. Without the check a stale offer would eat
    // whatever happens to sit before the caret now.
    //
    // ponytail: this APPENDS the item's remainder instead of replacing the typed
    // prefix, so the whole completion is one TextEdit.Paste — i.e. ONE undo record,
    // and a single Ctrl+Z puts the half-typed word back. Replacing would need a
    // delete + an insert (stb's combined MakeUndoReplace is private), which costs
    // two Ctrl+Z for one Tab. The visible price: a prefix typed in another case
    // keeps that case (`HEA` + `dmsg` -> `HEAdmsg`), which the scripting parser
    // folds anyway.
    public static bool TryComplete(ActiveTextEdit a, TextCompletion c, int index)
    {
        if (c == null || c.Entity != a.Entity || c.Items == null || c.Items.Length == 0)
            return false;
        // A selection means Tab is a re-indent gesture, not a completion — and
        // Paste would eat the selection before inserting.
        if (a.State.SelectStart != a.State.SelectEnd)
            return false;
        index = Math.Clamp(index, 0, c.Items.Length - 1);
        var prefix = c.Prefix;
        var item = c.Items[index];
        if (string.IsNullOrEmpty(prefix) || string.IsNullOrEmpty(item) || item.Length <= prefix.Length)
            return false;
        if (!item.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var cursor = a.State.Cursor;
        var at = cursor - prefix.Length;
        if (at < 0 || cursor > a.Buffer.Length)
            return false;
        for (var i = 0; i < prefix.Length; i++)
            if (char.ToLowerInvariant(a.Buffer[at + i]) != char.ToLowerInvariant(prefix[i]))
                return false;

        a.RowGoalX = null;
        TextEdit.Paste(a, a.State, (item.Substring(prefix.Length) + " ").AsSpan());
        return true;
    }

    // The live offer's items, or null when there is nothing to complete with: the offer
    // must name the focused field and carry at least one item. This is the single "is a
    // popup open for THIS field" test — Up/Down gate on it, and it is what a null means
    // "fall through to a normal row move / indent".
    private static string[]? CompletionLive(ActiveTextEdit a, TextCompletion c)
        => (c == null || c.Entity != a.Entity || c.Items == null || c.Items.Length == 0) ? null : c.Items;

    // Keep the highlighted index valid for the CURRENT offer. A new prefix starts a new
    // word, so the highlight goes back to the top (the "Tab-takes-the-first" default)
    // rather than pointing at an item that no longer matches. A shrinking list clamps
    // instead of wrapping, so an index that was valid a moment ago never overspans.
    private static void SyncCompletionSelection(ActiveTextEdit a, string[]? items, string prefix)
    {
        if (items != null)
        {
            if (prefix != a.CompletionPrefix)
            {
                a.CompletionPrefix = prefix;
                a.CompletionSelected = 0;
            }
            if (a.CompletionSelected >= items.Length) a.CompletionSelected = items.Length - 1;
            else if (a.CompletionSelected < 0) a.CompletionSelected = 0;
        }
        else if (a.CompletionPrefix.Length > 0)
        {
            a.CompletionPrefix = string.Empty;
            a.CompletionSelected = 0;
        }
    }

    // Move the highlight by one row, wrapping — the arrow-key navigation over the list.
    private static void StepCompletion(ActiveTextEdit a, string[] items, int delta)
    {
        var n = items.Length;
        a.CompletionSelected = (a.CompletionSelected + delta + n) % n;
    }

    /// <summary>A one-shot "insert item <paramref name="index"/>" from a click on a
    /// suggestion row, applied once per distinct <paramref name="seq"/>. The row
    /// carries UiNoBlur, so the field is still focused and the buffer live — the
    /// same re-validation as Tab keeps a stale pick from eating the caret.</summary>
    public static void ApplyCompletionPick(ActiveTextEdit a, TextCompletion offer, ulong entity, int index, int seq)
    {
        if (a.Entity == 0 || entity != a.Entity || seq == a.CompletionPickSeq)
            return;
        a.CompletionPickSeq = seq;
        _ = TryComplete(a, offer, index);
    }

    // The three clipboard operations as ONE code path, shared by the Ctrl+C/X/V key
    // handling and ApplyClipboardAction, so a context menu and the keyboard can
    // never disagree about what copy / cut / paste do.
    public static void DoCopy(ActiveTextEdit a)
    {
        var s = Selected(a);
        RecordCopy(a, s);
        if (s.Length > 0) a.Clipboard = s;
    }

    public static void DoCut(ActiveTextEdit a)
    {
        var s = Selected(a);
        RecordCopy(a, s);
        if (s.Length > 0)
        {
            a.Clipboard = s;
            TextEdit.Cut(a, a.State);
        }
    }

    public static void DoPaste(ActiveTextEdit a)
    {
        var paste = NormalizePaste(a.Clipboard, a.Multiline);
        if (paste.Length > 0) TextEdit.Paste(a, a.State, paste.AsSpan());
    }

    public enum ClipboardAction { Copy = 0, Cut = 1, Paste = 2 }

    /// <summary>A one-shot copy / cut / paste request for the field
    /// <paramref name="entity"/> (a context menu), applied once per distinct
    /// <paramref name="seq"/>; rejected once focus has moved on — a menu left open
    /// across a blur must not paste into whatever took focus.</summary>
    public static void ApplyClipboardAction(ActiveTextEdit a, ulong entity, ClipboardAction action, int seq)
    {
        if (a.Entity == 0 || entity != a.Entity || seq == a.ClipboardActionSeq)
            return;
        a.ClipboardActionSeq = seq;
        switch (action)
        {
            case ClipboardAction.Copy: DoCopy(a); break;
            case ClipboardAction.Cut: DoCut(a); break;
            case ClipboardAction.Paste: DoPaste(a); break;
        }
    }

    // Tab: indent to the NEXT tab stop, as one undo step.
    //
    // Two things a fixed four-space insert got wrong, both of which show up the
    // moment a code editor is actually used:
    //  - It ignored the column. Tab from column 2 landed on column 6, not 4, so
    //    nothing a player tabbed ever lined up with anything else — the whole
    //    point of pressing Tab.
    //  - Four separate TextEdit.InputChar calls are four separate undo records, so
    //    Ctrl+Z ate the indent one space at a time (four undos per Tab).
    // TextEdit.Paste fixes both: one MakeUndoInsert for the whole run, and it
    // deletes the selection first (Tab over a selection replaces it, as here).
    private static void Indent(ActiveTextEdit a)
    {
        // The caret ends up at the selection's START once Paste deletes it, so the
        // stop is measured from there, not from wherever the drag happened to end.
        int at = a.State.SelectStart == a.State.SelectEnd
            ? a.State.Cursor
            : Math.Min(a.State.SelectStart, a.State.SelectEnd);
        int column = at - LineStart(a, at);
        int count = TabSpaces - column % TabSpaces;
        TextEdit.Paste(a, a.State, s_tabRun.AsSpan(0, count));
    }

    // ── VS Code's line editing (multiline fields) ──
    // Each edit is ONE replace of a buffer range through stb (so undo restores it), then the caret and selection are
    // put where VS Code leaves them.

    // Index of the '\n' that closes the BUFFER line holding `index` (or the buffer's end).
    private static int LineEnd(ActiveTextEdit a, int index)
    {
        int len = a.Buffer.Length, i = Math.Clamp(index, 0, len);
        while (i < len && a.Buffer[i] != '\n') ++i;
        return i;
    }

    // Leading spaces of the line starting at `ls`.
    private static int IndentAt(ActiveTextEdit a, int ls)
    {
        int n = 0;
        for (int i = Math.Min(ls, a.Buffer.Length); i < a.Buffer.Length && a.Buffer[i] == ' '; i++) n++;
        return n;
    }

    // (anchor, end, cursor). stb leaves stale equal bounds when nothing is selected: the caret then.
    private static (int Anchor, int End, int Cursor) SelState(ActiveTextEdit a)
    {
        int c = a.State.Cursor;
        return a.State.SelectStart == a.State.SelectEnd ? (c, c, c) : (a.State.SelectStart, a.State.SelectEnd, c);
    }

    // The selection's (low, high) bounds; the caret twice when nothing is selected.
    private static (int Lo, int Hi) Selection(ActiveTextEdit a)
    {
        var (anchor, end, _) = SelState(a);
        return (Math.Min(anchor, end), Math.Max(anchor, end));
    }

    // A selection that crosses a line break.
    private static bool SpansLines(ActiveTextEdit a)
    {
        var (s0, s1) = Selection(a);
        for (int i = Math.Min(s0, a.Buffer.Length); i < Math.Min(s1, a.Buffer.Length); i++)
            if (a.Buffer[i] == '\n') return true;
        return false;
    }

    // The lines the caret or selection touches: (start of the first, end of the last, its '\n' excluded). A selection
    // ending at column 0 leaves that line out, as VS Code does.
    private static (int Start, int End) LineBlock(ActiveTextEdit a)
    {
        var (s0, s1) = Selection(a);
        int last = s1 > s0 && s1 == LineStart(a, s1) ? s1 - 1 : s1;
        return (LineStart(a, s0), LineEnd(a, last));
    }

    private static string Slice(ActiveTextEdit a, int start, int end) => a.Buffer.ToString(start, end - start);

    // `buffer[start..end]` becomes `with`, one undo step; the caret lands after it.
    private static void ReplaceRange(ActiveTextEdit a, int start, int end, string with)
    {
        a.RowGoalX = null;
        TextEdit.Replace(a, a.State, start, end, with);
    }

    private static void SetSelection(ActiveTextEdit a, int anchor, int cursor)
    {
        int len = a.Buffer.Length;
        a.State.SelectStart = Math.Min(anchor, len);
        a.State.SelectEnd = a.State.Cursor = Math.Min(cursor, len);
    }

    // Moves the selection / caret by `by` chars (the text under it moved).
    private static void OffsetSelection(ActiveTextEdit a, (int Anchor, int End, int Cursor) sel, int by)
    {
        static int At(int p, int by) => Math.Max(0, p + by);
        SetSelection(a, At(sel.Anchor, by), At(sel.End, by));
        a.State.Cursor = Math.Min(At(sel.Cursor, by), a.Buffer.Length);
    }

    private static string Spaces(int n) => new(' ', Math.Max(0, n));

    // The closer of a bracket that opens a block.
    private static char? Closer(char c) => c switch { '{' => '}', '[' => ']', '(' => ')', _ => null };

    // The last non-space char of buffer[from..to], or null.
    private static char? LastNonSpace(ActiveTextEdit a, int from, int to)
    {
        for (int i = to - 1; i >= from; i--)
            if (a.Buffer[i] != ' ') return a.Buffer[i];
        return null;
    }

    // Enter: a new line at the current line's indent; after `{` / `[` / `(` one level deeper, and with the matching
    // closer right after the caret, that closer goes to its own line below.
    private static void NewlineIndented(ActiveTextEdit a)
    {
        var (s0, s1) = Selection(a);
        int ls = LineStart(a, s0);
        int indent = Math.Min(IndentAt(a, ls), s0 - ls);
        var run = "\n" + Spaces(indent);
        if (LastNonSpace(a, ls, s0) is { } opener && Closer(opener) is { } close)
        {
            run += Spaces(TabSpaces);
            int caret = s0 + run.Length;
            if (s1 < a.Buffer.Length && a.Buffer[s1] == close) run += "\n" + Spaces(indent);
            ReplaceRange(a, s0, s1, run);
            SetSelection(a, caret, caret);
            return;
        }
        ReplaceRange(a, s0, s1, run);
    }

    // Ctrl+Enter: a new line below the caret's line (Ctrl+Shift+Enter: above), at its indent.
    private static void OpenLine(ActiveTextEdit a, bool above)
    {
        int ls = LineStart(a, a.State.Cursor), le = LineEnd(a, a.State.Cursor);
        int indent = Math.Min(IndentAt(a, ls), le - ls);
        if (above)
        {
            ReplaceRange(a, ls, ls, Spaces(indent) + "\n");
            SetSelection(a, ls + indent, ls + indent);
        }
        else
        {
            bool deeper = LastNonSpace(a, ls, le) is { } c && Closer(c) != null;
            var run = "\n" + Spaces(indent + (deeper ? TabSpaces : 0));
            ReplaceRange(a, le, le, run);
            SetSelection(a, le + run.Length, le + run.Length);
        }
    }

    // Ctrl+Shift+K: deletes the line(s), their line break with them.
    private static void DeleteLines(ActiveTextEdit a)
    {
        var (bs, be) = LineBlock(a);
        var (start, end) = be < a.Buffer.Length ? (bs, be + 1) : (Math.Max(0, bs - 1), be);
        ReplaceRange(a, start, end, "");
        int caret = LineStart(a, start);
        SetSelection(a, caret, caret);
    }

    // Ctrl+L: selects the caret's line, its break included; again, the next line too.
    private static void SelectLines(ActiveTextEdit a)
    {
        var (s0, s1) = Selection(a);
        SetSelection(a, LineStart(a, s0), Math.Min(LineEnd(a, s1) + 1, a.Buffer.Length));
    }

    // Alt+Up / Down: swaps the line(s) with the line above / below.
    private static void MoveLines(ActiveTextEdit a, bool down)
    {
        var (bs, be) = LineBlock(a);
        var sel = SelState(a);
        if (down)
        {
            if (be >= a.Buffer.Length) return;
            int ne = LineEnd(a, be + 1);
            ReplaceRange(a, bs, ne, Slice(a, be + 1, ne) + "\n" + Slice(a, bs, be));
            OffsetSelection(a, sel, ne - be);
        }
        else
        {
            if (bs == 0) return;
            int ps = LineStart(a, bs - 1);
            ReplaceRange(a, ps, be, Slice(a, bs, be) + "\n" + Slice(a, ps, bs - 1));
            OffsetSelection(a, sel, -(bs - ps));
        }
    }

    // Shift+Alt+Up / Down: duplicates the line(s) above / below; the selection rides the copy.
    private static void CopyLines(ActiveTextEdit a, bool down)
    {
        var (bs, be) = LineBlock(a);
        var sel = SelState(a);
        var block = Slice(a, bs, be);
        if (down)
        {
            ReplaceRange(a, be, be, "\n" + block);
            OffsetSelection(a, sel, block.Length + 1);
        }
        else
        {
            ReplaceRange(a, bs, bs, block + "\n");
            OffsetSelection(a, sel, 0);
        }
    }

    // Indents (one tab stop of spaces, blank lines skipped) or outdents (up to one tab stop of leading spaces) every
    // line of the block; the caret and selection stay on their text.
    private static void ShiftLines(ActiveTextEdit a, bool @out)
    {
        var (bs, be) = LineBlock(a);
        // (line start, chars added (+) / removed (-) at it)
        var lines = new List<(int Start, int D)>();
        for (int ls = bs; ; )
        {
            int le = LineEnd(a, ls);
            int lead = Math.Min(IndentAt(a, ls), le - ls);
            int d = @out ? -Math.Min(lead, TabSpaces) : le == ls ? 0 : TabSpaces;
            lines.Add((ls, d));
            if (le >= be) break;
            ls = le + 1;
        }
        if (lines.TrueForAll(l => l.D == 0)) return;
        var run = new System.Text.StringBuilder(be - bs + lines.Count * TabSpaces);
        for (int i = 0; i < lines.Count; i++)
        {
            var (ls, d) = lines[i];
            if (i > 0) run.Append('\n');
            run.Append(' ', Math.Max(d, 0));
            run.Append(a.Buffer, ls + Math.Max(-d, 0), LineEnd(a, ls) - ls - Math.Max(-d, 0));
        }
        var (sAnchor, sEnd, sCursor) = SelState(a);
        bool hasSelection = sAnchor != sEnd;
        int Map(int p)
        {
            int delta = 0;
            foreach (var (ls, d) in lines)
            {
                if (p < ls || (p == ls && d > 0 && hasSelection)) break;
                delta += d < 0 ? Math.Max(d, -(p - ls)) : d;
            }
            return Math.Max(0, p + delta);
        }
        int anchor = Map(sAnchor), end = Map(sEnd), cursor = Map(sCursor);
        ReplaceRange(a, bs, be, run.ToString());
        SetSelection(a, anchor, end);
        a.State.Cursor = Math.Min(cursor, a.Buffer.Length);
    }

    // Home on a code line: to its first non-space char, again to column 0. False (plain Home) on a wrapped
    // continuation row, which has no indent of its own.
    private static bool SmartHome(ActiveTextEdit a, bool shift)
    {
        int c = Math.Min(a.State.Cursor, a.Buffer.Length);
        int ls = LineStart(a, c);
        foreach (var r in a.TextRows)
            if (r.Start > ls && r.Start <= c && r.Start < a.Buffer.Length && a.Buffer[r.Start - 1] != '\n')
                return false;
        int first = ls + Math.Min(IndentAt(a, ls), LineEnd(a, ls) - ls);
        int target = c == first ? ls : first;
        int anchor = shift && a.State.SelectStart != a.State.SelectEnd ? a.State.SelectStart : shift ? c : target;
        SetSelection(a, anchor, target);
        return true;
    }

    // The caret to `to`; with Shift the selection follows it from its anchor.
    private static void MoveCaret(ActiveTextEdit a, int to, bool shift)
    {
        a.RowGoalX = null;
        var (anchor, _, _) = SelState(a);
        SetSelection(a, shift ? anchor : to, to);
    }

    // VS Code's default `editor.wordSeparators`: a run of them is a word of its own.
    private const string WordSeparators = "`~!@#$%^&*()-=+[{]}\\|;:'\",.<>/?";

    private enum CharClass { Newline, Space, Separator, Word }

    private static CharClass ClassOf(char c) => c == '\n' ? CharClass.Newline
        : char.IsWhiteSpace(c) ? CharClass.Space
        : WordSeparators.Contains(c) ? CharClass.Separator
        : CharClass.Word;

    // Where Ctrl+Left (`delete` false) / Ctrl+Backspace (`delete` true) stop, from `c`, as VS Code: at a line start,
    // just over the line break; else over the spaces, then one run of word chars or of separators. Deleting, 2+
    // spaces before the caret go alone (VS Code's whitespace heuristic), and nothing past the line start is taken.
    public static int WordLeft(System.Text.StringBuilder buf, int c, bool delete)
    {
        c = Math.Clamp(c, 0, buf.Length);
        if (c == 0) return 0;
        if (buf[c - 1] == '\n') return c - 1;
        int i = c;
        while (i > 0 && ClassOf(buf[i - 1]) == CharClass.Space) i--;
        if ((delete && c - i >= 2) || i == 0 || buf[i - 1] == '\n') return i;
        var run = ClassOf(buf[i - 1]);
        while (i > 0 && ClassOf(buf[i - 1]) == run) i--;
        return i;
    }

    // Ctrl+Right / Ctrl+Delete: WordLeft mirrored (to the END of the next word).
    public static int WordRight(System.Text.StringBuilder buf, int c, bool delete)
    {
        int len = buf.Length;
        c = Math.Clamp(c, 0, len);
        if (c == len) return len;
        if (buf[c] == '\n') return c + 1;
        int i = c;
        while (i < len && ClassOf(buf[i]) == CharClass.Space) i++;
        if ((delete && i - c >= 2) || i == len || buf[i] == '\n') return i;
        var run = ClassOf(buf[i]);
        while (i < len && ClassOf(buf[i]) == run) i++;
        return i;
    }

    // Index just past the '\n' that opens the BUFFER line holding `index` (0 on the
    // first line). Buffer lines, not wrapped rows: an indent belongs to the line the
    // text was typed on, and a wrapped continuation row has no indent of its own.
    private static int LineStart(ActiveTextEdit a, int index)
    {
        int i = Math.Clamp(index, 0, a.Buffer.Length);
        while (i > 0 && a.Buffer[i - 1] != '\n') --i;
        return i;
    }

    private static readonly char[] s_tabRun = new string(' ', TabSpaces).ToCharArray();

    // Vertical caret movement by whole rows, column preserved.
    //
    // Not TextEdit.Key(Up/Down): stb's vertical walk has a hole at the very END
    // of the buffer — its find-char-pos shortcut reports the row as the LAST
    // row's start and the goal x as 0 (upstream stb_textedit.h does the same),
    // so the first Up right after typing moves to column 0 of the line you are
    // ON instead of the line above. In a code editor that is the most common
    // Up there is. The row table makes the correct move small, and it is the
    // same table LayoutRow feeds stb for clicks, so the two cannot disagree.
    public static void MoveRows(ActiveTextEdit a, int delta, bool shift)
    {
        var rows = a.TextRows;
        if (rows.Count == 0) return;
        var (row, _) = a.RowAt(a.State.Cursor);
        // Latch the goal x on the first of a run of vertical moves so walking
        // through short lines and back out keeps the original column.
        a.RowGoalX ??= a.CaretXY(a.State.Cursor).X;
        var target = Math.Clamp(row + delta, 0, rows.Count - 1);
        var cursor = a.IndexForX(target, a.RowGoalX.Value);
        if (shift)
        {
            if (a.State.SelectStart == a.State.SelectEnd) a.State.SelectStart = a.State.Cursor;
            a.State.SelectEnd = cursor;
        }
        else
        {
            a.State.SelectStart = a.State.SelectEnd = cursor;
        }
        a.State.Cursor = cursor;
    }

    // Is a modifier down THIS frame? Must accept the press edge as well as the
    // held state: IsPressed is "in the last two snapshots", so a chord whose
    // modifier and main key first appear in the SAME polled frame (a quick
    // Ctrl+C, or any tap while the frame time is long) would read ctrl=false and
    // the shortcut would silently vanish.
    private static bool Modifier(KeyboardInput kb, KeyCode left, KeyCode right)
        => Down(kb, left) || Down(kb, right);

    private static bool Down(KeyboardInput kb, KeyCode key)
        => kb.IsPressedRaw(key) || kb.IsPressedOnceRaw(key);

    // AltGr composes real characters ('@', '€', 'à' on an italian/german layout)
    // and reports as Ctrl + RIGHT Alt, so while it is down Ctrl is NOT a shortcut
    // modifier — otherwise AltGr+a fires select-all instead of typing the char.
    //
    // RIGHT Alt only. Treating either Alt as AltGr makes a LEFT Alt that reads
    // down silently kill every Ctrl chord (Ctrl+A/C/X/V/Z stop working with no
    // feedback at all), and a left Alt can read down without the user holding it:
    // a backend that never clears its held-key cache on focus loss keeps an Alt
    // whose key-up went to the window switcher latched. KeyboardInput masks keys
    // stranded that way, and this is the second guard: left Alt is never AltGr.
    private static bool AltGr(KeyboardInput kb) => Down(kb, KeyCode.RightAlt);

    private static readonly KeyCode[] s_caretKeys =
    {
        KeyCode.Left, KeyCode.Right, KeyCode.Home, KeyCode.End, KeyCode.Up, KeyCode.Down, KeyCode.PageUp, KeyCode.PageDown,
    };

    // Keys RouteKeys claims as Ctrl chords. Latched in ActiveTextEdit.ChordKey so
    // RouteChars can drop the chord's composed text for as long as the letter is
    // physically down.
    private static readonly KeyCode[] s_chordKeys =
    {
        KeyCode.A, KeyCode.C, KeyCode.X, KeyCode.V, KeyCode.Y, KeyCode.Z, KeyCode.Left, KeyCode.Right,
        KeyCode.K, KeyCode.L, KeyCode.OemOpenBrackets, KeyCode.OemCloseBrackets,
    };

    // Is the key down this frame, or was it down last frame? One frame of grace
    // (IsReleased) so the auto-repeat char that arrives in the same poll as the
    // key's release is still covered.
    private static bool DownOrJustReleased(KeyboardInput kb, KeyCode key)
        => kb.IsPressedRaw(key) || kb.IsPressedOnceRaw(key) || kb.IsReleasedRaw(key);

    public static void RouteChars(
        EventReader<CharInput> reader,
        Res<KeyboardInput> kb,
        ResMut<ActiveTextEdit> edit)
    {
        // A handler claimed this frame's key press (a hotkey bound to a letter,
        // KeyboardInput.ConsumeText) — swallow the composed text so the bound key
        // doesn't also type into the focused field.
        if (kb.Value.TextConsumed)
            return;

        var a = edit.Value;
        // Before the focus check: the latch must expire even while no field holds
        // focus, or a chord that ran as focus was leaving stays armed forever and
        // eats the first char the next field receives.
        if (a.ChordKey != KeyCode.None && !DownOrJustReleased(kb.Value, a.ChordKey))
            a.ChordKey = KeyCode.None;
        if (a.Entity == 0) return;

        // A Ctrl chord must never TYPE into the field, only act on it. Two
        // distinct leaks, both seen as junk replacing a Ctrl+A selection:
        //  1. text delivered while Ctrl is HELD (most platforms drop the control char for
        //     Ctrl+letter, but not every platform/layout does, and Ctrl+Space is
        //     a plain 0x20). AltGr (Ctrl + right Alt) is excluded — it composes
        //     real characters.
        //  2. the chord's letter held past the Ctrl RELEASE: a backend that lifts
        //     its text-input suppression the instant Ctrl goes up delivers the
        //     key's auto-repeat as a literal char — the 'v' of a Ctrl+V typed
        //     into the field it was supposed to paste into.
        bool ctrl = !AltGr(kb.Value) && Modifier(kb.Value, KeyCode.LeftControl, KeyCode.RightControl);
        if (ctrl || a.ChordKey != KeyCode.None)
            return;

        foreach (var ev in reader.Read())
        {
            var ch = ev.Value;
            // An emoji is two chars and one undo step. A half without the other is no character.
            var high = a.HighSurrogate;
            a.HighSurrogate = char.IsHighSurrogate(ch) ? ch : '\0';
            if (char.IsSurrogate(ch))
            {
                if (high != '\0' && char.IsLowSurrogate(ch)) TextEdit.Paste(a, a.State, [high, ch]);
                continue;
            }
            switch (ClassifyChar(ch, a.Multiline))
            {
                case TextCharAction.Backspace: TextEdit.Key(a, a.State, TextEditKey.Backspace); break;
                case TextCharAction.Newline: TextEdit.InputChar(a, a.State, '\n'); break;
                case TextCharAction.Insert: TextEdit.InputChar(a, a.State, ch); break;
                // Drop: '\r', a newline in a single-line field, and other control chars.
            }
        }
    }

    // Clipboard text → what may be inserted. TextEdit.Paste inserts the span
    // verbatim, and the OS clipboard hands back CRLF on Windows — including for
    // text this very editor copied — so a raw '\r' would land in the buffer as a
    // glyph and ride into the field's Text. Single-line fields then flatten: a
    // newline is never legal there — the clipboard can hold anything, a login box
    // cannot.
    public static string NormalizePaste(string text, bool multiline)
    {
        var s = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        return multiline ? s : s.Replace('\n', ' ');
    }

    public enum TextCharAction { Drop, Insert, Backspace, Newline }

    // Classify a TextInput char into an edit action. The control-char rules are
    // parity-sensitive (and a past defect source):
    //   '\b' -> backspace; '\r' -> dropped (Enter already inserts the newline via
    //   KeyCode.Enter, and pasted "\r\n" must not double up); '\n' -> newline only in
    //   multiline fields; other control chars (< space, 127 = Home/End/Tab/Delete
    //   synthesized as text input by some backends) are dropped; everything else inserts.
    public static TextCharAction ClassifyChar(char ch, bool multiline)
    {
        if (ch == '\b') return TextCharAction.Backspace;
        if (ch == '\r') return TextCharAction.Drop;
        if (ch == '\n') return multiline ? TextCharAction.Newline : TextCharAction.Drop;
        if (ch < ' ' || ch == (char)127) return TextCharAction.Drop;
        return TextCharAction.Insert;
    }

    // Push the edited buffer back into the field's Text (plain), MaskedText
    // (SyncMaskedText then mirrors the mask chars into Text for the renderer) or
    // MultilineText.
    public static void WriteBack(
        Commands commands,
        ResMut<ActiveTextEdit> edit,
        Query<Data<Text>, Filter<With<EditableText>, Without<MaskedText>, Without<MultilineText>>> textQ,
        Query<Data<MaskedText>, Filter<With<EditableText>>> maskedQ,
        Query<Data<MultilineText>, With<EditableText>> multiQ,
        Query<Data<ReadOnlyText>> readOnlyQ,
        Query<Data<TextLimit>> limitQ)
    {
        var a = edit.Value;
        if (a.Entity == 0) return;

        // Nothing was edited, and the program set another text since SyncActiveEditor, which takes it next frame.
        string? shown = null;
        if (a.CustomMultiline) { if (multiQ.TryGet(a.Entity, out var row)) { var (_, m) = row; shown = m.Ref.Value ?? string.Empty; } }
        else if (a.Masked) { if (maskedQ.TryGet(a.Entity, out var row)) { var (_, mt) = row; shown = mt.Ref.Value ?? string.Empty; } }
        else if (textQ.TryGet(a.Entity, out var row)) { var (_, t) = row; shown = t.Ref.Value ?? string.Empty; }
        if (!a.Edited && shown != a.KeptText) return;

        var value = a.Value;
        if (limitQ.TryGet(a.Entity, out var limitRow))
        {
            var (_, limit) = limitRow;
            var (kept, caret) = limit.Ref.ApplyAt(value, a.State.Cursor);
            if (!string.Equals(kept, value, StringComparison.Ordinal))
            {
                a.Revert(kept);
                a.State.Cursor = a.State.SelectStart = a.State.SelectEnd = caret;
                value = kept;
            }
        }
        // Nothing was edited, or the limit refused all of it.
        if (!a.Edited) return;
        // Read-only: undo whatever the keys did to the buffer, keep caret + selection.
        if (readOnlyQ.Contains(a.Entity) && textQ.TryGet(a.Entity, out var roRow))
        {
            var (_, rt) = roRow;
            var text = rt.Ref.Value ?? string.Empty;
            if (!string.Equals(text, value, StringComparison.Ordinal))
                a.Revert(text);
            a.KeepHistory();
            return;
        }
        a.KeepHistory();
        if (a.CustomMultiline)
        {
            if (multiQ.TryGet(a.Entity, out var multiRow))
            {
                var (_, m) = multiRow;
                if (!string.Equals(m.Ref.Value, value, StringComparison.Ordinal))
                {
                    m.Ref.Value = value;
                    Changed(commands, a.Entity, value);
                }
            }
        }
        else if (a.Masked)
        {
            if (maskedQ.TryGet(a.Entity, out var maskedRow))
            {
                var (_, mt) = maskedRow;
                if (!string.Equals(mt.Ref.Value, value, StringComparison.Ordinal))
                {
                    mt.Ref.Value = value;
                    Changed(commands, a.Entity, value);
                }
            }
        }
        else if (textQ.TryGet(a.Entity, out var textRow))
        {
            var (_, t) = textRow;
            if (!string.Equals(t.Ref.Value, value, StringComparison.Ordinal))
            {
                t.Ref.Value = value;
                textQ.SetChanged<Text>(a.Entity);
                Changed(commands, a.Entity, value);
            }
        }
    }

    private static void Changed(Commands commands, ulong entity, string value)
        => commands.Entity(entity).EmitTrigger(new TextEditChanged { Value = value }, propagate: true);

    // A single-line field whose text outgrows its clipping frame: slide the text
    // row left just enough to keep the caret inside (the overlays ride the row);
    // every other field sits at its start. Only for frames that clip: sliding
    // under an unclipped frame would draw the head of the text left of the box.
    private const float FollowMargin = 2f;

    public static void FollowCaret(Res<ActiveTextEdit> edit, Query<Data<TextFieldGeom>> geoms, Query<Data<Node>> nodes, Query<Data<ComputedNode>> computed)
        => FollowCaret(edit, geoms, nodes, computed, null);

    private static void FollowCaret(
        Res<ActiveTextEdit> edit,
        Query<Data<TextFieldGeom>> geoms,
        Query<Data<Node>> nodes,
        Query<Data<ComputedNode>> computed,
        UiNodeScale? boxes)
    {
        var a = edit.Value;
        a.RowMoves = false;
        if (a.Held != a.Caret) a.Held = null;
        foreach (var (ent, geom) in geoms)
        {
            ref var g = ref geom.Ref;
            if (g.Row == 0 || !nodes.TryGet(g.Row, out var rowRow))
                continue;
            var (_, rowNode) = rowRow;

            // The row of a wrapped field, the one that keeps its place in the flow, moves up. In a frame that
            // scrolls it stays: SelfEditCaretScroll scrolls the frame.
            bool wrapped = rowNode.Ref.RelativeInsets;
            float want = 0f;
            if (ent.Ref == a.Entity && a.CustomMultiline == wrapped && !rowNode.Ref.Clips
                && nodes.TryGet(g.Frame, out var frameRow) && computed.TryGet(g.Frame, out var frameCnRow))
            {
                var (_, frameNode) = frameRow;
                var (_, frameCn) = frameCnRow;
                // Symmetric inset: the text keeps the same gap on the right as on the left.
                // The row's place is in the pixels of the styles, the caret's in layout units.
                float s = a.Scale;
                var border = boxes?.BorderOf(g.Frame) ?? default;
                var inset = boxes?.ContentInsetsOf(g.Frame) ?? default;
                float visible = frameCn.Ref.Size.X / s - border.Left - border.Right - 2f * g.RowLeft;
                if (wrapped)
                {
                    var (_, caretY) = a.CaretXY(a.State.Cursor);
                    var (inkTop, inkHeight, _) = a.CaretMetrics();
                    (caretY, inkHeight) = ((caretY + inkTop) / s, inkHeight / s);
                    visible = frameCn.Ref.Size.Y / s - inset.Top - inset.Bottom;
                    if (frameNode.Ref.Clips && !frameNode.Ref.ScrollsY && visible >= inkHeight)
                    {
                        want = g.Scroll;
                        bool follow = a.Held != a.Caret;
                        if (follow && caretY + inkHeight - want > visible - FollowMargin)
                            want = caretY + inkHeight - visible + FollowMargin;
                        if (follow && caretY - want < FollowMargin)
                            want = caretY - FollowMargin;
                        want = Math.Clamp(want, 0f, MathF.Max(0f, a.RowTop(a.TextRows.Count) / s - visible));
                    }
                }
                else if (frameNode.Ref.Clips && visible > 0f)
                {
                    float caretX = a.CaretXY(a.State.Cursor).X / s;
                    float textW = a.CaretXY(a.Buffer.Length).X / s;
                    want = g.Scroll;
                    if (caretX - want > visible - FollowMargin)
                        want = caretX - visible + FollowMargin;
                    if (caretX - want < 0f)
                        want = caretX;
                    want = Math.Clamp(want, 0f, MathF.Max(0f, textW + FollowMargin - visible));
                }
            }
            if (want == g.Scroll)
                continue;
            g.Scroll = want;
            a.RowMoves |= wrapped && ent.Ref == a.Entity;
            if (wrapped) rowNode.Ref.Top = Val.Px(-want);
            else rowNode.Ref.Left = Val.Px(g.RowLeft - want);
            nodes.SetChanged<Node>(g.Row);
        }
    }

    public static void PositionOverlays(
        Res<ActiveTextEdit> edit,
        Res<Time.Real> time,
        Query<Data<Node, TextEditCaret>> carets,
        Query<Data<Node, TextEditSelection>> selections,
        Query<Data<MultilineText>> multiGlyphs)
    {
        var a = edit.Value;
        bool on = CaretOn(time.Value.Total, a.CaretBlinkHold);
        int s0 = Math.Min(a.State.SelectStart, a.State.SelectEnd);
        int s1 = Math.Max(a.State.SelectStart, a.State.SelectEnd);

        foreach (var (ent, node, caret) in carets)
        {
            // Multiline: the host draws the caret in-content (so it scrolls/clips
            // with the text); the overlay node serves single-line.
            if (caret.Ref.Target != a.Entity || a.Entity == 0 || a.CustomMultiline)
            {
                if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; carets.SetChanged<Node>(ent.Ref); }
                continue;
            }
            var (cx, cy) = CaretAt(a.State.Cursor);
            float caretX = cx + caret.Ref.OffsetX;
            if (caret.Ref.MaxX > 0 && caretX > caret.Ref.MaxX)
            {
                if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; carets.SetChanged<Node>(ent.Ref); }
                continue;
            }
            // Size the bar to the glyph ink (cap-top to descender), not the full
            // font cell — the cell's top leading made the caret overshoot above the
            // text. Sit it on the ink at the line's natural top (cy + ink top),
            // matching the glyphs (drawn at their natural origin) and the multiline
            // path below. cy = 0 for single-line.
            var (caretInkTop, caretH) = Ink();
            float caretY = cy + caretInkTop + caret.Ref.OffsetY;
            if (caret.Ref.MaxY > 0)
            {
                if (caretY >= caret.Ref.MaxY)
                {
                    if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; carets.SetChanged<Node>(ent.Ref); }
                    continue;
                }
                caretH = MathF.Min(caretH, caret.Ref.MaxY - caretY);
            }
            var caretDisplay = on ? Display.Flex : Display.None;
            if (node.Ref.Display != caretDisplay
                || node.Ref.Left.Type != ValType.Px || node.Ref.Left.Value != caretX
                || node.Ref.Top.Type != ValType.Px || node.Ref.Top.Value != caretY
                || node.Ref.Height.Type != ValType.Px || node.Ref.Height.Value != caretH)
            {
                node.Ref.Display = caretDisplay;
                node.Ref.Left = Val.Px(caretX);
                node.Ref.Top = Val.Px(caretY);
                node.Ref.Height = Val.Px(caretH);
                carets.SetChanged<Node>(ent.Ref);
            }
        }

        foreach (var (ent, node, sel) in selections)
        {
            // Multiline: the host draws the selection in-content (per-row rects,
            // range stamped below) — the single overlay node only serves
            // single-line / masked fields. Hide it for multiline.
            if (sel.Ref.Target != a.Entity || a.Entity == 0 || s0 == s1 || a.CustomMultiline)
            {
                if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; selections.SetChanged<Node>(ent.Ref); }
                continue;
            }
            var (x0, y0) = CaretAt(s0);
            var (x1, _) = CaretAt(s1);
            float selLeft = x0 + sel.Ref.OffsetX;
            float selRight = x1 + sel.Ref.OffsetX;
            if (sel.Ref.MaxX > 0)
            {
                selRight = MathF.Min(selRight, sel.Ref.MaxX);
                if (selLeft >= selRight)
                {
                    if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; selections.SetChanged<Node>(ent.Ref); }
                    continue;
                }
            }
            // Sit the highlight on the same ink band as the glyphs/caret, at the
            // line's natural top (single-line: y0 = 0, box top = row top).
            var (selInkTop, selInkH) = Ink();
            float selTop = y0 + selInkTop + sel.Ref.OffsetY;
            float selH = selInkH;
            if (sel.Ref.MaxY > 0)
            {
                if (selTop >= sel.Ref.MaxY)
                {
                    if (node.Ref.Display != Display.None) { node.Ref.Display = Display.None; selections.SetChanged<Node>(ent.Ref); }
                    continue;
                }
                selH = MathF.Min(selInkH, sel.Ref.MaxY - selTop);
            }
            float selW = MathF.Max(1, selRight - selLeft);
            if (node.Ref.Display != Display.Flex
                || node.Ref.Height.Type != ValType.Px || node.Ref.Height.Value != selH
                || node.Ref.Left.Type != ValType.Px || node.Ref.Left.Value != selLeft
                || node.Ref.Top.Type != ValType.Px || node.Ref.Top.Value != selTop
                || node.Ref.Width.Type != ValType.Px || node.Ref.Width.Value != selW)
            {
                node.Ref.Display = Display.Flex;
                node.Ref.Height = Val.Px(selH);
                node.Ref.Left = Val.Px(selLeft);
                node.Ref.Top = Val.Px(selTop);
                node.Ref.Width = Val.Px(selW);
                selections.SetChanged<Node>(ent.Ref);
            }
        }

        // Multiline: stamp the selection range + caret onto the focused field's
        // MultilineText so the host paints them in-content (scroll/clip safe);
        // clear on every other multiline field. Plain fields, no layout mark.
        foreach (var (ent, multi) in multiGlyphs)
        {
            ref var m = ref multi.Ref;
            bool focused = ent.Ref == a.Entity && a.CustomMultiline;
            bool selActive = focused && s0 != s1;
            m.SelStart = selActive ? s0 : -1;
            m.SelEnd = selActive ? s1 : -1;
            if (focused)
            {
                var (cx, cy) = CaretAt(a.State.Cursor);
                // Size the caret to the font's glyph ink (cap-top to descender),
                // not the full line cell — the line cell has top leading that made
                // the bar overshoot above the text.
                var (caretTop, caretH) = Ink();
                m.CaretOn = on;
                m.CaretX = cx;
                m.CaretY = cy + caretTop;
                m.CaretH = caretH;
            }
            else
            {
                m.CaretOn = false;
            }
        }

        // For nodes and hosts: in the pixels of the styles, which the layout scales.
        (float X, float Y) CaretAt(int index)
        {
            var (x, y) = a.CaretXY(index);
            return (x / a.Scale, y / a.Scale);
        }
        (float Top, float Height) Ink()
        {
            var (top, height, _) = a.CaretMetrics();
            return (top / a.Scale, height / a.Scale);
        }
    }

    // Size each multiline field's wrapped glyph box to its content so it grows as
    // lines are added (caret Top maps within it) and whatever sits below it stays
    // correct. Runs for all multiline fields, not just the focused one.
    public static void SizeMultilineGlyphs(Query<Data<Node, TextFont, MultilineText>> q, Res<ActiveTextEdit> edit)
    {
        var measurer = edit.Value.Measurer;
        var scale = edit.Value.Scale;
        var rows = edit.Value.SizeRows;
        foreach (var (ent, node, font, multi) in q)
        {
            var size = ActiveTextEdit.LayoutSizeOf(font.Ref.Size, scale);
            rows.Clear();
            var value = multi.Ref.Value ?? string.Empty;
            measurer.WrapRows(value, font.Ref.FontId, size, 0, multi.Ref.WrapWidth * scale, multi.Ref.Style, rows);
            float total = 0;
            foreach (var ln in rows)
                total += ln.Height > 0 ? ln.Height : size;
            // The wrap may have no row for the empty line after a last '\n'; the caret does.
            if (value.EndsWith('\n') && rows is not [.., { Count: 0 }]) total += measurer.LineHeight(font.Ref.FontId, size);
            float wantH = Math.Max(total, size) / scale;
            float wantW = multi.Ref.WrapWidth;
            if (node.Ref.Height.Type != ValType.Px || node.Ref.Height.Value != wantH
                || node.Ref.Width.Type != ValType.Px || node.Ref.Width.Value != wantW)
            {
                node.Ref.Height = Val.Px(wantH);
                node.Ref.Width = Val.Px(wantW);
                q.SetChanged<Node>(ent.Ref);
            }
        }
    }

    // A self-editable MULTILINE field (the code-field shape) clips its own box.
    //
    // The renderer paints the whole run of a text command, past the node's box, so a code field
    // whose buffer is taller than its node — or whose lines are longer than it, which
    // TextWrap.None makes the normal case, and TextWrap.None is mandatory for the
    // caret maths — paints its overflow straight over whatever is drawn after it: the
    // rows past the pane land on the window underneath and a long line runs out the side
    // of the window. Nothing else stops it. The layout only emits a scissor for a node that
    // asks for one, and a field's ancestors are ordinary flow boxes; the editors
    // that look right are the ones that happen to sit in an Overflow.Scroll body.
    //
    // Only when the owner left Overflow at its default: a field that asked for Scroll
    // keeps it (that is a container, and the engine clips those already).
    public static void ClipEditorContent(
        Query<Data<Node, EditableText>,
            Filter<With<Text>, Without<MultilineText>, Without<TextFieldGeom>>> q)
    {
        foreach (var (ent, node, flag) in q)
        {
            if (!flag.Ref.Multiline || node.Ref.Clips) continue;
            node.Ref.Overflow = Overflow.Clip;
            q.SetChanged<Node>(ent.Ref);
        }
    }

    // Extend the selection back from the caret to the word boundary
    // (Ctrl+Backspace, no prior selection). One group per press, VS Code style:
    // a run of spaces/tabs before the caret selects the whole run (the next press
    // takes the previous word); a NEWLINE never groups — the walk stops at the
    // nearest '\n' and each press deletes exactly one, so blank lines merge one
    // at a time instead of vanishing at once; a word char selects the word back
    // to its start but not the space before it. The library's MoveWordLeft walk
    // eats whitespace (all of it) AND the whole previous word in a single press,
    // which is why this lives here instead.
    // Orientation mirrors the library's WordLeft|Shift result (SelectStart = old
    // cursor, SelectEnd = the boundary), so the following Backspace sees exactly
    // what the key path used to see.
    public static void SelectWordBackAt(ActiveTextEdit a)
    {
        int c = Math.Clamp(a.State.Cursor, 0, a.Buffer.Length);
        int start = WordLeft(a.Buffer, c, true);
        a.State.SelectStart = c;
        a.State.SelectEnd = start;
        a.State.Cursor = start;
    }

    // Expand the selection to the whitespace-delimited word containing the
    // caret (double-click select-word). Classic text-box intent: a
    // click that lands on whitespace (or an empty buffer) selects nothing. Reads
    // the real Buffer chars, so it works for masked/multiline fields too
    // (newline counts as whitespace, so a word never spans lines).
    public static void SelectWordAt(ActiveTextEdit a)
    {
        var buf = a.Buffer;
        int len = buf.Length;
        int c = Math.Clamp(a.State.Cursor, 0, len);

        // Anchor on the char under the caret; if the caret landed just past a
        // word (on the following whitespace / buffer end) but a word char
        // precedes it, anchor on that preceding char instead.
        int anchor = c;
        if (anchor >= len || char.IsWhiteSpace(buf[anchor]))
        {
            if (c > 0 && !char.IsWhiteSpace(buf[c - 1])) anchor = c - 1;
            else return;
        }

        int start = anchor;
        while (start > 0 && !char.IsWhiteSpace(buf[start - 1])) --start;
        int end = anchor + 1;
        while (end < len && !char.IsWhiteSpace(buf[end])) ++end;

        a.State.SelectStart = start;
        a.State.SelectEnd = end;
        a.State.Cursor = end;
    }

    // Rank this press single (1) / double (2) / triple (3) off the consecutive-
    // press streak: a press lands within the double-click window of the
    // previous one and continues the streak, otherwise it starts a fresh one.
    // A 4th press inside the window restarts at 1 so it behaves as a fresh
    // single (which clears the select-all via Click above) instead of chaining
    // into yet another triple.
    public static int NextClickRank(ActiveTextEdit a, float nowMs, float doubleClickMs = 300f)
    {
        bool isFollowUp = nowMs - a.LastClickTime <= doubleClickMs;
        a.LastClickTime = nowMs;
        a.ClickStreak = isFollowUp ? a.ClickStreak + 1 : 1;
        int rank = a.ClickStreak;
        if (rank > 3) { a.ClickStreak = 1; rank = 1; }
        return rank;
    }

    // Triple-click selection. Single-line: the whole field (that IS the whole
    // word/message). Multiline: the \n-delimited line containing the caret,
    // standard-editor behavior (Notepad / VS Code) — the trailing newline is NOT
    // included, so a following Delete removes the line's text but keeps the
    // empty line. Wrapped paragraphs count as one logical line (the \n in the
    // buffer, not the visual wrap).
    public static void SelectTripleAt(ActiveTextEdit a)
    {
        var buf = a.Buffer.ToString();
        int len = buf.Length;
        int c = Math.Clamp(a.State.Cursor, 0, len);
        if (!a.Multiline)
        {
            a.State.SelectStart = 0;
            a.State.SelectEnd = len;
            a.State.Cursor = len;
            return;
        }

        int start = c > 0 ? buf.LastIndexOf('\n', c - 1) + 1 : 0;
        int end = buf.IndexOf('\n', c);
        if (end < 0) end = len;

        a.State.SelectStart = start;
        a.State.SelectEnd = end;
        a.State.Cursor = end;
    }

    // Stamp what a Ctrl+C / Ctrl+X gesture actually took, empty selections
    // included — that is the case worth reporting. See ActiveTextEdit.CopyAttempts.
    public static void RecordCopy(ActiveTextEdit a, string copied)
    {
        a.CopyAttempts++;
        a.CopyChars = copied.Length;
        var lines = copied.Length == 0 ? 0 : 1;
        foreach (var ch in copied)
            if (ch == '\n') ++lines;
        a.CopyLines = lines;
    }

    public static string Selected(ActiveTextEdit a)
    {
        int s0 = Math.Min(a.State.SelectStart, a.State.SelectEnd);
        int s1 = Math.Max(a.State.SelectStart, a.State.SelectEnd);
        if (s0 == s1) return string.Empty;
        return a.Buffer.ToString(s0, s1 - s0);
    }
}
