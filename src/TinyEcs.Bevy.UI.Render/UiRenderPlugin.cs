using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// Paints the UI of <see cref="UiPlugin"/>, over every camera of its target, and feeds it the target's size and the
/// mouse. Adds <see cref="UiPlugin"/>, measuring text with <see cref="FontTextMeasurer"/>, when the app has not; one the
/// app added needs that measurer too, and is reported when it has none.
/// Add it after <see cref="RenderPlugin"/>, without which nothing is painted, and before
/// <see cref="UiTextEditPlugin"/>, which takes the text measurer when it is added.
/// Text is drawn with the <see cref="Font"/>s of <see cref="UiFontRegistry"/>, which takes a <see cref="Handle{T}"/> of one too; an image is a <see cref="Handle{T}"/> or
/// a <see cref="UiImageDraw"/> in <see cref="UiImage.ImageData"/>. Pages of markup show their images from files, unless
/// <see cref="MarkupHooks.Image"/> is set. With a <see cref="PickingPlugin"/> its nodes with a <see cref="BackgroundColor"/>, a <see cref="Text"/>, a <see cref="UiCustom"/> or <see cref="UiContainsByBounds"/> get pointer events, and hide what is behind them in the window, unless a <see cref="Pickable"/> or
/// <see cref="UiPointerEventsNone"/> lets the pointer through.
/// Root nodes that touch can part or overlap by a pixel at fractional scales: put them in one root.
/// </summary>
public sealed class UiRenderPlugin : IPlugin
{
	/// <summary>Registered in <see cref="UiFontRegistry"/> as id 0, the font of a text that names none.</summary>
	public Font? DefaultFont;

	/// <summary>
	/// Where the UI is painted, the primary window by default: all of it in one place. In another window it follows the mouse while that is there. An image also gives the layout its size,
	/// one unit per pixel, and the position of the mouse in the window is then taken as pixels of the image.
	/// It is painted after the last camera that draws to the image, or before all cameras when none does, so a camera of
	/// a higher <see cref="Camera.Order"/> shows it in the same frame. What the UI shows of another camera's image is of
	/// the last frame when that camera draws later.
	/// </summary>
	public RenderTarget Target;

	/// <summary>What a page of the glyph atlas grows up to, in texels: 16 MB. A frame with more goes on in further pages.</summary>
	internal int LargestGlyphPage = 4096;

