namespace TinyEcs.Bevy.Render;

/// <summary>
/// What a <see cref="Mesh2d"/> is drawn with: the values and images that a shader gets. An asset, used through
/// <see cref="MeshMaterial2d{T}"/>, once its <see cref="Material2dPlugin{T}"/> is added.
/// </summary>
/// <typeparam name="TSelf">The material itself.</typeparam>
public interface IMaterial2d<TSelf> where TSelf : struct, IMaterial2d<TSelf>
{
	/// <summary>
	/// What it does with alpha. The fragment shader returns a linear colour, not premultiplied, and has a part in it:
	/// for <see cref="AlphaMode2d.Opaque"/> it should return alpha 1, and for <see cref="AlphaMode2d.Mask"/> it has to
	/// <c>discard</c> what is cut away. Returning <c>apply_alpha_mode(color)</c> does both;
	/// <see cref="AlphaMode2d.Blend"/> needs neither.
	/// </summary>
	AlphaMode2d AlphaMode { get; }

	/// <summary>
	/// Binds what the shader reads, as <c>@group(2)</c>. The numbers, kinds and order of the bindings are the same
	/// for every material of the type; another shape is reported, and the material not drawn. While an image
	/// of it is missing, was removed or is <c>default</c>, the material is skipped, without a report. Called when the
	/// material or an image of it changed, not each frame.
	/// </summary>
	void Bind(ref BindGroupBuilder builder);
}

/// <summary>Component: the material a <see cref="Mesh2d"/> is drawn with. One that was removed draws nothing.</summary>
public struct MeshMaterial2d<T> where T : struct, IMaterial2d<T>
{
	/// <summary>The material.</summary>
	public Handle<T> Material;
}

/// <summary>
/// What a 2D material does with alpha. The default is <see cref="Opaque"/>. <see cref="ColorMaterial"/> does all of it;
/// for the part of a shader of your own, see <see cref="IMaterial2d{TSelf}.AlphaMode"/>.
/// </summary>
public struct AlphaMode2d
{
	internal enum Mode : byte { Opaque, Mask, Blend }

	internal Mode Kind;
	internal float Threshold;

	/// <summary>Every pixel covers what is behind it. A shader of your own should return alpha 1.</summary>
	public static AlphaMode2d Opaque => default;

	/// <summary>
	/// A pixel is opaque when its alpha is at least the threshold, and not drawn otherwise. A shader of your own has to
	/// call <c>apply_alpha_mode</c> for that, or <c>discard</c> by itself.
	/// </summary>
	public static AlphaMode2d Mask(float threshold) => new() { Kind = Mode.Mask, Threshold = threshold };

	/// <summary>Mixed with what is behind it by its alpha.</summary>
	public static AlphaMode2d Blend => new() { Kind = Mode.Blend };
}

/// <summary>
/// Makes a type of material usable: adds its <see cref="Assets{T}"/> and draws the meshes that have it. Add it after
/// <see cref="RenderPlugin"/>.
/// </summary>
/// <remarks>
/// Both shaders start with <c>#import tinyecs::mesh2d</c>, which declares:
/// <list type="bullet">
/// <item><c>VertexOutput { position, world_position, uv, color }</c>: what the fragment shader gets. The colour is
/// the mesh's own, linear.</item>
/// <item><c>view</c>, with <c>clip_from_world</c>.</item>
/// <item><c>apply_alpha_mode(color: vec4f) -> vec4f</c>: for the colour the fragment shader returns. Sets alpha to 1 for
/// <see cref="AlphaMode2d.Opaque"/> and <see cref="AlphaMode2d.Mask"/>, and discards below the threshold of the latter.</item>
/// <item><c>VertexInput { position, uv, color, .. }</c> and <c>mesh2d_vertex(in: VertexInput) -> VertexOutput</c>:
/// what the vertex shader gets, and what it returns when none is given.</item>
/// </list>
/// </remarks>
public sealed class Material2dPlugin<T> : IPlugin where T : struct, IMaterial2d<T>
{
	/// <summary>Its <c>@fragment fn fragment</c> gives each pixel. Without one nothing is drawn.</summary>
	public Handle<Shader> FragmentShader;
	/// <summary>Its <c>@vertex fn vertex</c> places each vertex; when not given, where the <see cref="Transform"/> says.</summary>
	public Handle<Shader> VertexShader;

	/// <inheritdoc/>
	public void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		if (!app.HasResource<Assets<T>>())
			app.AddResource(new Assets<T>());
		var extractedMaterials = new ExtractedAssets<T>();
		render.App.AddResource(extractedMaterials);
		render.AfterFrame(extractedMaterials.Clear);
		render.App.AddResource(new ExtractedMeshes<T>());
		var drawer = render.Own(new MaterialDrawer<T>(render, VertexShader, FragmentShader));

		app.AddSystem((ResMut<Assets<T>> materials, RenderRes<ExtractedAssets<T>> extracted) => extracted.Value.Extract(materials.Value))
			.InStage(RenderStages.Extract).Build();
		app.AddSystem((
			Query<View<Mesh2d, MeshMaterial2d<T>, GlobalTransform, ViewVisibility, Bounds2d, RenderLayers>,
				Filter<Without<NoFrustumCulling>, Optional<Bounds2d>, Optional<RenderLayers>>> culled,
			Query<View<Mesh2d, MeshMaterial2d<T>, GlobalTransform, ViewVisibility, RenderLayers>,
				Filter<With<NoFrustumCulling>, Optional<RenderLayers>>> unculled,
			RenderRes<ExtractedMeshes<T>> extracted) => extracted.Value.Extract(culled, unculled))
			.InStage(RenderStages.Extract).Build();

		render.App.AddSystem((Res<ExtractedAssets<T>> materials, Res<ExtractedMeshes<T>> meshes, Res<ExtractedViews> views, Res<RenderPhases> phases)
				=> drawer.Queue(materials.Value, meshes.Value.Meshes, views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem(() => drawer.Upload()).InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}
}
