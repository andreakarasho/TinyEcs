using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Component: shows the edges of the triangles of a <see cref="Mesh3d"/>, over it. Needs <see cref="WireframePlugin"/>.</summary>
public struct Wireframe;

/// <summary>Component: a <see cref="Mesh3d"/> that shows no edges, whatever <see cref="WireframeConfig.Global"/> says and also with a <see cref="Wireframe"/>.</summary>
public struct NoWireframe;

/// <summary>Component: the colour of the edges of one mesh, where they are shown, instead of <see cref="WireframeConfig.DefaultColor"/>.</summary>
public struct WireframeColor
{
	/// <summary>The colour, which no light changes. Its alpha does not count.</summary>
	public Color Color;
}

/// <summary>Resource: which 3D meshes show their edges, and how.</summary>
public sealed class WireframeConfig
{
	/// <summary>Whether all do but those with a <see cref="NoWireframe"/>, not only those with a <see cref="Wireframe"/>.</summary>
	public bool Global;
	/// <summary>The colour where there is no <see cref="WireframeColor"/>. White.</summary>
	public Color DefaultColor = Color.White;
}

/// <summary>
/// Lets 3D meshes show the edges of their triangles, one pixel wide: see <see cref="Wireframe"/> and <see cref="WireframeConfig"/>. Add it after <see cref="PbrPlugin"/>.
/// With a device that is not <see cref="RenderDevice.CanDrawLines"/> it reports that, and shows none.
/// </summary>
/// <remarks>
/// The edges are where the built-in vertex shader puts them, bent by joints and faces as the mesh is. What a <see cref="MaterialPlugin{T}.VertexShader"/> of your own does they do not follow.
/// The edges of what is seen from behind are left out. They cast no shadow, and are in no prepass.
/// </remarks>
public struct WireframePlugin : IPlugin
{
	private readonly struct Kind : IWireKind<WireframeColor, MeshMaterial3d<WireframeMaterial>, WireframeMaterial>
	{
		public static Color ColorOf(in WireframeColor component) => component.Color;
		public static ref Handle<WireframeMaterial> MaterialOf(ref MeshMaterial3d<WireframeMaterial> component) => ref component.Material;
		public static WireframeMaterial Make(Color color) => new() { Color = color };
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="PbrPlugin"/>.</exception>
	public readonly void Build(App app)
	{
		var device = RenderApp.Of(app).Device;
		if (!app.HasResource<WireframeConfig>())
			app.AddResource(new WireframeConfig());
		if (!Wires.CanDraw(device, nameof(WireframePlugin)))
			return;
		app.AddPlugin(new MaterialPlugin<WireframeMaterial>
		{
			FragmentShader = app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::wireframe", Source = "#import tinyecs::mesh3d\n" + Wires.Fragment }),
		});
		Wires.AddTo<Kind, Mesh3d, Wireframe, NoWireframe, WireframeColor, MeshMaterial3d<WireframeMaterial>, WireframeMaterial, WireframeConfig>(app, config => (config.Global, config.DefaultColor));
	}
}

/// <summary>Draws edges: the drawer knows it. An entity has it beside a material of its own.</summary>
internal struct WireframeMaterial : IMaterial<WireframeMaterial>
{
	public Color Color;
	public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
	public readonly CullMode CullMode => CullMode.Back;
	// Nearer than the face that they are the edges of, also when its material has a bias. At most 1.5 mm in 100 metres.
	public readonly float DepthBias => 128;
	public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color.ToLinear());
}