	/// <inheritdoc/>
	public void Build(App app)
	{
		if (!app.IsPluginAdded<UiPlugin>())
		{
			var fonts = new UiFontRegistry();
			app.AddPlugin(new UiPlugin { TextMeasurer = new FontTextMeasurer(fonts) });
			// Over UiPlugin's own registry: the measurer needs one before the plugin makes it.
			app.AddResource(fonts);
		}
		else
			// At startup, when the application has set its error handler.
			app.AddSystem((Res<UiTextMeasure> measure) =>
			{
				if (measure.Value.Measurer is SimpleTextMeasurer)
					app.ReportError(nameof(UiRenderPlugin), new InvalidOperationException("The UI is laid out without the fonts it is painted with, so text does not fit: give UiPlugin.TextMeasurer a FontTextMeasurer with a UiFontRegistry, and add that registry as a resource after UiPlugin."));
			}).InStage(Stage.Startup).Build();
		if (DefaultFont is not null)
			app.GetResource<UiFontRegistry>().Register(0, DefaultFont);
		// An app's own measurer may know no Font: it then measures, and this one only paints.
		var measurer = app.GetResource<UiTextMeasure>().Measurer as FontTextMeasurer ?? new FontTextMeasurer(app.GetResource<UiFontRegistry>());
		if (!app.HasResource<Assets<Font>>())
			app.AddResource(new Assets<Font>());
		measurer.Assets = app.GetResource<Assets<Font>>();
		measurer.MissingFont ??= id => app.ReportError(nameof(UiRenderPlugin), new InvalidOperationException($"No Font is registered in UiFontRegistry with the id {id}: its text is not drawn."));
		UiText.RequireMultilineCommand(app);

		app.AddPlugin(new InputPlugin());
		if (!app.HasResource<Assets<Image>>())
			app.AddResource(new Assets<Image>());
		if (!app.HasResource<UiZoom>())
			app.AddResource(new UiZoom());
		// Painted when there is something in them, whether or not their plugins are added.
		if (!app.HasResource<ScrollbarOverlays>())
			app.AddResource(new ScrollbarOverlays());
		if (!app.HasResource<SelfEditOverlay>())
			app.AddResource(new SelfEditOverlay());
		if (!app.HasResource<InputFocus>())
			app.AddResource(new InputFocus());

		var target = Target;
		app.AddPlugin(new UiFingerPlugin());
		app.AddSystem((Query<View<Window>, With<PrimaryWindow>> primary, ResMut<UiFinger> finger) =>
		{
			finger.Value.PrimaryWindow = PickingPlugin.PrimaryOf(primary);
			// Of an image too it is the primary one.
			finger.Value.Window = target.Window != 0 ? target.Window : finger.Value.PrimaryWindow;
		}).InStage(InputPlugin.FeedStage).After(InputPlugin.FeedSet).Before(UiFingerPlugin.Set).Build();
		app.AddSystem((
			Query<View<Window>> windows,
			Query<View<Window>, With<PrimaryWindow>> primary,
			Res<Assets<Image>> images,
			UiMouse mouse,
			Res<UiScale> scale,
			Res<UiZoom> zoom,
			ResMut<UiSurface> surface,
			ResMut<UiPointer> pointer,
			ResMut<InputFocus> focus,
			ResMut<UiLayoutContext> context,
			UiGesturePick pick) =>
		{
			var zoomed = UiSpace.Usable(zoom.Value.Value);
			if (TargetSize(target, windows, primary, images.Value) is { } size)
				(surface.Value.LogicalSize, surface.Value.PhysicalSize) = (size.Logical / zoomed, size.Physical);
			context.Value.MouseToLayout = new(UiSpace.Usable(scale.Value.Value) / zoomed);
			var isOutside = !Follow(mouse.Value, surface.Value, context.Value, pointer.Value, pick, PickingPlugin.PrimaryOf(primary), target);
			context.Value.IsMouseOutside = isOutside;
			Feed(mouse.Value, isOutside, context.Value, pointer.Value);
			focus.Value.IsKeyboardElsewhere = IsKeyboardElsewhere(target, windows, primary, surface.Value);
			context.Value.ScrollDelta = new(0, isOutside ? 0 : mouse.Value.Wheel);
		}).InStage(InputPlugin.FeedStage).After(InputPlugin.FeedSet).After(UiFingerPlugin.Set).Build();

		// After the cameras have their sizes, before the layout.
		app.AddSystem((Query<View<UiTargetCamera>, Without<Parent>> roots, Query<View<Camera, CameraSpawned>, Optional<CameraSpawned>> cameras,
			Query<View<Window>, With<PrimaryWindow>> primary, Res<UiZoom> zoom, ResMut<UiSurface> surface, Local<List<(int Order, int Spawned, UiCameraSurface Surface)>> found) =>
			FindCameras(roots, cameras, PickingPlugin.PrimaryOf(primary), UiSpace.Usable(zoom.Value.Value), surface.Value.Cameras, found.Value))
			.InStage(UiPlugin.UiStage).Before(UiPlugin.PreLayoutSet).Build();
		AddPicking(app, target);
		ViewportNode.AddTo(app, RenderAppOf(app)?.Device.MaxTextureSize ?? int.MaxValue, Target.Image);

		// Each frame, as pages and hooks may come later than this plugin.
		MarkupImages? markup = null;
		app.AddSystem((ResMut<Assets<Image>> images) =>
		{
			if (app.HasResource<MarkupDocuments>())
				(markup ??= new(app.GetResource<MarkupDocuments>(), images.Value,
					RenderAppOf(app)?.Device.MaxTextureSize ?? int.MaxValue, app.ReportError)).SetHooks();
		}).InStage(InputPlugin.FeedStage).SingleThreaded().Build();

		if (RenderAppOf(app) is { } render)
			AddPainting(app, render, target, measurer, LargestGlyphPage);
		else
			app.AddSystem(() =>
			{
				if (RenderAppOf(app) is not null)
					app.ReportError(nameof(UiRenderPlugin), new InvalidOperationException("The UI is not painted: add UiRenderPlugin after RenderPlugin."));
			}).InStage(Stage.Startup).Build();
	}

