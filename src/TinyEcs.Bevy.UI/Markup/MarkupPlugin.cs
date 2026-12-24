using TinyEcs.Bevy.UI.Widgets;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>The markup systems (<see cref="MarkupDocuments"/>). Add after <see cref="UiPlugin"/> and
/// <see cref="UiWidgetsPlugin"/>.</summary>
public sealed class MarkupPlugin : IPlugin
{
	/// <summary>Reads the pages' files and asks the pages just loaded for their content, so a page opened in an earlier
	/// step shows filled this frame. First of <see cref="UiPlugin.UiStage"/>.</summary>
	public static readonly SystemSet LoadSet = new("ui:markup-load");
	/// <summary>Writes the pages to their entities, before <see cref="UiPlugin.PreLayoutSet"/>.</summary>
	public static readonly SystemSet SyncSet = new("ui:markup-sync");

	public void Build(App app)
	{
		if (!app.HasResource<MarkupDocuments>())
			app.AddResource(new MarkupDocuments());
		UiPlugin.ChainWithSyncPoints(app, LoadSet, SyncSet, UiPlugin.PreLayoutSet);

		app.AddSystem((Commands commands, ResMut<MarkupDocuments> docs, Res<Time.Real> time) => docs.Value.Poll(commands, time.Value.Total))
			.InStage(UiPlugin.UiStage).InSet(LoadSet).SingleThreaded().Build();
		app.AddSystem((Commands commands, ResMut<MarkupDocuments> docs, Res<UiSurface> surface, Res<UiTextMeasure> measure, Res<Time.Real> time, FieldQueries fields) =>
				docs.Value.Sync(commands, fields, measure.Value.Measurer, surface.Value.LogicalSize, time.Value.Total))
			.InStage(UiPlugin.UiStage).InSet(SyncSet).SingleThreaded().Build();
		app.AddSystem((Res<MarkupDocuments> docs, Query<Data<MarkupPlaceholder, Node>> hints) =>
			{
				foreach (var (id, hint, node) in hints)
				{
					var want = string.IsNullOrEmpty(docs.Value.InputValue(hint.Ref.Field)) ? Display.Flex : Display.None;
					if (node.Ref.Display == want)
						continue;
					node.Ref.Display = want;
					hints.SetChanged<Node>(id.Ref);
				}
			})
			.InStage(UiPlugin.UiStage).InSet(UiPlugin.PreLayoutSet).SingleThreaded().Build();
		app.AddSystem((ResMut<MarkupDocuments> docs, ResMut<UiLayoutContext> layout, ResMut<UiRenderCommands> commands, Res<Time.Real> time) =>
				docs.Value.Transitions.Tick(time.Value.Total, layout.Value, commands.Value))
			.InStage(UiPlugin.UiStage).InSet(UiPlugin.PostLayoutSet).SingleThreaded().Build();

		Track<Hovered>(app, ElementState.Hover);
		Track<Pressed>(app, ElementState.Active);
		Track<Focused>(app, ElementState.Focus);
		TrackWidget<Checked>(app, ElementState.Checked);
		TrackWidget<Selected>(app, ElementState.Checked, true);
		TrackWidget<InteractionDisabled>(app, ElementState.Disabled);

		app.AddObserver<On<TextEditChanged>, ResMut<MarkupDocuments>>((t, docs) => docs.Value.FieldChanged(t.EntityId, t.Event.Value));
		app.AddObserver<OnInsert<SliderValue>, ResMut<MarkupDocuments>>((t, docs) => docs.Value.NumberChanged(t.EntityId, t.Component.Value));
		app.AddObserver<On<ValueChange<float>>, ResMut<MarkupDocuments>>((t, docs) => docs.Value.NumberChanged(t.Event.Source, t.Event.Value));

		// A click on a label acts on its control: a text field takes the focus, the others are clicked.
		app.AddObserver<On<UiClick>, Commands, ResMut<MarkupDocuments>, ResMut<InputFocus>, Query<Data<TinyEcs.Parent>>>((t, commands, docs, focus, parents) =>
		{
			if (docs.Value.Labelled(t.EntityId, parents) is not { } target)
				return;
			focus.Value.Set(target.FocusTarget);
			if (target.Kind != ElementKind.TextInput)
				commands.Entity(target.Entity).EmitTrigger(new UiClick { Position = t.Event.Position }, propagate: true);
		});
	}

	private static void Track<T>(App app, ElementState state) where T : struct
	{
		app.AddObserver<OnAdd<T>, ResMut<MarkupDocuments>, Query<Data<TinyEcs.Parent>>>((t, docs, parents) => docs.Value.Mark(t.EntityId, state, true, parents));
		app.AddObserver<OnRemove<T>, ResMut<MarkupDocuments>, Query<Data<TinyEcs.Parent>>>((t, docs, parents) => docs.Value.Mark(t.EntityId, state, false, parents));
	}

	private static void TrackWidget<T>(App app, ElementState state, bool selected = false) where T : struct
	{
		app.AddObserver<OnAdd<T>, ResMut<MarkupDocuments>>((t, docs) => docs.Value.Mark(t.EntityId, state, true, selected));
		app.AddObserver<OnRemove<T>, ResMut<MarkupDocuments>>((t, docs) => docs.Value.Mark(t.EntityId, state, false, selected));
	}
}
