using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace TinyEcs.Bevy.Render;

/// <summary>Draws every <see cref="Text2d"/>, and gives each what it needs and its <see cref="Bounds2d"/>. <see cref="RenderPlugin"/> adds it.</summary>
internal struct Text2dPlugin : IPlugin
{
	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		AddBounds(app);
		ExtractedAssets<Font>.AddTo(app);

		render.App.AddResource(new ExtractedTexts());
		render.Own(new Text2dDrawer(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::text2d", Source = Text2dDrawer.ShaderSource })));
		app.AddSystem((
			Query<View<Text2d, TextLayoutInfo, Anchor, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> texts,
			Res<TextLines> lines, Res<Assets<Font>> fonts,
			RenderRes<ExtractedTexts> extracted) => extracted.Value.Extract(texts, lines.Value, fonts.Value))
			.InStage(RenderStages.Extract).After(ExtractedAssets<Font>.Extracted).Build();
		render.App.AddSystem((Res<Text2dDrawer> drawer, Res<ExtractedTexts> texts, Res<ExtractedAssets<Font>> fonts, Res<ExtractedViews> views, Res<RenderPhases> phases)
				=> drawer.Value.Queue(texts.Value, fonts.Value.Removed.Count + fonts.Value.Changed.Count > 0, views.Value.Views, phases.Value))
			.InStage(RenderSteps.Queue).Build();
		render.App.AddSystem((Res<Text2dDrawer> drawer) => drawer.Value.Upload())
			.InStage(RenderSteps.Prepare).After(PrepareSets.Phases).Build();
	}

	/// <summary>The half that needs no GPU.</summary>
	internal static void AddBounds(App app)
	{
		app.AddPlugin(new CameraPlugin());
		if (!app.HasResource<Assets<Font>>())
			app.AddResource(new Assets<Font>());
		app.AddResource(new TextLines());

		app.RequireComponent<Text2d, Transform>(() => new Transform());
		app.RequireComponent<Text2d, Visibility>();
		app.RequireComponent<Text2d, Anchor>();
		app.RequireComponent<Text2d, Bounds2d>();
		app.RequireComponent<Text2d, TextLayoutInfo>();

		app.AddSystem((
			Query<Data<Read<Text2d>, Read<Anchor>, Read<TextBounds>, Read<Children>, TextLayoutInfo, Bounds2d>, Filter<Optional<TextBounds>, Optional<Children>>> texts,
			Query<View<Text2dSpan, Children>, Filter<Optional<Children>, Without<Text2d>>> spans,
			Res<Assets<Font>> fonts,
			ResMut<TextLines> lines) => lines.Value.LayOut(app, texts, spans, fonts.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds)
			.After(SpritePlugin.Bounds).After(TilemapPlugin.Bounds).After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}
}

internal struct ExtractedText
{
	public Matrix4x4 World;
	/// <summary>Of its box, in its own space.</summary>
	public Vector2 TopLeft;
	/// <summary>Its lines, letters and runs are those of <see cref="ExtractedTexts"/>.</summary>
	public TextLayoutInfo Layout;
	public Color Color;
	public Justify Justify;
	public RenderLayers Layers;
}

/// <summary>Resource of the render app: every text that some camera sees.</summary>
internal sealed class ExtractedTexts
{
	public readonly List<ExtractedText> Texts = [];
	public readonly List<TextLine> Lines = [];
	public readonly List<char> Letters = [];
	public readonly List<TextRun> Runs = [];

	public void Extract(Query<View<Text2d, TextLayoutInfo, Anchor, GlobalTransform, ViewVisibility, RenderLayers>, Optional<RenderLayers>> texts, TextLines lines, Assets<Font> fonts)
	{
		Texts.Clear();
		Lines.Clear();
		Letters.Clear();
		Runs.Clear();
		foreach (var (text, info, anchor, global, seen, layers) in texts)
		{
			// After it was laid out the text may have been put there, or a font of it replaced: then it comes in the next frame.
			if (!seen.Ref.Value || info.Ref.Count == 0 || info.Ref.Frame != lines.Frame)
				continue;
			var runs = CollectionsMarshal.AsSpan(lines.Runs).Slice(info.Ref.FirstRun, info.Ref.Runs);
			if (!AreThere(runs, fonts))
				continue;
			Texts.Add(new()
			{
				World = global.Ref.Value,
				TopLeft = (new Vector2(-0.5f, 0.5f) - anchor.Ref.Value) * info.Ref.Size,
				Layout = info.Ref with { First = Lines.Count, FirstLetter = Letters.Count, FirstRun = Runs.Count },
				Color = text.Ref.Color,
				Justify = text.Ref.Justify,
				Layers = layers.IsValid() ? layers.Ref : new(),
			});
			Lines.AddRange(CollectionsMarshal.AsSpan(lines.All).Slice(info.Ref.First, info.Ref.Count));
			Letters.AddRange(CollectionsMarshal.AsSpan(lines.Letters).Slice(info.Ref.FirstLetter, info.Ref.Letters));
			Runs.AddRange(runs);
		}

		static bool AreThere(ReadOnlySpan<TextRun> runs, Assets<Font> fonts)
		{
			foreach (ref readonly var run in runs)
			{
				if (!fonts.TryGet(run.Handle, out var font) || font != run.Font)
					return false;
			}
			return true;
		}
	}
}

/// <summary>Resource of the render app: draws the letters of texts, one item each: neighbours of one page of the atlas in one draw.</summary>
internal sealed unsafe class Text2dDrawer : IDrawer, IDisposable
{
	public const string ShaderSource = """
		#import tinyecs::view
		struct Varyings {
			@builtin(position) position: vec4f,
			@location(0) texel: vec2f,
			@location(1) @interpolate(flat) texels: vec4f,
			@location(2) @interpolate(flat) color: vec4f,
		}

		@vertex fn vertex(@builtin(vertex_index) i: u32, @location(0) axes: vec4f, @location(1) origin: vec3f, @location(2) texels: vec4f, @location(3) color: vec4f) -> Varyings {
			var corners = array(vec2f(0, 0), vec2f(1, 0), vec2f(1, 1), vec2f(0, 0), vec2f(1, 1), vec2f(0, 1));
			let corner = corners[i];
			let position = origin.xy + axes.xy * corner.x + axes.zw * corner.y;
			return Varyings(view.clip_from_world * vec4f(position, origin.z, 1), mix(texels.xy, texels.zw, corner), texels, color);
		}

		@group(1) @binding(0) var page: texture_2d<f32>;
		@group(1) @binding(1) var page_sampler: sampler;

		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			// The middle of a pixel that is covered in part may lie outside, over the next letter.
			let at = clamp(in.texel, in.texels.xy, in.texels.zw) / vec2f(textureDimensions(page));
			let alpha = saturate(in.color.a) * textureSampleLevel(page, page_sampler, at, 0).r;
			return vec4f(in.color.rgb * alpha, alpha);
		}
		""";

	/// <summary>As the shader takes it: an affine transform of the unit square, whose origin is the top left.</summary>
	[StructLayout(LayoutKind.Sequential)]
	private struct Glyph
	{
		public Vector2 AxisX, AxisY;
		public Vector3 Origin;
		/// <summary>Of its page: that may still grow.</summary>
		public Rect Texels;
		public Vector4 Color;
	}

	/// <summary>A letter larger than this many pixels is stretched, and a little soft: it would take much of the atlas.</summary>
	internal const float LargestGlyph = 512;

	/// <summary>What a page of the atlas grows up to, in texels: 16 MB.</summary>
	internal int LargestPage = 4096;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GlyphTextures _textures;
	private readonly Handle<Shader> _shader;
	private readonly int _drawer, _pipelineLayout;
	private readonly GpuBuffer<Glyph> _instances = new("text", BufferUsage.Vertex);
	private readonly List<Glyph> _glyphs = [];
	private BindGroupLayoutId _layout;
	private GlyphAtlas? _atlas;
	private readonly BidiText _bidi = new();

	public Text2dDrawer(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_shader = shader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		_layout = _device.CreateLayout("text", [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		_textures = new(_device, render.App.GetResource<GpuImages>(), _layout);
		_pipelineLayout = _pipelines.AddLayout([render.App.GetResource<ViewUniforms>().Layout, _layout], new VertexBuffer(sizeof(Glyph), PerInstance: true,
		[
			new(VertexFormat.Float32x4, 0, 0), new(VertexFormat.Float32x3, 16, 1), new(VertexFormat.Float32x4, 28, 2), new(VertexFormat.Float32x4, 44, 3),
		]));
	}

	/// <param name="forgets">Whether the atlas starts anew: it keeps the fonts of its glyphs, also those that were removed or replaced.</param>
	public void Queue(ExtractedTexts extracted, bool forgets, List<ExtractedView> views, RenderPhases phases)
	{
		_instances.Clear();
		_glyphs.Clear();
		if (extracted.Texts.Count == 0 && _atlas is null)
			return;
		_atlas ??= new(Math.Min(LargestPage, _device.MaxTextureSize));
		_atlas.BeginFrame(forgets);
		for (var view = 0; view < views.Count; view++)
		{
			ref readonly var camera = ref CollectionsMarshal.AsSpan(views)[view];
			if (camera.Is3d)
				continue;
			foreach (ref readonly var text in CollectionsMarshal.AsSpan(extracted.Texts))
			{
				if (float.IsFinite(text.World.M43) && camera.Layers.Intersects(text.Layers))
					Place(text, extracted, camera, phases[view].Transparent, _atlas);
			}
		}
	}

	/// <summary>Adds the letters that a camera sees, each made as large as that camera shows it.</summary>
	private void Place(in ExtractedText text, ExtractedTexts extracted, in ExtractedView view, List<PhaseItem> items, GlyphAtlas atlas)
	{
		// Of its own space, Y down from the top left of the box, in the world: Z is that of the entity, as for a sprite.
		var axisX = new Vector2(text.World.M11, text.World.M12);
		var axisY = -new Vector2(text.World.M21, text.World.M22);
		var origin = Vector2.Transform(text.TopLeft, text.World);
		var z = text.World.M43;
		// And in pixels of the picture, Y down.
		var half = new Vector2(view.Viewport.Width, view.Viewport.Height) / 2;
		var clip = Vector4.Transform(new Vector4(origin, z, 1), view.ClipFromWorld);
		var start = new Vector2(1 + clip.X / clip.W, 1 - clip.Y / clip.W) * half;
		var (right, down) = (Pixels(axisX, view), Pixels(axisY, view));

		var pixelsPerUnit = MathF.Sqrt(MathF.Max(right.LengthSquared(), down.LengthSquared()));
		// An upright text begins at a whole pixel, and its letters are whole pixels from there: they are sharp, and keep their distances when it moves.
		var isUpright = right.X > 0 && down.Y > 0 && MathF.Abs(right.Y) < 1e-3f * right.X && MathF.Abs(down.X) < 1e-3f * down.Y;
		var scale = new Vector2(right.X, down.Y);
		var shift = isUpright ? (Whole(start) - start) / scale : Vector2.Zero;

		var letters = CollectionsMarshal.AsSpan(extracted.Letters).Slice(text.Layout.FirstLetter, text.Layout.Letters);
		var runs = CollectionsMarshal.AsSpan(extracted.Runs).Slice(text.Layout.FirstRun, text.Layout.Runs);
		// shortcut: read again in each frame that shows a text with letters from right to left, keep it with the lines when many do.
		var hasRightToLeft = _bidi.Resolve(letters);
		// Ink is taken to stay within two heights of the pen: a letter with accents reaches over the ascender.
		var largest = 0f;
		foreach (ref readonly var run in runs)
			largest = MathF.Max(largest, run.FontSize);
		var (top, baseline, at) = (0f, 0f, 0);
		foreach (ref readonly var line in CollectionsMarshal.AsSpan(extracted.Lines).Slice(text.Layout.First, text.Layout.Count))
		{
			baseline = top + line.Ascent;
			top += line.Height;
			var isWide = text.Justify == Justify.Justified && line.IsWrapped;
			var widening = isWide ? Widening(line, letters, text.Layout.Size.X) : 0;
			// What fills the box begins at its left, whichever way it is read.
			var room = widening > 0 ? 0 : text.Justify.Shift(text.Layout.Size.X - line.Width, line.IsRightToLeft);
			if (line.Length > 0 && Shows(new(room - 2 * largest, baseline - 2 * largest), new(room + (isWide ? text.Layout.Size.X : line.Width) + 2 * largest, baseline + 2 * largest), view.WorldArea))
				PlaceLine(line, room, view.WorldArea, text, letters, runs, widening);
		}

		void PlaceLine(in TextLine line, float x, in Rect area, in ExtractedText text, ReadOnlySpan<char> letters, ReadOnlySpan<TextRun> runs, float widening)
		{
			while (line.Start >= runs[at].End)
				at++;
			var (font, fontSize) = (runs[at].Font, runs[at].FontSize);
			var (size, color) = (GlyphSize(fontSize * pixelsPerUnit), (runs[at].Color ?? text.Color).ToLinear());
			var (perPixel, reach) = (fontSize / size, 2 * fontSize);
			if (hasRightToLeft)
				_bidi.Place(runs, letters, line, 0, widening);
			var left = x;
			// The advances are those of LineBreaker.
			for (int i = line.Start, previous = -1; i < line.Start + line.Length;)
			{
				if (i >= runs[at].End)
				{
					LineBreaker.Next(runs, i, ref at, ref font, ref fontSize, ref previous);
					(size, color) = (GlyphSize(fontSize * pixelsPerUnit), (runs[at].Color ?? text.Color).ToLinear());
					(perPixel, reach) = (fontSize / size, 2 * fontSize);
				}
				Rune.DecodeFromUtf16(letters[i..], out var rune, out var count);
				var letter = i;
				i += count;
				if (LineBreaker.IsInvisible(rune.Value))
					continue;
				if (hasRightToLeft)
					rune = _bidi.Shown(rune, letter);
				var glyph = font.Glyph(rune.Value);
				if (previous >= 0)
					x += font.Kerning(previous, glyph, fontSize);
				previous = glyph;
				var pen = new Vector2(hasRightToLeft ? left + _bidi.X(letter) : x, baseline);
				x += font.Advance(glyph, fontSize) + (rune.Value == ' ' ? widening : 0);
				if (!Shows(pen - new Vector2(reach), pen + new Vector2(reach), area) || !atlas.TryGet(font, glyph, size, out var slot))
					continue;

				if (isUpright)
					pen = Whole(pen * scale) / scale + shift;
				// With half of the empty texel around it, so that its edges are smooth wherever they lie.
				var texel = perPixel * new Vector2(slot.QuadWidth / slot.Width, slot.QuadHeight / slot.Height);
				var corner = pen + new Vector2(slot.Left, slot.Top) * perPixel - texel / 2;
				var extent = new Vector2(slot.Width + 1, slot.Height + 1) * texel;
				items.Add(new() { Z = z, Group = (ulong)slot.Page, Drawer = _drawer, Instance = _glyphs.Count });
				_glyphs.Add(new()
				{
					AxisX = axisX * extent.X,
					AxisY = axisY * extent.Y,
					Origin = new(origin + axisX * corner.X + axisY * corner.Y, z),
					Texels = new() { Min = new(slot.X - 0.5f, slot.Y - 0.5f), Max = new(slot.X + slot.Width + 0.5f, slot.Y + slot.Height + 0.5f) },
					Color = color,
				});
			}
		}

		// What each space of a line gets, so that it is as wide as the box.
		static float Widening(in TextLine line, ReadOnlySpan<char> letters, float width)
			=> letters.Slice(line.Start, line.Length).Count(' ') is > 0 and var spaces ? MathF.Max(0, width - line.Width) / spaces : 0;

		// Whether some of the rectangle may be in view.
		bool Shows(Vector2 min, Vector2 max, in Rect area)
		{
			var center = (min + max) / 2;
			var middle = origin + axisX * center.X + axisY * center.Y;
			var extent = Vector2.Abs(axisX) * (max.X - center.X) + Vector2.Abs(axisY) * (max.Y - center.Y);
			return Vector2.LessThanOrEqualAll(middle - extent, area.Max) && Vector2.GreaterThanOrEqualAll(middle + extent, area.Min);
		}

		// How far the picture of a point goes when the point goes along a small vector.
		Vector2 Pixels(Vector2 along, in ExtractedView view)
		{
			var to = Vector4.Transform(new Vector4(along, 0, 0), view.ClipFromWorld);
			return new Vector2(to.X - clip.X / clip.W * to.W, clip.Y / clip.W * to.W - to.Y) / clip.W * half;
		}
	}

	/// <summary>
	/// The size in the atlas for one in pixels: near enough not to be seen, and one of a limited number, as a camera that zooms asks for another one in each frame.
	/// </summary>
	internal static float GlyphSize(float pixels)
	{
		if (!(pixels < LargestGlyph))
			return LargestGlyph;
		var step = pixels < 64 ? 0.25f : MathF.ScaleB(1, MathF.ILogB(pixels) - 4);
		return MathF.Round(pixels / step) * step;
	}

	// Halves always go the same way: rounded to even, letters of a text that moves would take turns.
	private static Vector2 Whole(Vector2 pixels) => new(MathF.Floor(pixels.X + 0.5f), MathF.Floor(pixels.Y + 0.5f));

	public void Prepare(int view, Span<PhaseItem> run)
	{
		var glyphs = CollectionsMarshal.AsSpan(_glyphs);
		foreach (ref var item in run)
			item.Instance = _instances.Add(glyphs[item.Instance]);
	}

	public void Upload()
	{
		// Without letters too: the atlas may have given pages back.
		if (_atlas is null)
			return;
		_instances.Upload(_device);
		_textures.Upload(_atlas);
	}

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var page = _textures[(int)batch[0].Group];
		if (page.IsNull || _instances.Buffer.IsNull || !_pipelines.TryGet(new(_shader, _shader, 0, _pipelineLayout, pass.Format, pass.Samples, BlendMode.BlendWithDepth), out var pipeline))
			return;
		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, page);
		pass.State.SetVertexBuffer(0, _instances.Buffer);
		pass.State.Draw(6, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_textures.Dispose();
		_instances.Dispose();
		_device.Release(_layout);
		_layout = default;
	}
}
