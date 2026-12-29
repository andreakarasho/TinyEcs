using System.Numerics;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI;

public sealed class UiPlugin : IPlugin
{
	public ITextMeasurer? TextMeasurer;
	public Vector2 LogicalSize = new(1280, 720);
	/// Unused: the layout engine grows as the tree does.
	public int MaxElements = 8192;

	/// The UI's frame, after Stage.PostUpdate: its steps are the sets below, in this order, with a
	/// sync point (<see cref="ApplyDeferred"/>) between each, so a step sees what the one before
	/// it queued (MarkupPlugin puts its own two steps first).
	public static readonly Stage UiStage = Stage.Custom("Ui");
	public static readonly SystemSet PreLayoutSet = new("ui:pre-layout");
	public static readonly SystemSet LayoutSet = new("ui:layout");
	/// UiPickCache refresh against the fresh layout, before PostLayoutSet.
	public static readonly SystemSet PickPostLayoutSet = new("ui:pick-post-layout");
	public static readonly SystemSet PostLayoutSet = new("ui:post-layout");
	public static readonly SystemSet RenderSet = new("ui:render");
	/// UiPickCache refresh for the frame's gestures: after input (Stage.First,
	/// where hosts feed UiPointer), before PreUpdate.
	public static readonly Stage UiPickPreGestureStage = Stage.Custom("UiPickPreGesture");
	/// The input is fed, no system of Stage.First has run.
	private static readonly Stage s_pointerScaleStage = Stage.Custom("UiPointerScale");

