using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// What a <see cref="Mesh3d"/> is drawn with: the values and images that a shader gets. An asset, used through
/// <see cref="MeshMaterial3d{T}"/>, once its <see cref="MaterialPlugin{T}"/> is added.
/// </summary>
/// <typeparam name="TSelf">The material itself.</typeparam>
public interface IMaterial<TSelf> where TSelf : struct, IMaterial<TSelf>
{
	/// <summary>
	/// What it does with alpha. The fragment shader has a part in it: it returns <c>apply_alpha_mode(color)</c> of its
	/// linear colour.
	/// </summary>
	AlphaMode AlphaMode { get; }

	/// <summary>The side of its triangles that is not drawn: the back.</summary>
	CullMode CullMode => CullMode.Back;

	/// <summary>
	/// Draws it as if it were nearer to the camera, when above 0: of two opaque surfaces in one place the higher one shows,
	/// each whole number being the least step of depth. What is transparent is sorted as if it were nearer by so many units.
	/// Do not animate it: each whole number is a pipeline of its own, which is made when first drawn and kept. The shader is not compiled anew for it, which
	/// is what takes long on DirectX 12.
	/// </summary>
	float DepthBias => 0;

	/// <summary>Whether something of it is left out on a mesh without tangents, which is to be reported.</summary>
	internal bool NeedsTangents => false;

	/// <summary>What of it is used, a bit for each: what is not is left out of its shaders and has no bindings.</summary>
	internal uint Features => 0;

	/// <summary>Whether its <see cref="Features"/> let light through that is bent: then its shaders have the picture of what is behind it, in <c>@group(3)</c>.</summary>
	internal bool Refracts => false;

	/// <summary>What <see cref="Features"/>, when there are any, define in its shaders.</summary>
	internal static virtual string[] DefinesOf(uint features) => [];

	/// <summary>
	/// Binds what the shader reads, as <c>@group(2)</c>. The numbers, kinds and order of the bindings are the same
	/// for every material of the type; another shape is reported, and the material not drawn. While an image
	/// of it is missing, was removed or is <c>default</c>, the material is skipped, without a report. Called when the
	/// material or an image of it changed, not each frame.
	/// </summary>
	void Bind(ref BindGroupBuilder builder);
}

/// <summary>Component: the material a <see cref="Mesh3d"/> is drawn with. One that was removed draws nothing.</summary>
public struct MeshMaterial3d<T> where T : struct, IMaterial<T>
{
	/// <summary>The material.</summary>
	public Handle<T> Material;
}

/// <summary>What a 3D material does with alpha. The default is <see cref="Opaque"/>.</summary>
public struct AlphaMode
{
	internal AlphaKind Kind;
	internal float Threshold;

	/// <summary>Every pixel covers what is behind it, whatever its alpha.</summary>
	public static AlphaMode Opaque => default;

	/// <summary>A pixel is opaque when its alpha is at least the threshold, and not drawn otherwise.</summary>
	public static AlphaMode Mask(float threshold) => new() { Kind = AlphaKind.Mask, Threshold = threshold };

	/// <summary>Mixed with what is behind it by its alpha.</summary>
	public static AlphaMode Blend => new() { Kind = AlphaKind.Blend };

	/// <summary>As <see cref="Blend"/>, for a colour that is multiplied by its alpha already.</summary>
	public static AlphaMode Premultiplied => new() { Kind = AlphaKind.Premultiplied };

	/// <summary>Added to what is behind it, times its alpha: for fire and light.</summary>
	public static AlphaMode Add => new() { Kind = AlphaKind.Add };
}

