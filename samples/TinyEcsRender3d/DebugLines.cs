using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>The boxes of everything, and the axes of what turns: with <c>--gizmos</c>, and by the key G.</summary>
struct DebugLinesPlugin : IPlugin
{
	public bool On;

	public readonly void Build(App app)
	{
		app.GetResource<GizmoConfigStore>().Group<AabbGizmoConfigGroup>().DrawAll = On;
		app.GetResource<GizmoConfigStore>().Config<DefaultGizmoConfigGroup>().DepthBias = -1; // the axes begin inside of what they are of

		app.AddSystem((Res<KeyboardInput> keyboard, ResMut<GizmoConfigStore> store) =>
		{
			if (keyboard.Value.IsPressedOnce(KeyCode.G))
				store.Value.Group<AabbGizmoConfigGroup>().DrawAll ^= true;
		}).InStage(Stage.PreUpdate).Build();

		app.AddSystem((Query<View<GlobalTransform>, With<Spin>> spinning, Gizmos gizmos, Res<GizmoConfigStore> store) =>
		{
			if (!store.Value.Group<AabbGizmoConfigGroup>().DrawAll)
				return;
			foreach (var (_, global) in spinning)
				gizmos.Axes(global.Ref.Value, 1);
		}).InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();
	}
}
