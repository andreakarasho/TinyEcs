using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Draws every <see cref="Sprite"/>, and gives each what it needs and its <see cref="Bounds2d"/>.
/// <see cref="RenderPlugin"/> adds it; it does not work without.
/// </summary>
public struct SpritePlugin : IPlugin
{
	/// <summary>Of <see cref="VisibilitySystems.CalculateBounds"/>: writes the <see cref="Bounds2d"/> of sprites.</summary>
	internal static readonly SystemSet Bounds = new("sprite:bounds");

	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		AddBounds(app);

		var shader = app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::sprite", Source = SpriteShader.Source });
		var white = app.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		render.App.AddResource(new ExtractedSprites(white));
		var drawer = render.Own(new SpriteDrawer(render, shader));

		app.AddSystem((
			Query<View<Sprite, Anchor, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> sprites,
			Res<Assets<Image>> images,
			Res<Assets<TextureAtlasLayout>> layouts,
			RenderRes<ExtractedSprites> extracted) => extracted.Value.Extract(sprites, images.Value, layouts.Value))
			.InStage(RenderStages.Extract).Build();

		render.App.AddSystem((Res<ExtractedSprites> sprites, Res<ExtractedAssets<Image>> images, Res<ExtractedViews> views, Res<RenderPhases> phases)
				=> drawer.Queue(sprites.Value.Quads, images.Value, views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem(() => drawer.Upload()).InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}

	/// <summary>The half that needs no GPU.</summary>
	internal static void AddBounds(App app)
	{
		app.AddPlugin(new CameraPlugin());
		if (!app.HasResource<Assets<TextureAtlasLayout>>())
			app.AddResource(new Assets<TextureAtlasLayout>());

		app.RequireComponent<Sprite, Transform>(() => new Transform());
		app.RequireComponent<Sprite, Visibility>();
		app.RequireComponent<Sprite, Anchor>();
		app.RequireComponent<Sprite, Bounds2d>();

		app.AddSystem((
			Query<Data<Read<Sprite>, Read<Anchor>, Bounds2d>, Empty> sprites,
			Res<Assets<Image>> images,
			Res<Assets<TextureAtlasLayout>> layouts) => CalculateBounds(sprites, images.Value, layouts.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).InSet(Bounds)
			.After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}

	// Every sprite every frame: a write through .Ref, or to its image, leaves no tick to skip the others by.
	private static void CalculateBounds(Query<Data<Read<Sprite>, Read<Anchor>, Bounds2d>, Empty> sprites, Assets<Image> images, Assets<TextureAtlasLayout> layouts)
	{
		foreach (var (sprite, anchor, bounds) in sprites)
		{
			var size = SpriteSlices.Size(sprite.Ref.Value, SpriteSlices.ImageSize(sprite.Ref.Value, images), layouts);
			// One without a size draws nothing, so it does not matter whether it is seen.
			bounds.Ref = SpriteSlices.Bounds(size.GetValueOrDefault(), anchor.Ref.Value.Value);
		}
	}
}

/// <summary>A quad as the shader takes it: an affine transform of the unit square, whose origin is the bottom left.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SpriteInstance
{
	public Vector2 AxisX, AxisY, Origin;
	public float Z;
	/// <summary>Of <see cref="SpriteAlphaMode.Mask"/>.</summary>
	public float Threshold;
	/// <summary>As <see cref="SpriteQuad.Uv"/>.</summary>
	public Rect Uv;
	/// <summary>In sRGB: the shader converts it.</summary>
	public Color Color;
	/// <summary>As <see cref="SpriteQuad.Tiles"/>.</summary>
	public Vector2 Tiles;
	public SpriteFlags Flags;
}

[Flags]
internal enum SpriteFlags : uint
{
	/// <summary>Tiles blend into each other, as the image is smooth.</summary>
	Smooth = 1,
	/// <summary>The image was drawn into, and its colours are multiplied by their alpha already.</summary>
	Premultiplied = 2,
	/// <summary>Past this end of a tiled part, as it is in the image, another part shows what follows there.</summary>
	GoesOnLeft = 4, GoesOnTop = 8, GoesOnRight = 16, GoesOnBottom = 32,
	/// <summary>With <see cref="Premultiplied"/>, as <see cref="GpuImage.IsUi"/>: the shader gets sRGB values.</summary>
	Ui = 64,
}

internal struct ExtractedSpriteQuad
{
	public SpriteInstance Instance;
	public Handle<Image> Image;
	public RenderLayers Layers;
	public SpriteAlphaMode.Kind Alpha;
}

/// <summary>Resource of the render app: the quads of every sprite that some camera sees.</summary>
/// <param name="white">What a sprite without an image shows.</param>
internal sealed class ExtractedSprites(Handle<Image> white)
{
	private readonly List<SpriteQuad> _own = [];

	public readonly List<ExtractedSpriteQuad> Quads = [];

	public void Extract(
		Query<View<Sprite, Anchor, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> sprites,
		Assets<Image> images,
		Assets<TextureAtlasLayout> layouts)
	{
		Quads.Clear();
		foreach (var (spritePtr, anchor, global, seen, layers) in sprites)
		{
			if (!seen.Ref.Value)
				continue;

			ref readonly var sprite = ref spritePtr.Ref;
			ref readonly var world = ref global.Ref.Value;
			_own.Clear();
			SpriteSlices.AppendQuads(sprite, anchor.Ref.Value, SpriteSlices.ImageSize(sprite, images), layouts, _own);
			var own = CollectionsMarshal.AsSpan(_own);
			var first = Quads.Count;
			// Written in place: a quad is large, and there are many.
			CollectionsMarshal.SetCount(Quads, first + own.Length);
			var placed = CollectionsMarshal.AsSpan(Quads)[first..];
			for (var i = 0; i < own.Length; i++)
			{
				ref readonly var quad = ref own[i];
				ref var to = ref placed[i];
				var size = quad.Area.Size;
				to.Instance.AxisX = new Vector2(world.M11, world.M12) * size.X;
				to.Instance.AxisY = new Vector2(world.M21, world.M22) * size.Y;
				to.Instance.Origin = Vector2.Transform(quad.Area.Min, world);
				to.Instance.Z = world.M43;
				to.Instance.Threshold = sprite.AlphaMode.Threshold;
				to.Instance.Uv = quad.Uv;
				to.Instance.Color = sprite.Color;
				to.Instance.Tiles = quad.Tiles;
				to.Instance.Flags = quad.Tiles != Vector2.Zero && images.TryGet(sprite.Image, out var image) && image.Filter == ImageFilter.Linear ? SpriteFlags.Smooth | quad.GoesOn : 0;
				to.Image = sprite.Image == default ? white : sprite.Image;
				to.Layers = layers.IsValid() ? layers.Ref : new();
				to.Alpha = sprite.AlphaMode.Mode;
			}
		}
	}
}

/// <summary>Draws the quads of sprites, one item each: neighbours with the same image and alpha mode in one draw.</summary>
internal sealed unsafe class SpriteDrawer : IDrawer, IDisposable
{
	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly BindGroups _bindGroups;
	private readonly GpuImages _gpuImages;
	private readonly BindGroupLayoutId _viewLayout;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer, _opaque, _mask;
	private readonly GpuBuffer<SpriteInstance> _instances = new("sprites", BufferUsage.Vertex);
	private readonly BindGroupShape _shape = new("Sprite", uiAsBytes: true);
	// By index: a handle that was removed is not extracted, so no two of one index meet.
	private readonly Dictionary<uint, BoundGroup> _images = [];
	private List<ExtractedSpriteQuad> _quads = [];
	private int _layout = -1;

	public SpriteDrawer(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_bindGroups = render.App.GetResource<BindGroups>();
		_gpuImages = render.App.GetResource<GpuImages>();
		_viewLayout = render.App.GetResource<ViewUniforms>().Layout;
		_shader = shader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		_opaque = _pipelines.AddDefines(SpriteShader.Opaque);
		_mask = _pipelines.AddDefines(SpriteShader.Mask);
	}

	public void Queue(List<ExtractedSpriteQuad> quads, ExtractedAssets<Image> images, List<ExtractedView> views, RenderPhases phases)
	{
		// What is bound for an image keeps its texture alive, also when no sprite shows it any more.
		foreach (var image in images.Removed)
		{
			if (_images.Remove(image.Index, out var group))
				group.Dispose();
		}
		foreach (var image in images.Changed)
		{
			if (_images.TryGetValue(image.Index, out var group))
				group.Dispose();
		}

		_quads = quads;
		_instances.Clear();
		for (var view = 0; view < views.Count; view++)
		{
			if (views[view].Is3d)
				continue;
			var area = views[view].WorldArea;
			var layers = views[view].Layers;
			var items = phases[view];
			var all = CollectionsMarshal.AsSpan(quads);
			for (var i = 0; i < all.Length; i++)
			{
				ref readonly var quad = ref all[i];
				if (!layers.Intersects(quad.Layers) || !Meets(area, quad.Instance))
					continue;
				var phase = quad.Alpha switch
				{
					SpriteAlphaMode.Kind.Opaque => items.Opaque,
					SpriteAlphaMode.Kind.Mask => items.AlphaMask,
					_ => items.Transparent,
				};
				phase.Add(new() { Z = quad.Instance.Z, Group = (ulong)quad.Alpha << 32 | quad.Image.Index, Drawer = _drawer, Instance = i });
			}
		}
	}

	public void Prepare(int view, Span<PhaseItem> run)
	{
		var quads = CollectionsMarshal.AsSpan(_quads);
		var bound = ulong.MaxValue;
		SpriteFlags drawnInto = 0;
		foreach (ref var item in run)
		{
			ref var quad = ref quads[item.Instance];
			if (item.Group != bound)
			{
				bound = item.Group;
				Bind(quad.Image);
				drawnInto = !_gpuImages.TryGet(quad.Image, out var image) || image.Srgb.IsNull ? 0
					: image.IsUi ? SpriteFlags.Premultiplied | SpriteFlags.Ui : SpriteFlags.Premultiplied;
			}
			if (drawnInto != 0)
				quad.Instance.Flags |= drawnInto;
			item.Instance = _instances.Add(quad.Instance);
		}
	}

	public void Upload() => _instances.Upload(_device);

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var alpha = (SpriteAlphaMode.Kind)(batch[0].Group >> 32);
		var defines = alpha switch
		{
			SpriteAlphaMode.Kind.Opaque => _opaque,
			SpriteAlphaMode.Kind.Mask => _mask,
			_ => 0,
		};
		var blend = alpha == SpriteAlphaMode.Kind.Blend ? BlendMode.BlendWithDepth : BlendMode.Opaque;
		var image = _images[(uint)batch[0].Group].Group;
		if (image.IsNull || _instances.Buffer.IsNull || !_pipelines.TryGet(new(_shader, _shader, defines, _layout, pass.Format, pass.Samples, blend), out var pipeline))
			return;

		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, image);
		pass.State.SetVertexBuffer(0, _instances.Buffer);
		pass.State.Draw(6, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		foreach (var group in _images.Values)
			group.Dispose();
		_images.Clear();
		_shape.Dispose();
	}

	private static bool Meets(in Rect area, in SpriteInstance quad)
	{
		var center = quad.Origin + (quad.AxisX + quad.AxisY) / 2;
		var reach = (Vector2.Abs(quad.AxisX) + Vector2.Abs(quad.AxisY)) / 2;
		return float.IsFinite(quad.Z) && Vector2.LessThanOrEqualAll(center - reach, area.Max) && Vector2.GreaterThanOrEqualAll(center + reach, area.Min);
	}

	private void Bind(Handle<Image> image)
	{
		if (!_images.TryGetValue(image.Index, out var group))
			_images.Add(image.Index, group = new());
		var builder = _bindGroups.Begin();
		builder.Texture(0, image);
		builder.Sampler(1, image);
		if (!_bindGroups.End(_shape, group))
		{
			group.Dispose(); // null: its sprites are skipped
			return;
		}

		if (_layout < 0)
			_layout = _pipelines.AddLayout([_viewLayout, _shape.Layout], new VertexBuffer(sizeof(SpriteInstance), PerInstance: true,
			[
				new(VertexFormat.Float32x4, 0, 0), new(VertexFormat.Float32x4, 16, 1),
				new(VertexFormat.Float32x4, 32, 2), new(VertexFormat.Float32x4, 48, 3),
				new(VertexFormat.Float32x2, 64, 4), new(VertexFormat.Uint32, 72, 5),
			]));
	}
}
