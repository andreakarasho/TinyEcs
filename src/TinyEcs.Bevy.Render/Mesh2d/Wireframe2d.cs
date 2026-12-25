using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Component: shows the edges of the triangles of a <see cref="Mesh2d"/>, over it. Needs <see cref="Wireframe2dPlugin"/>.</summary>
public struct Wireframe2d;

/// <summary>Component: a <see cref="Mesh2d"/> that shows no edges, whatever <see cref="Wireframe2dConfig.Global"/> says and also with a <see cref="Wireframe2d"/>.</summary>
public struct NoWireframe2d;

/// <summary>Component: the colour of the edges of one mesh, where they are shown, instead of <see cref="Wireframe2dConfig.DefaultColor"/>.</summary>
public struct Wireframe2dColor
{
	/// <summary>The colour. Its alpha does not count.</summary>
	public Color Color;
}

/// <summary>Resource: which 2D meshes show their edges, and how.</summary>
public sealed class Wireframe2dConfig
{
	/// <summary>Whether all do but those with a <see cref="NoWireframe2d"/>, not only those with a <see cref="Wireframe2d"/>.</summary>
	public bool Global;
	/// <summary>The colour where there is no <see cref="Wireframe2dColor"/>. White.</summary>
	public Color DefaultColor = Color.White;
}

/// <summary>
/// Lets 2D meshes show the edges of their triangles, one pixel wide: see <see cref="Wireframe2d"/> and <see cref="Wireframe2dConfig"/>. Add it after <see cref="RenderPlugin"/>.
/// With a device that is not <see cref="RenderDevice.CanDrawLines"/> it reports that, and shows none.
/// </summary>
public struct Wireframe2dPlugin : IPlugin
{
	private readonly struct Kind : IWireKind<Wireframe2dColor, MeshMaterial2d<Wireframe2dMaterial>, Wireframe2dMaterial>
	{
		public static Color ColorOf(in Wireframe2dColor component) => component.Color;
		public static ref Handle<Wireframe2dMaterial> MaterialOf(ref MeshMaterial2d<Wireframe2dMaterial> component) => ref component.Material;
		public static Wireframe2dMaterial Make(Color color) => new() { Color = color };
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="RenderPlugin"/>.</exception>
	public readonly void Build(App app)
	{
		var device = RenderApp.Of(app).Device;
		if (!app.HasResource<Wireframe2dConfig>())
			app.AddResource(new Wireframe2dConfig());
		if (!Wires.CanDraw(device, nameof(Wireframe2dPlugin)))
			return;
		app.AddPlugin(new Material2dPlugin<Wireframe2dMaterial>
		{
			FragmentShader = app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::wireframe2d", Source = "#import tinyecs::mesh2d\n" + Wires.Fragment }),
		});
		Wires.AddTo<Kind, Mesh2d, Wireframe2d, NoWireframe2d, Wireframe2dColor, MeshMaterial2d<Wireframe2dMaterial>, Wireframe2dMaterial, Wireframe2dConfig>(app, config => (config.Global, config.DefaultColor));
	}
}

/// <summary>Draws edges: the drawer knows it. An entity has it beside a material of its own.</summary>
internal struct Wireframe2dMaterial : IMaterial2d<Wireframe2dMaterial>
{
	public Color Color;
	public readonly AlphaMode2d AlphaMode => AlphaMode2d.Opaque;
	public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color.ToLinear());
}

/// <summary>What the edges of 2D and of 3D have each of their own.</summary>
internal interface IWireKind<TColor, TOf, TMaterial>
{
	static abstract Color ColorOf(in TColor component);
	static abstract ref Handle<TMaterial> MaterialOf(ref TOf component);
	static abstract TMaterial Make(Color color);
}

/// <summary>Shows the edges of meshes by a second material, which the drawer of its type draws as any other: what bends, hides, culls or layers a mesh does the same to its edges.</summary>
internal static class Wires
{
	/// <summary>After the import of <c>tinyecs::mesh2d</c> or <c>tinyecs::mesh3d</c>. No tone curve, as it is no thing of the scene.</summary>
	public const string Fragment = """
		@group(2) @binding(0) var<uniform> color: vec4f;

		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
		#ifdef VISIBILITY_RANGE_DITHER
			tinyecs_visibility_range_dither(in);
		#endif
			return vec4f(color.rgb, 1);
		}
		""";

	/// <summary>False when the device cannot, which is reported.</summary>
	public static bool CanDraw(RenderDevice device, string plugin)
	{
		if (!device.CanDrawLines)
			device.Errors.Add(plugin, "This GPU, or its driver, cannot draw the edges of triangles: there are no wireframes.");
		return device.CanDrawLines;
	}

	public static void AddTo<TKind, TMesh, TWire, TNone, TColor, TOf, TMaterial, TConfig>(App app, Func<TConfig, (bool Global, Color Color)> read)
		where TKind : struct, IWireKind<TColor, TOf, TMaterial>
		where TMesh : struct where TWire : struct where TNone : struct where TColor : struct where TOf : struct where TMaterial : struct where TConfig : class
	{
		// One material for each colour that something has.
		var made = new Dictionary<Color, (Handle<TMaterial> Material, bool IsUsed)>();
		app.AddSystem((
			Query<Data<Read<TColor>, TOf>, Filter<With<TMesh>, With<TWire>, Without<TNone>, Optional<TColor>, Optional<TOf>>> marked,
			Query<Data<Read<TColor>, TOf>, Filter<With<TMesh>, Without<TWire>, Without<TNone>, Optional<TColor>, Optional<TOf>>> others,
			Query<View<TOf>, Filter<Without<TWire>, Without<TNone>>> given,
			Query<View<TOf>, Filter<With<TNone>>> refused,
			Res<TConfig> config, ResMut<Assets<TMaterial>> materials, Commands commands) =>
		{
			var (global, usual) = read(config.Value);
			void Show(ulong entity, Ptr<Read<TColor>> own, Ptr<TOf> has)
			{
				var color = own.IsValid() ? TKind.ColorOf(own.Ref.Value) : usual;
				ref var material = ref CollectionsMarshal.GetValueRefOrAddDefault(made, color, out var isMade);
				if (!isMade)
					material.Material = materials.Value.Add(TKind.Make(color));
				material.IsUsed = true;
				if (has.IsValid())
				{
					TKind.MaterialOf(ref has.Ref) = material.Material;
					return;
				}
				var component = new TOf();
				TKind.MaterialOf(ref component) = material.Material;
				commands.Entity(entity).Insert(component);
			}

			foreach (var (entity, own, has) in marked)
				Show(entity.Ref, own, has);
			if (global)
			{
				foreach (var (entity, own, has) in others)
					Show(entity.Ref, own, has);
			}
			else
			{
				foreach (var (entity, _) in given)
					commands.Entity(entity.Ref).Remove<TOf>();
			}
			foreach (var (entity, _) in refused)
				commands.Entity(entity.Ref).Remove<TOf>();

			foreach (var (color, (material, isUsed)) in made)
			{
				if (isUsed)
				{
					made[color] = (material, false);
					continue;
				}
				materials.Value.Remove(material);
				made.Remove(color);
			}
		}).InStage(Stage.PostUpdate).Build();
	}
}