	public void Build(App app)
	{
		var measurer = TextMeasurer ?? new SimpleTextMeasurer();

		var engine = new TaffyLayout(new Dimensions(LogicalSize.X, LogicalSize.Y), measurer);

		app.AddPlugin(new TimePlugin());

		app.AddResource(new UiScale());
		app.AddResource(new UiTextMeasure { Measurer = measurer });
		app.AddResource(new UiSurface { LogicalSize = LogicalSize, PhysicalSize = LogicalSize });
		app.AddResource(new UiPointer());
		app.AddResource(new UiRenderCommands());
		app.AddResource(new UiLayoutContext { Engine = engine });
		app.AddResource(new UiTextureRegistry());
		app.AddResource(new UiFontRegistry());
		app.AddResource(new UiGestureGate());

		app.AddStage(UiStage).After(Stage.PostUpdate).Before(Stage.Last);
		ChainWithSyncPoints(app, PreLayoutSet, LayoutSet, PickPostLayoutSet, PostLayoutSet, RenderSet);

		app.AddSystem((Res<UiPointer> p, ResMut<UiLayoutContext> c, Query<Data<Interaction>> q) =>
			InteractionSystem.PreLayout(p, c, q))
			.InStage(UiStage).InSet(PreLayoutSet).SingleThreaded().Build();

		app.AddSystem((Res<UiSurface> s, Res<UiScale> scale, ResMut<UiLayoutContext> c,
			Res<Time.Real> time,
			Res<UiPointer> pointer,
			Query<Data<Node>, Without<TinyEcs.Parent>> roots,
			UiLayoutQueries q,
			UiLayoutChanged changed,
			Query<Data<ScrollPosition>> scrolls,
			Local<HashSet<ulong>> liveIds,
			Local<List<ulong>> pruneBuf,
			Query<Data<TinyEcs.Parent>> parents,
			Local<LayoutCache> cache,
			ResMut<SystemProfiler> prof) =>
			LayoutSystem.Run(s, scale, c, time, pointer, roots, q, changed, scrolls, liveIds, pruneBuf, parents, cache, prof.Value))
			.InStage(UiStage).InSet(LayoutSet).SingleThreaded().Build();

		// After the solve. Its inserts flush at the sync point after LayoutSet, so the pick sees new
		// elements this frame.
		app.AddSystem((Commands cmd, ResMut<UiLayoutContext> c,
			Query<Data<ComputedNode>> computed,
			Query<Data<UiContainsByBounds>> bounds,
			Query<Data<TinyEcs.Parent>> parents,
			Query<Data<UiModal>> modals,
			Query<Data<Node>, Filter<Without<ComputedNode>>> neverSeen,
			Local<InteractionSystem.ComputedScratch> scratch) =>
			{
				InteractionSystem.WriteComputedNodes(cmd, c, computed, bounds, parents, neverSeen, scratch);
				InteractionSystem.FindClosedModals(c.Value, modals);
			})
			.InStage(UiStage).InSet(LayoutSet).Chain().SingleThreaded().Build();

		app.AddPlugin(new UiPickCachePlugin());

		// Systems may set UiScale at any time: the gestures of the frame go by the scale its mouse was fed at.
		app.AddStage(s_pointerScaleStage).After(Input.InputPlugin.FeedStage).Before(Stage.First);
		app.AddSystem((Res<UiScale> scale, ResMut<UiLayoutContext> c) => LatchPointerScale(scale.Value, c.Value))
			.InStage(s_pointerScaleStage).SingleThreaded().Build();
		// A host that feeds in Stage.First: a new factor means it did so with the scale there is now.
		app.AddSystem((Res<UiScale> scale, ResMut<UiLayoutContext> c) =>
		{
			if (c.Value.MouseToLayout != c.Value.PointerFactor)
				LatchPointerScale(scale.Value, c.Value);
		}).InStage(UiPickPreGestureStage).SingleThreaded().Build();

		app.AddSystem((Commands cmd, ResMut<UiPointer> p, ResMut<UiLayoutContext> c,
			Res<Time.Real> time,
			Query<Data<Interaction>> q,
			Query<Data<RelativeCursorPosition>> relCursor,
			Query<Data<InteractionDisabled>> disabled,
			Query<Data<Hovered>> hovered,
			Query<Data<Pressed>> pressed,
			UiGesturePick pick) =>
			InteractionSystem.PostLayout(cmd, p, c, time, q, relCursor, disabled, hovered, pressed, pick))
			.InStage(UiStage).InSet(PostLayoutSet).SingleThreaded().Build();

		app.AddSystem((Commands cmd, Res<UiPointer> p, Res<UiLayoutContext> c, Res<Time.Real> time,
			Local<InteractionSystem.HoverIntentState> state,
			Query<Data<UiHoverIntent>> intents) =>
			InteractionSystem.HoverIntent(cmd, p, c, time, state, intents))
			.InStage(UiStage).InSet(PostLayoutSet).Chain().SingleThreaded().Build();

		app.AddSystem((Res<UiLayoutContext> c, ResMut<UiRenderCommands> o) =>
			RenderSystem.Publish(c, o))
			.InStage(UiStage).InSet(RenderSet).SingleThreaded().Build();

		// Structural edits the Changed<T> gate cannot see. A tick only exists
		// while the component does, so REMOVING one (or despawning its entity)
		// leaves nothing to mark — yet the element, its rect, its border must
		// disappear from the tree. Same for (re)parenting: it moves an existing
		// Node between subtrees without touching any layout value. Each marks its
		// entity; LayoutSystem re-walks the root(s) it is and was under.
		// What waits for a pointer is hit whatever it paints, as every node of Bevy is.
		app.RequireComponent<UiPickable, UiCustom>();
		app.RequireComponent<Button, UiPickable>();
		app.RequireComponent<Widgets.Checkbox, UiPickable>();
		app.RequireComponent<Widgets.RadioButton, UiPickable>();
		app.RequireComponent<Widgets.Slider, UiPickable>();
		app.RequireComponent<Widgets.ListItem, UiPickable>();
		app.RequireComponent<Widgets.Tab, UiPickable>();
		app.RequireComponent<Widgets.MenuButton, UiPickable>();
		app.RequireComponent<Widgets.MenuItem, UiPickable>();
		app.RequireComponent<TextInput, UiPickable>();
		app.RequireComponent<UiHoverTint, UiPickable>();

		DirtyOn<OnRemove<Node>>(app);
		DirtyOn<OnInsert<TinyEcs.Parent>>(app);
		DirtyOn<OnRemove<TinyEcs.Parent>>(app);
		DirtyOn<OnRemove<BackgroundColor>>(app);
		DirtyOn<OnRemove<BorderColor>>(app);
		DirtyOn<OnRemove<BorderRadius>>(app);
		DirtyOn<OnRemove<UiImage>>(app);
		DirtyOn<OnRemove<Text>>(app);
		DirtyOn<OnRemove<TextFont>>(app);
		DirtyOn<OnRemove<TextColor>>(app);
		DirtyOn<OnRemove<TextWrap>>(app);
		DirtyOn<OnRemove<ZIndex>>(app);
		DirtyOn<OnRemove<GlobalZIndex>>(app);
		DirtyOn<OnRemove<BoxShadow>>(app);
		DirtyOn<OnRemove<UiCustom>>(app);
		DirtyOn<OnRemove<ScrollPosition>>(app);
		// Only ever replaced whole, so an insert is the change: no Changed<T> probe per frame for these.
		DirtyOn<OnInsert<BackdropBlur>>(app);
		DirtyOn<OnRemove<BackdropBlur>>(app);
		DirtyOn<OnInsert<GridTemplate>>(app);
		DirtyOn<OnRemove<GridTemplate>>(app);
		DirtyOn<OnInsert<GridPlacement>>(app);
		DirtyOn<OnRemove<GridPlacement>>(app);
		DirtyOn<OnInsert<GridPlacementNames>>(app);
		DirtyOn<OnRemove<GridPlacementNames>>(app);
		DirtyOn<OnInsert<Outline>>(app);
		DirtyOn<OnRemove<Outline>>(app);
		DirtyOn<OnRemove<UiTransform>>(app);
		DirtyOn<OnInsert<UiTargetCamera>>(app);
		DirtyOn<OnRemove<UiTargetCamera>>(app);
		DirtyOn<OnInsert<GhostNode>>(app);
		DirtyOn<OnRemove<GhostNode>>(app);
		DirtyOn<OnRemove<Visibility>>(app);
		DirtyOn<OnInsert<BorderGradient>>(app);
		DirtyOn<OnRemove<BorderGradient>>(app);
		DirtyOn<OnInsert<UiGradient>>(app);
		DirtyOn<OnRemove<UiGradient>>(app);
		DirtyOn<OnInsert<TextJustify>>(app);
		DirtyOn<OnRemove<TextJustify>>(app);
		DirtyOn<OnInsert<TextSpacing>>(app);
		DirtyOn<OnRemove<TextSpacing>>(app);
		DirtyOn<OnInsert<UiSizedByContent>>(app);
		DirtyOn<OnRemove<UiSizedByContent>>(app);
		DirtyOn<OnInsert<ClipToParent>>(app);
		DirtyOn<OnRemove<ClipToParent>>(app);
	}

	private static void LatchPointerScale(UiScale scale, UiLayoutContext context)
		=> (context.PointerScale, context.PointerFactor) = (LayoutSystem.Usable(scale), context.MouseToLayout);

	private static void DirtyOn<TTrigger>(App app) where TTrigger : ITrigger, IEntityTrigger
		=> app.AddObserver<TTrigger, ResMut<UiLayoutContext>>((t, ctx) => ctx.Value.DirtyEntities.Add(t.EntityId));

	/// <summary>Orders <paramref name="sets"/> in <see cref="UiStage"/> with a sync point between each pair.</summary>
	public static void ChainWithSyncPoints(App app, params SystemSet[] sets)
	{
		app.ConfigureSets(sets).Chain();
		for (var i = 1; i < sets.Length; i++)
			app.AddSystem(new ApplyDeferred()).InStage(UiStage).After(sets[i - 1]).Before(sets[i]).Build();
	}
}
