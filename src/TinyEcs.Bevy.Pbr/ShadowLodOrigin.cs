using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of the one entity whose place decides which meshes with a <see cref="VisibilityRange"/> cast shadows in the light of a <see cref="PointLight"/> or a <see cref="SpotLight"/>: all cameras share
/// those. Without one it is the first 3D camera that draws to a window, or when none does the first 3D camera. In the light of a <see cref="DirectionalLight"/> it is each camera for itself.
/// </summary>
public struct ShadowLodOrigin;

/// <summary>Resource of the render app: where the shadows of the lights that all cameras share take the distance of a <see cref="VisibilityRange"/> from.</summary>
internal sealed class ShadowEye
{
	private Vector4? _marked;

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.App.AddResource(new ShadowEye());
		app.AddSystem((Query<View<GlobalTransform>, With<ShadowLodOrigin>> marked, RenderRes<ShadowEye> eye) =>
		{
			eye.Value._marked = null;
			foreach (var (_, at) in marked)
				eye.Value._marked ??= new(at.Ref.Translation, 1);
		}).InStage(RenderStages.Extract).Build();
	}

	/// <summary>As <see cref="CullView.IsInRange"/> takes it.</summary>
	/// <param name="views">Those of the frame.</param>
	public Vector4 Of(List<ExtractedView> views)
	{
		if (_marked is { } marked)
			return marked;
		Vector4 found = default;
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			if (!view.Is3d)
				continue;
			if (view.Target.Image == default)
				return new(view.WorldPosition, 1);
			if (found.W == 0)
				found = new(view.WorldPosition, 1);
		}
		return found;
	}
}