	private static void FindCameras(Query<View<UiTargetCamera>, Without<Parent>> roots, Query<View<Camera, CameraSpawned>, Optional<CameraSpawned>> cameras,
		ulong primary, float zoom, List<UiCameraSurface> surfaces, List<(int Order, int Spawned, UiCameraSurface Surface)> found)
	{
		found.Clear();
		foreach (var (_, on) in roots)
		{
			var entity = on.Ref.Entity;
			if (entity == 0 || IsKnown(entity) || !cameras.TryGet(entity, out var row))
				continue;
			row.Deconstruct(out _, out var ptr, out var spawned);
			ref readonly var camera = ref ptr.Ref;
			if (!camera.Draws || camera.Kind == Camera.Marker.None)
				continue;
			var (part, target) = (camera.PhysicalViewport, camera.Target);
			found.Add((camera.Order, spawned.IsValid() ? spawned.Ref.Number : 0, new(entity, camera.LogicalViewportSize / zoom, new(part.Width, part.Height),
				target.Image != default ? 0 : target.Window == 0 ? primary : target.Window, camera.LogicalViewportOffset, camera.LogicalViewportSize)));
		}
		// As they draw.
		found.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Spawned.CompareTo(b.Spawned));
		surfaces.Clear();
		foreach (var one in found)
			surfaces.Add(one.Surface);

