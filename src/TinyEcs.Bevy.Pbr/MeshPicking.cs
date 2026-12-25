using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Component of a 3D camera: with <see cref="MeshPickingSettings.RequireMarkers"/>, only cameras that have it are looked through.</summary>
public struct MeshPickingCamera;

/// <summary>Resource: how <see cref="MeshPickingPlugin"/> works.</summary>
public sealed class MeshPickingSettings
{
	/// <summary>Whether only entities with a <see cref="Pickable"/> can be hit, and only through cameras with a <see cref="MeshPickingCamera"/>. False by default.</summary>
	public bool RequireMarkers { get; set; }
	/// <summary>Which meshes can be hit, of those that are in the view and the layers of the camera.</summary>
	public RayCastVisibility RayCastVisibility { get; set; } = RayCastVisibility.VisibleInView;
}

/// <summary>
/// Lets the pointer hit every <see cref="Mesh3d"/> that a 3D camera of the window shows, by its triangles, as <see cref="MeshRayCast"/> does. Adds <see cref="PickingPlugin"/>. Add it after
/// <see cref="PbrPlugin"/>.
/// </summary>
public struct MeshPickingPlugin : IPlugin
{
	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddPlugin(new PickingPlugin());
		if (!app.HasResource<MeshPickingSettings>())
			app.AddResource(new MeshPickingSettings());

		app.AddSystem((MeshRayCast cast, Query<View<Pickable>> pickables, Query<Empty, With<MeshPickingCamera>> cameras, Res<PointerRays> rays, Res<MeshPickingSettings> settings,
			ResMut<PointerHits> hits, Local<MeshPicker> picker) =>
		{
			var isMarked = settings.Value.RequireMarkers;
			picker.Value.Begin(pickables, isMarked);
			foreach (ref readonly var ray in CollectionsMarshal.AsSpan(rays.Value.Entries))
			{
				if (!ray.Is3d || isMarked && !cameras.Contains(ray.Camera))
					continue;
				MeshRayCastSettings what = new() { Visibility = settings.Value.RayCastVisibility, Filter = picker.Value.IsPicked, EarlyExitTest = picker.Value.Blocks };
				foreach (var (entity, hit) in cast.CastRay(ray.Ray, what, new MeshCaster.Limits { Layers = ray.Layers, Frustum = ray.Frustum, Eye = ray.Eye, Length = ray.Length }))
					hits.Value.Add(ray.Pointer, entity, new() { Camera = ray.Camera, Depth = hit.Distance, Position = hit.Point, Normal = hit.Normal }, ray.Order, ray.Turn, hit.Distance, ray.Node);
			}
		}).InStage(PickingPlugin.PickingStage).InSet(PickingSystems.Backend).Build();
	}
}

/// <summary>What a cast asks of an entity. The delegates are made once.</summary>
internal sealed class MeshPicker
{
	private Query<View<Pickable>> _pickables = null!;
	private bool _isMarked;

	public readonly Func<ulong, bool> IsPicked, Blocks;

	public MeshPicker()
	{
		// One that neither hears nor hides anything is not looked at.
		IsPicked = entity => Of(entity) is { } pickable ? pickable.IsHoverable || pickable.ShouldBlockLower : !_isMarked;
		Blocks = entity => Of(entity) is not { ShouldBlockLower: false };
	}

	public void Begin(Query<View<Pickable>> pickables, bool isMarked) => (_pickables, _isMarked) = (pickables, isMarked);

	private Pickable? Of(ulong entity)
	{
		if (!_pickables.TryGet(entity, out var row))
			return null;
		row.Deconstruct(out PtrRO<Pickable> pickable);
		return pickable.Ref;
	}
}
