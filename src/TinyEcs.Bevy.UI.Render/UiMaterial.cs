using System.Numerics;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// What a node of the UI is painted with by a shader of your own: the values and images that it gets. An asset, used
/// through <see cref="MaterialNode{T}"/>, once its <see cref="UiMaterialPlugin{T}"/> is added.
/// </summary>
/// <typeparam name="TSelf">The material itself.</typeparam>
public interface IUiMaterial<TSelf> where TSelf : struct, IUiMaterial<TSelf>
{
	/// <inheritdoc cref="IMaterial2d{TSelf}.Bind"/>
	void Bind(ref BindGroupBuilder builder);
}

/// <summary>
/// Component: the material a <see cref="Node"/> is painted with, over its background, under its children. One that was
/// removed paints nothing. It takes the place of the node's <see cref="UiCustom"/>, and of a material of another type until it is removed.
/// </summary>
public struct MaterialNode<T> where T : struct, IUiMaterial<T>
{
	/// <summary>The material.</summary>
	public Handle<T> Material;
}

/// <summary>
/// Makes a type of material usable: adds its <see cref="Assets{T}"/> and paints the nodes that have it. Add it after
/// <see cref="UiRenderPlugin"/>, which has to come after <see cref="RenderPlugin"/>.
/// </summary>
/// <remarks>
/// Both shaders start with <c>#import tinyecs::ui_material</c>, which declares:
/// <list type="bullet">
/// <item><c>UiVertexOutput { position, uv, border_widths, border_radius_x, border_radius_y, size, node }</c>: what the fragment
/// shader gets, <c>node</c> for the functions here. <c>size</c> and the radii (top left, top right, bottom right, bottom left) are pixels; the widths (left, right, top,
/// bottom) are parts of the size, as <c>uv</c> is.</item>
/// <item><c>ui_color(color: vec4f) -> vec4f</c>: for the colour the fragment shader returns, linear and not premultiplied. The UI
/// blends sRGB values, premultiplied.</item>
/// <item><c>ui_shape(in: UiVertexOutput) -> f32</c>: how much of the pixel is inside the rounded corners, to multiply alpha with.
/// Without it a material fills the whole box, also where a container that a <see cref="UiTransform"/> turns cuts it.</item>
/// <item><c>ui_material_vertex(corner: u32, node: u32) -> UiVertexOutput</c>: what the vertex shader returns when none is
/// given, from its <c>vertex_index</c>, 0 to 5, and its <c>instance_index</c>.</item>
/// </list>
/// </remarks>
public sealed class UiMaterialPlugin<T> : IPlugin where T : struct, IUiMaterial<T>
{
	/// <summary>Its <c>@fragment fn fragment</c> gives each pixel. Without one nothing is painted, which is reported.</summary>
	public Handle<Shader> FragmentShader;
	/// <summary>Its <c>@vertex fn vertex</c> places the two triangles; when not given, on the node.</summary>
	public Handle<Shader> VertexShader;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="UiRenderPlugin"/> that paints.</exception>
	public void Build(App app)
	{
		if (!app.HasResource<RenderApp>() || app.GetResource<RenderApp>() is not { } render || !render.App.HasResource<UiPainter>())
			throw new InvalidOperationException($"Add {nameof(UiMaterialPlugin<T>)} after {nameof(UiRenderPlugin)}, and that after the renderer.");
		if (!app.HasResource<Assets<T>>())
			app.AddResource(new Assets<T>());
		ExtractedAssets<T>.AddTo(app);
		var layout = render.App.GetResource<UiPainter>().Layout;
		var materials = render.Own(new UiMaterials<T>(render.App, layout, FragmentShader, VertexShader));

		app.AddObserver<OnInsert<MaterialNode<T>>, Commands, Query<View<UiCustom>>>((inserted, commands, customs) =>
		{
			if (!IsOurs(customs, inserted.EntityId))
				commands.Entity(inserted.EntityId).Insert(new UiCustom { Data = materials });
		});
		var (all, world) = (render.App.GetResource<UiPainter>().Materials, app.GetWorld());
		all.Add(materials);
		app.AddObserver<OnRemove<MaterialNode<T>>, Commands, Query<View<UiCustom>>>((removed, commands, customs) =>
		{
			if (!IsOurs(customs, removed.EntityId))
				return;
			// One of another type that it has too was only covered.
			foreach (var other in all)
				if (other != materials && other.IsOn(world, removed.EntityId))
				{
					commands.Entity(removed.EntityId).Insert(new UiCustom { Data = other });
					return;
				}
			// An empty one goes on to be hit.
			if (world.Has<UiPickable>(removed.EntityId))
				commands.Entity(removed.EntityId).Insert(new UiCustom());
			else
				commands.Entity(removed.EntityId).Remove<UiCustom>();
		});
		app.AddSystem((Query<View<MaterialNode<T>, Node, BorderRadius>, Filter<Optional<BorderRadius>>> nodes, Res<UiScale> scale, Res<UiSurface> surface, Res<UiLayoutContext> layout, RenderRes<UiMaterials<T>> to)
			=> to.Value.Extract(nodes, UiSpace.Usable(scale.Value.Value), surface.Value, layout.Value)).InStage(RenderStages.Extract).Build();
		render.App.AddSystem((Res<ExtractedAssets<T>> changed) => materials.Prepare(changed.Value)).InStage(RenderSteps.Queue).Build();

		bool IsOurs(Query<View<UiCustom>> customs, ulong entity)
		{
			if (!customs.TryGet(entity, out var row))
				return false;
			row.Deconstruct(out PtrRO<UiCustom> custom);
			return custom.Ref.Data == materials;
		}
	}
}

