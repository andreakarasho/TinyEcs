using System.Numerics;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI;

public sealed class UiPlugin : IPlugin
{
	public ITextMeasurer? TextMeasurer;
	public Vector2 LogicalSize = new(1280, 720);
	/// Unused: the layout engine grows as the tree does.
	public int MaxElements = 8192;

	public static readonly Stage UiPreLayoutStage  = Stage.Custom("UiPreLayout");
	public static readonly Stage UiLayoutStage     = Stage.Custom("UiLayout");
	public static readonly Stage UiPostLayoutStage = Stage.Custom("UiPostLayout");
	public static readonly Stage UiRenderStage     = Stage.Custom("UiRender");
	/// UiPickCache refresh for the frame's gestures: after input (Stage.First,
	/// where hosts feed UiPointer), before PreUpdate.
	public static readonly Stage UiPickPreGestureStage = Stage.Custom("UiPickPreGesture");
	/// UiPickCache refresh against the fresh layout, before UiPostLayout.
	public static readonly Stage UiPickPostLayoutStage = Stage.Custom("UiPickPostLayout");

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
		app.AddResource(new UiClayContext { Engine = engine });
		app.AddResource(new UiTextureRegistry());
		app.AddResource(new UiFontRegistry());
		app.AddResource(new UiGestureGate());

		app.AddStage(UiPreLayoutStage).After(Stage.PreUpdate).Before(UiLayoutStage);
		app.AddStage(UiLayoutStage).After(Stage.Update);
		app.AddStage(UiPostLayoutStage).After(UiLayoutStage);
		app.AddStage(UiRenderStage).After(UiPostLayoutStage).Before(Stage.Last);

		app.AddSystem((Res<UiPointer> p, ResMut<UiClayContext> c, Query<Data<Interaction>> q) =>
			InteractionSystem.PreLayout(p, c, q))
			.InStage(UiPreLayoutStage).SingleThreaded().Build();

		app.AddSystem((Res<UiSurface> s, Res<UiScale> scale, ResMut<UiClayContext> c,
			Res<Time> time,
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
			.InStage(UiLayoutStage).SingleThreaded().Build();

		// Declaration order within UiLayoutStage: after the solve. Its inserts
		// flush with the stage, so the pick below sees new elements this frame.
		app.AddSystem((Commands cmd, ResMut<UiClayContext> c,
			Query<Data<ComputedNode>> computed,
			Query<Data<UiContainsByBounds>> bounds,
			Query<Data<TinyEcs.Parent>> parents,
			Local<InteractionSystem.ComputedScratch> scratch) =>
			InteractionSystem.WriteComputedNodes(cmd, c, computed, bounds, parents, scratch))
			.InStage(UiLayoutStage).SingleThreaded().Build();

		app.AddPlugin(new UiPickCachePlugin());

		app.AddSystem((Commands cmd, ResMut<UiPointer> p, ResMut<UiClayContext> c,
			Res<Time> time,
			Query<Data<Interaction>> q,
			Query<Data<RelativeCursorPosition>> relCursor,
			Query<Data<InteractionDisabled>> disabled,
			Query<Data<Hovered>> hovered,
			Query<Data<Pressed>> pressed,
			UiGesturePick pick) =>
			InteractionSystem.PostLayout(cmd, p, c, time, q, relCursor, disabled, hovered, pressed, pick))
			.InStage(UiPostLayoutStage).SingleThreaded().Build();

		app.AddSystem((Commands cmd, Res<UiPointer> p, Res<UiClayContext> c, Res<Time> time,
			Local<InteractionSystem.HoverIntentState> state,
			Query<Data<UiHoverIntent>> intents) =>
			InteractionSystem.HoverIntent(cmd, p, c, time, state, intents))
			.InStage(UiPostLayoutStage).SingleThreaded().Build();

		app.AddSystem((Res<UiClayContext> c, ResMut<UiRenderCommands> o) =>
			RenderSystem.Publish(c, o))
			.InStage(UiRenderStage).SingleThreaded().Build();

		// Structural edits the Changed<T> gate cannot see. A tick only exists
		// while the component does, so REMOVING one (or despawning its entity)
		// leaves nothing to mark — yet the element, its rect, its border must
		// disappear from the tree. Same for (re)parenting: it moves an existing
		// Node between subtrees without touching any layout value. Each marks its
		// entity; LayoutSystem re-walks the root(s) it is and was under.
		app.AddObserver<OnAdd<UiPickable>, Commands, Query<Data<UiCustom>>>((t, commands, customs) =>
		{
			if (!customs.Contains(t.EntityId))
				commands.Entity(t.EntityId).Insert(new UiCustom());
		});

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
		DirtyOn<OnInsert<UiGradient>>(app);
		DirtyOn<OnRemove<UiGradient>>(app);
		DirtyOn<OnInsert<TextJustify>>(app);
		DirtyOn<OnRemove<TextJustify>>(app);
		DirtyOn<OnInsert<TextSpacing>>(app);
		DirtyOn<OnRemove<TextSpacing>>(app);
		DirtyOn<OnInsert<UiSizedByContent>>(app);
		DirtyOn<OnRemove<UiSizedByContent>>(app);
	}

	private static void DirtyOn<TTrigger>(App app) where TTrigger : ITrigger, IEntityTrigger
		=> app.AddObserver<TTrigger, ResMut<UiClayContext>>((t, ctx) => ctx.Value.DirtyEntities.Add(t.EntityId));
}