/// <summary>
/// Makes a type of material usable: adds its <see cref="Assets{T}"/> and draws the meshes that have it. Add it after
/// <see cref="PbrPlugin"/>.
/// </summary>
/// <remarks>
/// The shaders start with <c>#import tinyecs::mesh3d</c>, which declares:
/// <list type="bullet">
/// <item><c>VertexOutput { position, world_position, world_normal, uv, world_tangent, color }</c>: what the fragment shader
/// gets. The normal and the tangent are to be normalised there. They may be zero: at a vertex whose normal is, and for
/// a mesh without tangents. The colour is the mesh's own, linear. Take this struct: inputs that a shader declares itself do not fit those of the
/// vertex shader, and are refused.</item>
/// <item><c>view</c>, with <c>clip_from_world</c>, <c>view_from_world</c>, <c>world_position</c>, <c>exposure</c> and
/// <c>tonemapping</c>.</item>
/// <item><c>apply_alpha_mode(color: vec4f) -> vec4f</c>: for the colour the fragment shader returns. It does what the
/// <see cref="AlphaMode"/> says, and the result is multiplied by its alpha. <c>alpha_discard(color: vec4f) -> vec4f</c> is the part of it that
/// comes before the multiplying. <c>prepass_alpha_discard(color: vec4f)</c> is for a <see cref="PrepassFragmentShader"/>: it discards what is below the threshold of a
/// mask, nothing of what is opaque, and otherwise what has less than 0.05 of alpha. <c>tinyecs_prepass_output(in: VertexOutput, world_normal: vec3f) -> tinyecs_PrepassOutput</c>
/// is what such a shader returns.</item>
/// <item><c>VertexInput { position, uv, color, normal, tangent, .. }</c> and <c>mesh3d_vertex(in: VertexInput) -> VertexOutput</c>:
/// what the vertex shader gets, and what it returns when none is given. For a mesh with a <see cref="SkinnedMesh"/> or a <see cref="MeshMorphWeights"/> both have the define <c>SKINNED</c>,
/// and <c>mesh3d_vertex</c> moves its face and bends it: a shader that calls it needs no change, and what it does to <c>x_axis</c> to <c>origin</c> before does not count there. One that places a
/// vertex without it draws the mesh unbent and at rest.</item>
/// </list>
/// Give no function of your own the name of one that is declared here.
/// A fragment shader that is to be lit starts with <c>#import tinyecs::pbr</c> instead, which declares all of the above and:
/// <list type="bullet">
/// <item><c>pbr_input_new() -> PbrInput</c>: a white surface to change. Its <c>material</c> has <c>base_color</c>, <c>emissive</c>
/// (its alpha is the <see cref="StandardMaterial.EmissiveExposureWeight"/>), <c>perceptual_roughness</c>, <c>metallic</c> and
/// <c>reflectance</c>; beside it are <c>world_position</c>, <c>world_normal</c> (of the mesh), <c>N</c> (the normal that is lit) and <c>V</c> (to the camera), both of
/// length 1, <c>diffuse_occlusion</c>, and <c>fog</c>, false for a surface that the
/// <see cref="DistanceFog"/> of a camera does not hide. One that never fills in its <c>world_position</c> has no fog either.</item>
/// <item>For what has a <see cref="Lightmap"/> the define <c>LIGHTMAP</c>, <c>PbrInput.lightmap_light</c>, and <c>tinyecs_lightmap_light(in: VertexOutput, exposure: f32) -> vec3f</c> to fill it.</item>
/// <item><c>calculate_view(world_position: vec4f) -> vec3f</c>: the <c>V</c>.</item>
/// <item><c>apply_pbr_lighting(in: PbrInput) -> vec4f</c>: the colour in the light of the camera's lights.</item>
/// <item><c>main_pass_post_lighting_processing(in: PbrInput, color: vec4f) -> vec4f</c>: the fog and the <see cref="Tonemapping"/> of the camera, which one with <see cref="Hdr"/> applies later, then
/// <c>apply_alpha_mode</c>. Return what it gives.</item>
/// </list>
/// Names that begin with <c>tinyecs_</c> are taken as well.
/// </remarks>
public sealed class MaterialPlugin<T> : IPlugin where T : struct, IMaterial<T>
{
	/// <summary>Its <c>@fragment fn fragment</c> gives each pixel. Without one nothing is drawn, which is reported.</summary>
	public Handle<Shader> FragmentShader;
	/// <summary>Its <c>@vertex fn vertex</c> places each vertex; when not given, where the <see cref="Transform"/> says.</summary>
	public Handle<Shader> VertexShader;
	/// <summary>
	/// For what is drawn before the picture: the shadow of a material that is not <see cref="AlphaMode.Opaque"/>, where what its <c>@fragment fn fragment</c> discards casts none,
	/// and the depth and normals that <see cref="ScreenSpaceAmbientOcclusion"/>, <see cref="TemporalAntiAliasing"/>, <see cref="MotionBlur"/> and <see cref="DepthOfField"/> need.
	/// It gets the same <c>VertexOutput</c>; <c>prepass_alpha_discard(color)</c> does what the <see cref="AlphaMode"/> says. Its last line is
	/// <c>return tinyecs_prepass_output(in, in.world_normal);</c>, or with a normal of your own, and it returns a <c>tinyecs_PrepassOutput</c>. One that returns nothing is for shadows
	/// alone. When not given, all of the mesh casts, as it does when the material is opaque, and what has an <see cref="AlphaMode.Mask"/> is drawn, but has
	/// no ambient occlusion, and TAA and motion blur take it to move as what is behind it.
	/// </summary>
	public Handle<Shader> PrepassFragmentShader;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="PbrPlugin"/>.</exception>
	public void Build(App app)
	{
		var render = RenderApp.Of(app);
		if (!render.App.HasResource<Mesh3dShaders>())
			throw new InvalidOperationException($"{nameof(PbrPlugin)} has to be added before a {nameof(MaterialPlugin<>)}.");
		if (!app.HasResource<Assets<T>>())
			app.AddResource(new Assets<T>());
		ExtractedAssets<T>.AddTo(app);
		// Lines do not say which sides of a mesh a ray hits.
		if (typeof(T) != typeof(WireframeMaterial))
			MeshCaster.AddMaterial<T>(app);
		var list = new MeshList<T>(render.Device.Errors);
		render.App.AddResource(list);
		// Threads look for these, and may not be the first to ask for them.
		app.GetWorld().IsTag<NotShadowCaster>();
		app.GetWorld().IsTag<NotShadowReceiver>();
		var gpuMaterials = render.Own(new GpuMaterials<T, Kind3d<T>>(render.App, FragmentShader, [render.App.GetResource<LightUniforms>().Layout], Mesh3dDrawer<T>.Buffers));
		var drawer = render.Own(new Mesh3dDrawer<T>(render, VertexShader, FragmentShader, PrepassFragmentShader, gpuMaterials, list));
		var bentList = new MeshList<T>(render.Device.Errors, MeshKind.Bent);
		var bent = render.Own(new BentMeshes<T>(bentList, new(render, VertexShader, FragmentShader, PrepassFragmentShader, gpuMaterials, bentList, render.App.GetResource<SkinMatrices>())));
		var lightmappedList = new MeshList<T>(render.Device.Errors, MeshKind.Lightmapped);
		var lightmapped = render.Own(new LightmappedMeshes<T>(lightmappedList, new(render, VertexShader, FragmentShader, PrepassFragmentShader, gpuMaterials, lightmappedList, lightmaps: new(render.App))));
		// Both read here, not as parameters: that would count as a write, and keep the materials from being copied at the same time.
		var lights = render.App.GetResource<ExtractedLights>();
		var prepasses = render.App.GetResource<Prepasses>();

		app.AddSystem((
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Aabb, RenderLayers>,
				Filter<Without<SkinnedMesh>, Without<MeshMorphWeights>, Without<Lightmap>, Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> culled,
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Aabb, RenderLayers>,
				Filter<Without<SkinnedMesh>, Without<MeshMorphWeights>, Without<Lightmap>, With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> unculled,
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, SkinPlace, Aabb, RenderLayers>,
				Filter<Or<With<SkinnedMesh>, With<MeshMorphWeights>>, Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> bentCulled,
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, SkinPlace, Aabb, RenderLayers>,
				Filter<Or<With<SkinnedMesh>, With<MeshMorphWeights>>, With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> bentUnculled,
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Lightmap, Aabb, RenderLayers>,
				Filter<Without<SkinnedMesh>, Without<MeshMorphWeights>, Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> lightmappedCulled,
			Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, PreviousTransform, Lightmap, Aabb, RenderLayers>,
				Filter<Without<SkinnedMesh>, Without<MeshMorphWeights>, With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> lightmappedUnculled,
			RenderRes<MeshList<T>> plain, RenderRes<BentMeshes<T>> skinned, RenderRes<LightmappedMeshes<T>> withLightmap) =>
			{
				// One after the other: each takes all threads.
				plain.Value.Extract(app, culled.Inner, unculled.Inner, lights.HasShadows, prepasses);
				skinned.Value.List.Extract(app, bentCulled.Inner, bentUnculled.Inner, lights.HasShadows, prepasses);
				withLightmap.Value.List.Extract(app, lightmappedCulled.Inner, lightmappedUnculled.Inner, lights.HasShadows, prepasses);
			})
			.InStage(RenderStages.Extract).After(LightPlugin.Extracted).After(PrepassSets.Wanted).After(MorphLists.Extracted).Before(PrepassSets.Remembered).Build();

		render.App.AddSystem((Res<ExtractedAssets<T>> materials, Res<MeshList<T>> _, Res<SkinMatrices> _, Res<MorphLists> _, Res<ExtractedViews> views, Res<ExtraViews> extra, Res<RenderPhases> phases) =>
			{
				gpuMaterials.Prepare(materials.Value);
				drawer.Queue(views.Value.Views, extra.Value.Views, phases.Value);
				bent.Drawer.Queue(views.Value.Views, extra.Value.Views, phases.Value);
				lightmapped.Drawer.Queue(views.Value.Views, extra.Value.Views, phases.Value);
			})
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem(() =>
		{
			drawer.Upload();
			bent.Drawer.Upload();
			lightmapped.Drawer.Upload();
		}).InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}
}