/// <summary>The materials of one type, as the <see cref="UiCustom.Data"/> of the nodes that have one.</summary>
internal abstract class UiMaterials
{
	/// <summary>What a node has of it, in units of the layout.</summary>
	internal struct Item
	{
		public uint Material;
		public CornerRadius Radius;
		public BorderWidth Border;
	}

	/// <summary>False when the node has none, or none that is ready.</summary>
	/// <param name="id">The id of the node's commands.</param>
	/// <param name="item">What it has.</param>
	public abstract bool TryGet(uint id, out Item item);

	/// <summary>Whether one that <see cref="TryGet"/> gave binds an image.</summary>
	public abstract bool Shows(uint material, Handle<Image> image);

	/// <summary>Whether an entity has a <see cref="MaterialNode{T}"/> of the type.</summary>
	public abstract bool IsOn(World world, ulong entity);

	/// <summary>Sets the pipeline and all bind groups but the first. False when it cannot be painted, which was reported.</summary>
	public abstract bool TrySet(PassState pass, uint material);
}

/// <inheritdoc/>
internal sealed class UiMaterials<T> : UiMaterials, IDisposable where T : struct, IUiMaterial<T>
{
	private struct Kind : IMaterialKind<T>
	{
		public static MaterialTraits Traits(in T material) => new() { Alpha = AlphaKind.Blend };
		public static void Bind(in T material, ref BindGroupBuilder builder) => material.Bind(ref builder);
	}

	private readonly GpuMaterials<T, Kind> _materials;
	private readonly Handle<Shader> _vertex, _fragment;
	private readonly Dictionary<uint, (Handle<T> Material, Item Item)> _nodes = [];

	public UiMaterials(App render, BindGroupLayoutId nodes, Handle<Shader> fragment, Handle<Shader> vertex)
	{
		_materials = new(render, fragment, []) { ViewLayout = nodes };
		(_fragment, _vertex) = (fragment, vertex == default ? render.GetResource<UiPainter>().MaterialVertex : vertex);
	}

	public void Extract(Query<View<MaterialNode<T>, Node, BorderRadius>, Filter<Optional<BorderRadius>>> nodes, float scale, UiSurface surface, UiLayoutContext layout)
	{
		_nodes.Clear();
		foreach (var (entity, material, node, radius) in nodes)
		{
			var corners = radius.IsValid() ? radius.Ref : default;
			var border = node.Ref.Border.InPx(surface.Of(layout.CameraOf(entity.Ref)).LogicalSize);
			_nodes[SelfEditGeometry.NodeElementId(entity.Ref)] = (material.Ref.Material, new()
			{
				Radius = new(corners.TopLeft * scale, corners.TopRight * scale, corners.BottomLeft * scale, corners.BottomRight * scale),
				Border = new(Width(border.Left), Width(border.Right), Width(border.Top), Width(border.Bottom)),
			});
		}

		// As the layout takes it.
		ushort Width(Val side) => (ushort)MathF.Max(0, side.Value * scale);
	}