		bool IsKnown(ulong camera)
		{
			foreach (var one in found)
				if (one.Surface.Camera == camera)
					return true;
			return false;
		}
	}

	// For a PickingPlugin, whenever it is added: without one there are no PointerHits.
	private static void AddPicking(App app, RenderTarget target)
	{
		app.AddStage(PickingPlugin.PickingStage).After(UiPlugin.UiStage).Before(Stage.Last);
		app.AddSystem((UiGesturePick pick, Query<View<Pickable>> pickables, Query<View<Window>, With<PrimaryWindow>> primary, Res<PointerLocations> pointers, Res<UiLayoutContext> context,
			Res<UiSurface> surface, Query<View<ViewportNode, ComputedNode>> viewports, Query<View<Camera, GlobalTransform, RenderLayers, CameraSpawned>, Filter<Optional<RenderLayers>, Optional<CameraSpawned>>> cameras,
			Res<ClearColor> clear, Res<Assets<Image>> images, ResMut<PointerRays> rays, ResMut<PointerHits> hits, Res<UiScale> scale) =>
		{
			foreach (ref readonly var pointer in pointers.Value.Iter())
			{
				var window = pointer.Window == 0 ? PickingPlugin.PrimaryOf(primary) : pointer.Window;
				if (pick.SurfaceAt(surface.Value, window, pointer.Position, target.Image == default && RenderTarget.IsSameWindow(target.Window, window, PickingPlugin.PrimaryOf(primary))) is not { } on)
					continue;
				var at = (pointer.Position - on.Position) * context.Value.MouseToLayout;
				AddHits(pointer.Pointer, on.Camera, at, 0);

				void AddHits(PointerId pointer, ulong camera, Vector2 at, ulong node)
				{
					var hit = pick.TopmostAt(at, camera);
					for (var depth = 0; hit.Found; depth++)
					{
						// Outside of a modal nothing is hit, but nothing behind it either.
						hits.Value.Add(pointer, hit.ModalBlock ? 0 : hit.Entity, new() { Depth = depth, Surface = camera }, float.PositiveInfinity, 0, depth, node);
						if (hit.ModalBlock)
							break;
						// Not from one node into the next: it may show itself.
						if (node == 0 && viewports.TryGet(hit.Entity, out var shown))
						{
							shown.Deconstruct(out PtrRO<ViewportNode> viewport, out var box);
							Enter(pointer, hit.Entity, viewport.Ref.Camera, (box.Ref.ToLocal(at) - box.Ref.Position) / box.Ref.Size);
						}
						if (!pickables.TryGet(hit.Entity, out var row))
							break;
						row.Deconstruct(out PtrRO<Pickable> pickable);
						if (pickable.Ref.ShouldBlockLower)
							break;
						hit = pick.Below(at, hit.PaintOrder, camera);
					}
				}

				// Where in the node: 0 to 1.
				void Enter(PointerId pointer, ulong node, ulong camera, Vector2 part)
				{
					if (ImageOf(camera) is not { } image || !images.Value.TryGet(image, out var picture))
						return;
					var at = part * new Vector2(picture.Width, picture.Height);
					rays.Value.Find(cameras, pointer, new() { Image = image }, at, 0, clear.Value.Value, node);
					// The first that has something there, as in a window.
					var before = hits.Value.Entries.Count;
					for (var i = surface.Value.Cameras.Count - 1; i >= 0 && hits.Value.Entries.Count == before; i--)
					{
						var one = surface.Value.Cameras[i];
						var within = at - one.Position;
						if (ImageOf(one.Camera) == image && within.X >= 0 && within.Y >= 0 && within.X < one.MouseSize.X && within.Y < one.MouseSize.Y)
							AddHits(pointer, one.Camera, within / one.MouseSize * one.LogicalSize * UiSpace.Usable(scale.Value.Value), node);
					}
				}
			}

			Handle<Image>? ImageOf(ulong camera)
			{
				if (!cameras.TryGet(camera, out var row))
					return null;
				row.Deconstruct(out PtrRO<Camera> of, out _, out _, out _);
				return of.Ref.Target.Image == default ? null : of.Ref.Target.Image;
			}
		}).InStage(PickingPlugin.PickingStage).InSet(PickingSystems.Ui).RunIfResourceExists<PointerHits>().Build();
	}

	// One that is disposed is none: RenderPlugin leaves it so when it throws, and a game that has stopped drawing.
	private static RenderApp? RenderAppOf(App app)
		=> app.HasResource<RenderApp>() && app.GetResource<RenderApp>() is { IsDisposed: false } render ? render : null;

	private static void AddPainting(App app, RenderApp render, RenderTarget target, FontTextMeasurer measurer, int largestGlyphPage)
	{
		render.App.AddResource(new ExtractedUi());
		var painter = render.Own(new UiPainter(render.Device, render.App.GetResource<PipelineCache>(), render.App.GetResource<GpuImages>(),
			app.GetResource<Assets<Shader>>(), measurer, target, largestGlyphPage));

		app.AddSystem((
			Res<UiRenderCommands> commands,
			Res<UiSurface> surface,
			Res<UiScale> scale,
			Res<ScrollbarOverlays> bars,
			Res<SelfEditOverlay> edit,
			Query<Data<BorderSideColors>> sides,
			Query<Data<TextSpans>> spans,
			Query<View<TextShadow>> shadows,
			TextDecorations decorations,
			Query<View<Text>, With<TextInput>> edited,
			Query<Data<MultilineText, TextFont, TextColor>, Filter<Optional<TextColor>>> fields,
			Query<View<Camera>> cameras,
			RenderRes<ExtractedUi> extracted) => extracted.Value.Copy(commands.Value, surface.Value, scale.Value, bars.Value, edit.Value, sides, spans, shadows, decorations, edited, fields, cameras))
			.InStage(RenderStages.Extract).Build();

		render.App.AddSystem((Res<ExtractedUi> ui, Res<Outputs> outputs) => painter.PaintWindows(ui.Value, outputs.Value)).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Label("ui:cameras")
			.RunIf((Res<ExtractedUi> ui) => ui.Value.Cameras.Count > 0).Build();
		foreach (var schedule in new[] { RenderSteps.Core2d, RenderSteps.Core3d })
			render.App.AddSystem((Res<ExtractedUi> ui, Res<Outputs> outputs, Res<ExtractedViews> views, Res<CurrentView> current) => painter.PaintImages(ui.Value, outputs.Value, views.Value, current.Value.Index))
				.InStage(schedule).After(Core2d.Composited).RunIf((Res<ExtractedUi> ui) => ui.Value.Cameras.Count > 0).Build();

		var paint = (Res<ExtractedUi> ui, Res<Outputs> outputs) => painter.Paint(ui.Value, outputs.Value);
		if (target.Image == default)
		{
			render.App.AddSystem(paint).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Before("ui:cameras").Build();
			return;
		}
		// Asked of all views, also those that turn out not to fit: the image is cleared before that is known.
		render.App.AddSystem((Res<GpuImages> images, Res<ExtractedViews> views) => images.Value.SetIsUi(target.Image, views.Value.LastOf(target.Image) < 0))
			.InStage(RenderSteps.PrepareAssets).Build();
		// An image is painted before a later camera shows it: after the last that draws to it, or before all when none does.
		render.App.AddSystem(paint).InStage(RenderSteps.Prepare).After(PrepareSets.Phases)
			.RunIf((Res<ExtractedViews> views) => views.Value.LastOf(target.Image) < 0).Build();
		foreach (var schedule in new[] { RenderSteps.Core2d, RenderSteps.Core3d })
			render.App.AddSystem(paint).InStage(schedule).After(Core2d.Composited)
				.RunIf((Res<ExtractedViews> views, Res<CurrentView> current) => views.Value.LastOf(target.Image) == current.Value.Index).Build();
	}

	// Null while there is nothing to fit to: a removed image, a window that is minimised or was just replaced.
	private static (Vector2 Logical, Vector2 Physical)? TargetSize(RenderTarget target, Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary, Assets<Image> images)
	{
		if (target.Image != default)
		{
			if (!images.TryGet(target.Image, out var image))
				return null;
			var size = new Vector2(image.Width, image.Height);
			return (size, size);
		}

		if (!target.TryGetWindow(windows, primary, out var window))
			return null;
		var (width, height) = window.PhysicalSize;
		return window.Handle.System != WindowSystem.None && width > 0 && height > 0 ? (window.LogicalSize, new(width, height)) : null;
	}

	// Finds the surface that the mouse is on; while a button is down it stays the one where that was pressed. False when the mouse is outside of it.
	private static bool Follow(MouseInput mouse, UiSurface surface, UiLayoutContext context, UiPointer pointer, UiGesturePick pick, ulong primary, RenderTarget target)
	{
		var window = mouse.Window == 0 ? primary : mouse.Window;
		// The one in an image goes by the primary window.
		var isOfAll = RenderTarget.IsSameWindow(target.Window, window, primary);
		UiCameraSurface? on = null;
		if (pointer.Down || pointer.RightDown)
		{
			var held = surface.Of(context.PointerCamera);
			if (held.Camera == context.PointerCamera && (held.Camera == 0 ? isOfAll : held.Window == window))
				on = held;
		}
		else if (mouse.IsInside)
			on = pick.SurfaceAt(surface, window, mouse.Position, isOfAll);
		if (on is { } found)
			(context.PointerCamera, context.MouseOrigin) = (found.Camera, found.Position * context.MouseToLayout);
		return mouse.IsInside && on is not null;
	}

	// Whether another window than those of the UI has the focus. When none has, another program has it, and there are no keys at all.
	// Never for an image: any window may show it.
	private static bool IsKeyboardElsewhere(RenderTarget target, Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary, UiSurface surface)
	{
		if (target.Image != default || (target.TryGetWindow(windows, primary, out var own) && own.Focused))
			return false;
		foreach (var (entity, window) in windows)
		{
			if (window.Ref.Focused)
				return !Has(entity.Ref);
		}
		return false;

		bool Has(ulong window)
		{
			foreach (var own in surface.Cameras)
				if (own.Window == window)
					return true;
			return false;
		}
	}

	private static void Feed(MouseInput mouse, bool isOutside, UiLayoutContext context, UiPointer pointer)
	{
		// Outside it stays where it left: the place may be one in another window.
		if (!isOutside)
			pointer.Position = context.ToLayout(mouse.Position);
		pointer.Down = IsDown(MouseButton.Left, pointer.Down);
		pointer.RightDown = IsDown(MouseButton.Right, pointer.RightDown);

		// Down only from a press on: a button held when the window gets the focus is pressed, but its press was not ours.
		bool IsDown(MouseButton button, bool wasDown) => (mouse.IsPressedOnce(button) && !isOutside) || (wasDown && mouse.IsPressed(button));
	}
}

/// <summary>Resource: how large the UI is shown. 2 lays it out in half the target's size and paints it twice as large.</summary>
public sealed class UiZoom
{
	/// <summary>1 unless set.</summary>
	public float Value = 1;
}