	public void Prepare(ExtractedAssets<T> changed) => _materials.Prepare(changed);

	public override bool TryGet(uint id, out Item item)
	{
		item = default;
		if (!_nodes.TryGetValue(id, out var node) || !_materials.TryGet(node.Material, out _))
			return false;
		item = node.Item with { Material = node.Material.Index };
		return true;
	}

	public override bool Shows(uint material, Handle<Image> image)
	{
		foreach (var (shown, _) in _materials[material].Bindings.Images)
			if (shown == image)
				return true;
		return false;
	}

	public override bool IsOn(World world, ulong entity) => world.Exists(entity) && world.Has<MaterialNode<T>>(entity);

	public override bool TrySet(PassState pass, uint material)
	{
		if (!_materials.TryGetPipeline(new(_vertex, _fragment, 0, _materials[material].Variant.Layout, UiPainter.Format, 1, BlendMode.Blend), out var pipeline))
			return false;
		pass.SetPipeline(pipeline);
		_materials.Set(pass, _materials[material]);
		return true;
	}

	public void Dispose() => _materials.Dispose();
}

/// <summary>The WGSL that shaders of a <see cref="IUiMaterial{TSelf}"/> import.</summary>
internal static class UiMaterialShader
{
	public const string ImportName = "tinyecs::ui_material";

	public const string Common = $$"""
		#import {{UiQuadShader.PlaceName}}

		struct UiVertexOutput {
			@location(0) uv: vec2f,
			@location(1) @interpolate(flat) border_widths: vec4f, // left, right, top, bottom, as parts of the size
			@location(2) @interpolate(flat) border_radius_x: vec4f, // top left, top right, bottom right, bottom left, in pixels
			@location(3) @interpolate(flat) border_radius_y: vec4f,
			@location(4) @interpolate(flat) size: vec2f, // in pixels
			@location(5) @interpolate(flat) node: u32,
			@builtin(position) position: vec4f,
		}

		fn ui_material_vertex(corner: u32, node: u32) -> UiVertexOutput {
			let n = tinyecs_ui_quads[node];
			let place = n.kind >> 8u;
			let size = n.box.zw - n.box.xy;
			let at = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1))[corner];
			var p = mix(n.box.xy, n.box.zw, at);
			// Only what is on the output: a box may be millions of pixels long.
			if (place == 0u) { p = clamp(p, vec2f(0), tinyecs_output_size.xy); }
			return UiVertexOutput((p - n.box.xy) / size, n.widths.wyxz / size.xxyy, n.radii, n.radii, size, node, tinyecs_ui_position(p, place));
		}

		fn ui_shape(in: UiVertexOutput) -> f32 {
			let place = tinyecs_ui_quads[in.node].kind >> 8u;
			var pixels = vec2f(1);
			var clipped = 1.0;
			if (place != 0u) {
				pixels = tinyecs_ui_quads[place].right_color.zw;
				clipped = tinyecs_ui_clip(in.position.xy, place);
			}
			let p = (in.uv - 0.5) * in.size;
			let side = select(in.border_radius_x.xw, in.border_radius_x.yz, p.x > 0.0);
			let radius = select(side.x, side.y, p.y > 0.0);
			let q = (abs(p) - in.size * 0.5 + radius) * pixels;
			return clipped * saturate(0.5 - (min(max(q.x, q.y), 0.0) + length(max(q, vec2f(0))) - radius * min(pixels.x, pixels.y)));
		}

		fn ui_color(color: vec4f) -> vec4f {
			let c = saturate(color);
			return vec4f(select(1.055 * pow(c.rgb, vec3f(1.0 / 2.4)) - 0.055, c.rgb * 12.92, c.rgb <= vec3f(0.0031308)) * c.a, c.a);
		}
		""";

	public const string Vertex = $$"""
		#import {{ImportName}}
		@vertex fn vertex(@builtin(vertex_index) corner: u32, @builtin(instance_index) node: u32) -> UiVertexOutput { return ui_material_vertex(corner, node); }
		""";
}
