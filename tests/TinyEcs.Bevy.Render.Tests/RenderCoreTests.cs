using System.Numerics;
using TinyEcs.Bevy.UI.Render;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

public class RenderCoreTests
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	[GpuFact]
	public void ClearsToColour()
	{
		using var h = new RenderHarness(camera: false);
		var camera = h.SpawnCamera(0, ClearColorConfig.Custom(Color.Red));
		h.Frame();
		foreach (var (x, y) in new[] { (0, 0), (63, 0), (0, 63), (63, 63) })
			Assert.Equal(Red, h.Pixel(x, y));

		h.Get<Camera>(camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(.5f, .5f, .5f));
		h.Frame();
		Assert.InRange(h.Pixel(32, 32).R, 127, 129);
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void OddSizesReadBack()
	{
		using var h = new RenderHarness(37, 5, camera: false);
		h.SpawnCamera(0, ClearColorConfig.Custom(Color.Red));
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Green), new() { X = 36, Y = 4, Width = 1, Height = 1 });
		h.Frame();
		Assert.Equal(37 * 5 * 4, h.Render.ReadImage(h.Target).Length);
		Assert.Equal(Green, h.Pixel(36, 4));
		Assert.Equal(Red, h.Pixel(35, 4));
		Assert.Equal(Red, h.Pixel(36, 3));
	}

	[GpuFact]
	public void ViewportOnlyTouchesItself()
	{
		using var h = new RenderHarness();
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Green), new() { X = 32, Width = 32, Height = 32 });
		h.Frame();
		Assert.Equal(Green, h.Pixel(48, 16));
		Assert.Equal(Black, h.Pixel(16, 16));
		Assert.Equal(Black, h.Pixel(48, 48));
	}

	[GpuFact]
	public void ViewportPastItsTargetIsClamped()
	{
		using var h = new RenderHarness();
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Green), new() { X = 48, Y = -8, Width = 1000, Height = 16 });
		h.SpawnCamera(2, ClearColorConfig.Custom(Color.Red), new() { X = 64, Y = 64, Width = 10, Height = 10 });
		h.Frame();
		Assert.Equal(Green, h.Pixel(63, 7));
		Assert.Equal(Black, h.Pixel(63, 8));
		Assert.Equal(Black, h.Pixel(63, 63));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void NoClearKeepsWhatIsBelow()
	{
		using var h = new RenderHarness(camera: false);
		h.SpawnCamera(0, ClearColorConfig.Custom(Color.Red));
		h.SpawnCamera(1, ClearColorConfig.None);
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
	}

	[GpuFact]
	public void OrderDecides()
	{
		using var h = new RenderHarness(camera: false);
		h.SpawnCamera(5, ClearColorConfig.Custom(Color.Red));
		h.SpawnCamera(-5, ClearColorConfig.Custom(Color.Green));
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
	}

	[GpuFact]
	public void EqualOrderIsBySpawnOrder()
	{
		using var h = new RenderHarness();
		// Ids given back are used again, so an id does not tell when its entity was spawned.
		var ids = new[] { h.Spawn(new Quad()), h.Spawn(new Quad()), h.Spawn(new Quad()) };
		foreach (var id in ids)
			h.App.GetWorld().Delete(id);
		foreach (var color in new[] { Color.Red, Color.Blue, Color.Green })
		{
			h.SpawnCamera(1, ClearColorConfig.Custom(color));
			h.Frame();
		}
		Assert.Equal(Green, h.Pixel(32, 32));
	}

	[GpuFact]
	public void InactiveCameraDrawsNothing()
	{
		using var h = new RenderHarness();
		h.Get<Camera>(h.SpawnCamera(1, ClearColorConfig.Custom(Color.Red))).IsActive = false;
		h.Frame();
		Assert.Equal(Black, h.Pixel(32, 32));
	}

	[GpuFact]
	public void OutputWithoutCameraIsClearColor()
	{
		using var h = new RenderHarness(camera: false);
		h.App.GetResource<ClearColor>().Value = Color.FromHex(0x336699FF);
		h.Frame();
		Assert.Equal((0x33, 0x66, 0x99, 255), h.Pixel(10, 50));
	}

	[GpuFact]
	public void DefaultClearIsTheClearColorResource()
	{
		using var h = new RenderHarness(camera: false);
		h.SpawnCamera(0, ClearColorConfig.Default);
		h.Frame();
		h.App.GetResource<ClearColor>().Value = Color.Green;
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
	}

	[GpuFact]
	public void MsaaOffAndFourBothDraw()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Size = new(32), Turn = 0.3f, Color = new(1, 0, 0, 1) });

		var greys = new Dictionary<Msaa, int>();
		foreach (var msaa in new[] { Msaa.Off, Msaa.Sample4 })
		{
			h.App.GetWorld().Set(h.Camera, msaa);
			h.Frame();
			Assert.Equal(Red, h.Pixel(32, 32));
			Assert.Equal(Black, h.Pixel(2, 2));
			for (var y = 0; y < 64; y++)
			for (var x = 0; x < 64; x++)
				greys[msaa] = greys.GetValueOrDefault(msaa) + (h.Pixel(x, y).R is > 0 and < 255 ? 1 : 0);
		}
		Assert.Equal(0, greys[Msaa.Off]);
		Assert.InRange(greys[Msaa.Sample4], 20, 1000);
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void ItemsDrawWhereTheCameraSeesThem()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Center = new(16, 16), Color = new(1, 0, 0, 1) }); // Y is up
		h.SpawnCamera(1, ClearColorConfig.None, new() { Width = 16, Height = 16 });
		h.Spawn(new Quad { Size = new(4), Color = new(0, 1, 0, 1) });
		h.Frame();
		Assert.Equal(Red, h.Pixel(48, 16));
		Assert.Equal(Black, h.Pixel(48, 48));
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.Equal(Green, h.Pixel(8, 8)); // again, in the middle of the second camera
	}

	[GpuFact]
	public void OpaqueUsesDepthAndTransparentIsUnderNearerOpaque()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Z = 5, Color = new(1, 0, 0, 1), Phase = QuadPhase.Opaque });
		h.Spawn(new Quad { Z = 0, Color = new(0, 1, 0, 1), Phase = QuadPhase.Opaque });
		h.Spawn(new Quad { Z = 2, Size = new(32), Color = new(0, 0, 1, 1) });
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
		Assert.Equal(Blue, h.Pixel(20, 32));
	}

	[GpuFact]
	public void HigherZIsStillInFront()
	{
		foreach (var greenFirst in new[] { false, true })
		{
			using var h = new RenderHarness();
			var back = new Quad { Z = 0, Color = new(1, 0, 0, 1), Phase = QuadPhase.Opaque };
			var front = new Quad { Z = 5, Color = new(0, 1, 0, 1), Phase = QuadPhase.Opaque };
			h.Spawn(greenFirst ? front : back);
			h.Spawn(greenFirst ? back : front);
			h.Frame();
			Assert.Equal(Green, h.Pixel(32, 32));
		}
	}

	[GpuFact]
	public void TransparentBlendsInLinearSpaceOverWhatIsBelow()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Color = new(1, 1, 1, 0.5f) });
		h.Frame();
		Assert.InRange(h.Pixel(32, 32).R, 186, 190);
	}

	[GpuFact]
	public void CameraOnRemovedImageIsSkipped()
	{
		using var h = new RenderHarness();
		var gone = h.Images.Add(Image.NewRenderTarget(16, 16));
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Red), target: gone);
		h.Frame();
		h.Images.Remove(gone);
		h.Frame();
		Assert.Equal(Black, h.Pixel(32, 32));

		// Removed after the cameras were updated.
		var late = h.Images.Add(Image.NewRenderTarget(16, 16));
		h.SpawnCamera(2, ClearColorConfig.Custom(Color.Red), target: late);
		h.App.AddSystem((ResMut<Assets<Image>> images) => { images.Value.Remove(late); }).InStage(Stage.Last).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void ImageThatIsNoRenderTargetIsReportedOnce()
	{
		using var h = new RenderHarness();
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Red), target: h.Images.Add(Image.FromPixels(1, 1, new byte[4])));
		for (var i = 0; i < 3; i++)
			h.Frame();
		var message = Assert.Single(h.Errors).Error.Message;
		Assert.Contains("IsRenderTarget", message);
		Assert.DoesNotContain("camera", message); // the UI draws to images too
		Assert.Equal(Black, h.Pixel(32, 32));
	}

	[GpuFact]
	public void TargetShrunkAfterTheCamerasWereUpdatedIsSkippedNotAnError()
	{
		using var h = new RenderHarness();
		h.App.AddSystem((ResMut<Assets<Image>> images) => { images.Value.GetMut(h.Target).Width = 32; }).InStage(Stage.Last).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal(32 * 64 * 4, h.Render.ReadImage(h.Target).Length);
	}

	private const string BrokenFragment = """
		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			let oops = ;
			return vec4f(0, 1, 0, 1);
		}
		""";

	[GpuFact]
	public void BrokenShaderIsReportedOnce()
	{
		using var h = new RenderHarness();
		var shader = h.Shaders.Add(new Shader { ImportName = "test::wobbly", Source = QuadPlugin.Vertex + BrokenFragment });
		h.Spawn(new Quad { Shader = shader });
		h.Spawn(new Quad { Center = new(20, 0), Size = new(8), Color = new(1, 0, 0, 1) });
		for (var i = 0; i < 5; i++)
			h.Frame();

		var (source, error) = Assert.Single(h.Errors);
		Assert.Contains("test::wobbly", source);
		Assert.Contains("let oops = ;", error.Message);
		Assert.Equal(Black, h.Pixel(32, 32));
		Assert.Equal(Red, h.Pixel(52, 32)); // the rest still draws

		h.Shaders.GetMut(shader).Source = QuadPlugin.Vertex + BrokenFragment.Replace("let oops = ;", "");
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.Single(h.Errors);
	}

	// A uniform of 32 bytes in WGSL, of 16 in the bind group.
	[GpuFact]
	public void UniformSmallerThanItsShaderSkipsOnlyItsItems()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Center = new(20, 0), Size = new(8), Color = new(1, 0, 0, 1) });
		var shader = h.Shaders.Add(new Shader
		{
			ImportName = "test::greedy",
			Source = QuadPlugin.Vertex + """
				struct Params { a: vec4f, b: vec4f }
				@group(1) @binding(0) var<uniform> params: Params;
				@fragment fn fragment(in: Varyings) -> @location(0) vec4f { return params.a + params.b; }
				""",
		});
		h.Spawn(new Quad { Size = new(16), Shader = shader });
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(Red, h.Pixel(52, 32));
		Assert.Equal(Black, h.Pixel(32, 32));
		Assert.Contains("test::greedy", Assert.Single(h.Errors).Source);
	}

	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 1 << 20)]
	private struct Huge;

	[GpuFact]
	public void WrongBindGroupIsReportedByNameAndNotMade()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Color = new(1, 0, 0, 1) });
		var groups = h.Render.App.GetResource<BindGroups>();
		using BindGroupShape twice = new("TwiceMaterial"), huge = new("HugeMaterial");
		using BoundGroup first = new(), second = new();
		var value = new byte[1 << 20]; // no array of a struct this large, and little room on the stack
		for (var i = 0; i < 2; i++)
		{
			var builder = groups.Begin();
			builder.Uniform(0, Vector4.One);
			builder.Uniform(0, Vector4.One);
			Assert.False(groups.End(twice, first));
			Assert.True(first.Group.IsNull);

			builder = groups.Begin();
			builder.Uniform(0, in System.Runtime.CompilerServices.Unsafe.As<byte, Huge>(ref value[0]));
			Assert.False(groups.End(huge, second));
			Assert.True(second.Group.IsNull);
		}
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
		Assert.Equal(["HugeMaterial", "TwiceMaterial"], h.Errors.Select(e => e.Source).Distinct().Order());

		// A pipeline with the layout that failed is not made either.
		var pipelines = h.Render.App.GetResource<PipelineCache>();
		var shader = h.Shaders.Add(new Shader { Source = QuadPlugin.Vertex + "@fragment fn fragment(in: Varyings) -> @location(0) vec4f { return in.color; }" });
		h.Frame();
		var errors = h.Errors.Count;
		var layout = pipelines.AddLayout([h.Render.App.GetResource<ViewUniforms>().Layout, twice.Layout]);
		Assert.False(pipelines.TryGet(new(shader, shader, 0, layout, TextureFormat.Rgba8UnormSrgb, 1, BlendMode.Opaque), out _));
		h.Frame();
		Assert.Equal(errors + 1, h.Errors.Count);
	}

	// wgpu-native ends the process when it is given an entry with nothing in it.
	[GpuFact]
	public void BindGroupWithNothingInAnEntryIsReportedAndNotMade()
	{
		using var h = new RenderHarness();
		var views = h.Render.App.GetResource<ViewUniforms>();
		Assert.True(h.Render.Device.CreateBindGroup("no buffer", views.Layout, [new(3, default(BufferId), size: 64)]).IsNull);
		Assert.True(h.Render.Device.CreateBindGroup("no layout", default, []).IsNull);

		// What draws with such a group draws nothing, and the frame goes on.
		h.Render.App.AddSystem((ResMut<Outputs> outputs, ResMut<Blitter> blitter) =>
		{
			outputs.Value.TryGet(new() { Image = h.Target }, out var output);
			blitter.Value.Draw(default(TextureViewId), output.Srgb, TextureFormat.Rgba8UnormSrgb, BlendMode.Blend, LoadOp.Load, new() { Width = 64, Height = 64 });
		}).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		h.Frame();
		Assert.Equal(["blit", "no buffer", "no layout"], h.Errors.Select(e => e.Source).Order());
		Assert.Contains("3", h.Errors.Single(e => e.Source == "no buffer").Error.Message);
		Assert.Equal(Black, h.Pixel(32, 32));
	}

	// An API that draws at once has no later chance.
	[GpuFact]
	public void UniformsAreSentBeforeTheFirstPass()
	{
		using var h = new RenderHarness();
		var unsent = new List<bool>();
		h.Render.App.AddSystem((Res<BindGroups> groups) => { unsent.Add(groups.Value.HasUnsent); })
			.InStage(RenderSteps.Prepare).After(PrepareSets.Uniforms).Build();
		var materials = h.App.GetResource<Assets<ColorMaterial>>();
		var material = materials.Add(new() { Color = Color.Red });
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(16, 16));
		h.App.GetWorld().Entity().Set(Transform.FromXY(-16, 0)).Set(new Mesh2d { Mesh = mesh }).Set(new MeshMaterial2d<ColorMaterial> { Material = material });
		var image = h.Images.Add(Image.FromPixels(1, 1, [0, 0, 255, 255]));
		h.Spawn(new Sprite { Image = image, CustomSize = new Vector2(16, 16) }, Transform.FromXY(16, 0));

		h.Frame();
		Assert.Equal([false], unsent);
		Assert.Equal((Red, Blue), (h.Pixel(16, 32), h.Pixel(48, 32)));

		materials.GetMut(material).Color = Color.Green;
		h.Frame();
		Assert.Equal([false, false], unsent);
		Assert.Equal((Green, Blue), (h.Pixel(16, 32), h.Pixel(48, 32)));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void BufferTheGpuRefusesIsReportedByName()
	{
		var errors = RenderHarness.Device.Errors;
		var seen = new List<(string Source, Exception Error)>();
		errors.Drain(seen);
		seen.Clear();
		Assert.True(RenderHarness.Device.CreateBuffer("too much", BufferUsage.Vertex, 1UL << 60).IsNull);
		errors.Drain(seen);
		Assert.Equal("too much", Assert.Single(seen).Source);
	}

	// When it is made, and when it has to grow. The UI needs none, and is painted all the same.
	[GpuFact]
	public void RefusedViewBufferCostsTheCamerasOnly()
	{
		using var h = new RenderHarness();
		var screen = h.Images.Add(Image.NewRenderTarget(16, 16));
		h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = screen } });
		h.App.GetWorld().Entity().Set(UI.Node.Default with { Width = UI.Val.Px(16), Height = UI.Val.Px(16) }).Set(new UI.BackgroundColor(UI.Paint.Color.Green));
		h.Spawn(Sprite.FromColor(Color.Red, new(16, 16)));

		void Refused()
		{
			RenderHarness.Device.Refuses = label => label == "views";
			try
			{
				h.Frame();
				h.Frame();
			}
			finally
			{
				RenderHarness.Device.Refuses = null;
			}
			Assert.Equal("views", Assert.Single(h.Errors).Source);
			Assert.Empty(h.Render.App.GetResource<ExtractedViews>().Views);
			Assert.Equal([0, 255, 0, 255], h.Render.ReadImage(screen)[..4]);
		}
		Refused();
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));

		for (var i = 1; i <= 16; i++)
			h.SpawnCamera(i, ClearColorConfig.None);
		h.Get<Camera>(h.Camera).ClearColor = ClearColorConfig.Custom(Color.Green);
		Refused();
		Assert.Equal(Red, h.Pixel(32, 32)); // as it was left
		h.Frame();
		Assert.Equal((Red, Green), (h.Pixel(32, 32), h.Pixel(2, 2)));
		Assert.Single(h.Errors);
	}

	[GpuFact]
	public void BufferIsAsLargeAsWantedOrAsNeeded()
	{
		var errors = new List<(string Source, Exception Error)>();
		var device = RenderHarness.Device;
		device.Errors.Drain(errors);
		errors.Clear();
		foreach (var (wanted, made) in new[] { (100, 100), (int.MaxValue, 10) })
		{
			var count = wanted;
			var buffer = device.CreateBuffer("room", BufferUsage.Vertex, 1024, 10, ref count);
			Assert.Equal((made, (ulong)made * 1024), (count, wgpuBufferGetSize(WgpuDevice.Native(buffer))));
			device.Release(buffer);
		}
		device.Errors.Drain(errors);
		Assert.Empty(errors);

		var none = int.MaxValue;
		Assert.True(device.CreateBuffer("room", BufferUsage.Vertex, 1024, int.MaxValue, ref none).IsNull);
		Assert.True(device.CreateBuffer("room", BufferUsage.Vertex, 1024, int.MaxValue - 1, ref none).IsNull);
		device.Errors.Drain(errors);
		Assert.Equal(["room", "room"], errors.Select(e => e.Source));
	}

	[GpuFact]
	public void ChangedImportRebuildsThePipeline()
	{
		using var h = new RenderHarness();
		var shader = h.Shaders.Add(new Shader
		{
			Source = "#import test::color\n" + QuadPlugin.Vertex + "@fragment fn fragment(in: Varyings) -> @location(0) vec4f { return color(); }",
		});
		h.Spawn(new Quad { Shader = shader });
		h.Frame();
		h.Frame();
		Assert.Contains("test::color", Assert.Single(h.Errors).Error.Message);

		var import = h.Shaders.Add(new Shader { ImportName = "test::color", Source = "fn color() -> vec4f { return vec4f(1, 0, 0, 1); }" });
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));

		h.Shaders.GetMut(import).Source = "fn color() -> vec4f { return vec4f(0, 1, 0, 1); }";
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.Single(h.Errors);
	}

	[GpuFact]
	public void PipelinesOfARemovedShaderAreDropped()
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad { Center = new(-20, 0), Size = new(8) });
		h.Frame();
		var pipelines = h.Render.App.GetResource<PipelineCache>().Count;
		for (var i = 0; i < 3; i++)
		{
			var shader = h.Shaders.Add(new Shader { Source = QuadPlugin.Vertex + QuadPlugin.Fragment });
			var quad = h.Spawn(new Quad { Shader = shader });
			h.Frame();
			Assert.Equal((255, 255, 255, 255), h.Pixel(32, 32));
			h.App.GetWorld().Delete(quad);
			h.Shaders.Remove(shader);
			h.Frame();
			Assert.Equal((Black, (255, 255, 255, 255)), (h.Pixel(32, 32), h.Pixel(12, 32)));
			Assert.Equal(pipelines, h.Render.App.GetResource<PipelineCache>().Count);
		}

		// What still draws with one that is gone draws nothing.
		var gone = h.Shaders.Add(new Shader { Source = QuadPlugin.Vertex + QuadPlugin.Fragment });
		h.Spawn(new Quad { Shader = gone });
		h.Frame();
		h.Shaders.Remove(gone);
		h.Frame();
		h.Frame();
		Assert.Equal(Black, h.Pixel(32, 32));
		Assert.Empty(h.Errors);
	}

	// The module declares what goes from the vertex to the fragment shader, as that of a material's mesh does.
	[GpuFact]
	public void VertexAndFragmentShaderCanImportTheSameModule()
	{
		using var h = new RenderHarness();
		var start = QuadPlugin.Vertex.IndexOf("struct Varyings");
		var varyings = QuadPlugin.Vertex[start..(QuadPlugin.Vertex.IndexOf('}', start) + 1)];
		var vertex = h.Shaders.Add(new Shader { Source = QuadPlugin.Vertex.Replace(varyings, "\n#import test::shared\n") });
		var fragment = h.Shaders.Add(new Shader { Source = "#import test::shared\n@fragment fn fragment(in: Varyings) -> @location(0) vec4f { return in.color * color(); }" });
		h.Spawn(new Quad { Shader = vertex, Fragment = fragment });
		h.Frame();
		Assert.Equal(2, h.Errors.Count); // the module is not there yet: one for each shader

		var shared = h.Shaders.Add(new Shader { ImportName = "test::shared", Source = varyings + "\nfn color() -> vec4f { return vec4f(1, 0, 0, 1); }" });
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));

		h.Shaders.GetMut(shared).Source = varyings + "\nfn color() -> vec4f { return vec4f(0, 1, 0, 1); }";
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.Equal(2, h.Errors.Count);
	}

	[GpuFact]
	public void WrongDrawIsReportedOnceAndTheNextFramesGoOn()
	{
		using var h = new RenderHarness(plugins: app =>
		{
			var render = app.GetResource<RenderApp>();
			var drawer = render.App.GetResource<RenderPhases>().AddDrawer(new NoIndicesDrawer());
			render.App.AddSystem((ResMut<RenderPhases> phases, Local<int> frame) =>
			{
				if (frame.Value++ < 3)
					phases.Value[0].Transparent.Add(new() { Drawer = drawer });
			}).InStage(RenderSteps.Queue).Build();
		});
		h.Spawn(new Quad());
		for (var i = 0; i < 4; i++)
			h.Frame();
		Assert.Equal("camera pass", Assert.Single(h.Errors).Source);
		Assert.Equal((255, 255, 255, 255), h.Pixel(32, 32));
	}

	private sealed class NoIndicesDrawer : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.DrawIndexed(3);
	}

	[GpuFact]
	public void ImageChangeIsUploaded()
	{
		using var h = new RenderHarness();
		var image = h.Images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
		h.Spawn(new Quad { Image = image });
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
		Assert.True(h.GpuImages.TryGet(image, out var before));

		h.Images.GetMut(image).Data = [0, 255, 0, 255];
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.True(h.GpuImages.TryGet(image, out var after));
		Assert.NotEqual(before.Version, after.Version);

		// Another size, and pixels of one byte.
		h.Images.GetMut(image) = Image.FromPixels(3, 1, [255, 255, 255], ImageFormat.R8Unorm);
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
		Assert.True(h.GpuImages.TryGet(image, out after));
		Assert.Equal((3, 1), (after.Width, after.Height));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void WriteGoesToTheTextureThatIsThere()
	{
		using var h = new RenderHarness();
		var image = h.Images.Add(new Image { Width = 3, Height = 2 });
		h.Images.GetMut(image).Write(RectInt.FromSize(1, 0, 2, 1), [1, 2, 3, 4, 5, 6, 7, 8]);
		h.Frame();
		Assert.True(h.GpuImages.TryGet(image, out var before));
		h.Images.GetMut(image).Write(RectInt.FromSize(0, 1, 1, 1), [9, 9, 9, 9]);
		h.Images.GetMut(image).Write(RectInt.FromSize(2, 0, 1, 1), [8, 8, 8, 8]);
		h.Frame();
		Assert.Equal([0, 0, 0, 0, 1, 2, 3, 4, 8, 8, 8, 8, 9, 9, 9, 9, 0, 0, 0, 0, 0, 0, 0, 0], h.Render.ReadImage(image));
		Assert.True(h.GpuImages.TryGet(image, out var after));
		Assert.Equal(before.Texture, after.Texture);
		Assert.NotEqual(before.Version, after.Version);

		// What was written for another size does not fit any more.
		h.Images.GetMut(image).Write(RectInt.FromSize(2, 1, 1, 1), [7, 7, 7, 7]);
		(h.Images.GetMut(image).Width, h.Images.GetMut(image).Height) = (2, 1);
		h.Frame();
		Assert.Equal(new byte[8], h.Render.ReadImage(image));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void RemovedImageIsFreed()
	{
		using var h = new RenderHarness();
		h.Frame();
		var count = h.GpuImages.Count;
		var image = h.Images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
		h.Spawn(new Quad { Image = image });
		h.Frame();
		Assert.Equal(count + 1, h.GpuImages.Count);

		h.Images.Remove(image);
		h.Frame();
		Assert.False(h.GpuImages.TryGet(image, out _));
		Assert.Equal(count, h.GpuImages.Count);
		Assert.Equal(Black, h.Pixel(32, 32));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void ImageThatCannotBeUploadedIsReportedAndDrawsNothing()
	{
		using var h = new RenderHarness();
		var image = h.Images.Add(new Image { Width = 2, Height = 2, Data = new byte[3] });
		var huge = h.Images.Add(new Image { Width = 1 << 20, Height = 1 });
		h.Spawn(new Quad { Image = image });
		h.Frame();
		h.Frame();
		Assert.Equal(2, h.Errors.Count);
		Assert.False(h.GpuImages.TryGet(image, out _));
		Assert.False(h.GpuImages.TryGet(huge, out _));
		Assert.Equal(Black, h.Pixel(32, 32));
	}

	[GpuFact]
	public void AnotherBadImageInAUsedSlotIsReportedToo()
	{
		using var h = new RenderHarness();
		for (var i = 0; i < 2; i++)
		{
			var bad = h.Images.Add(new Image { Width = 2, Height = 2, Data = new byte[3] });
			h.Frame();
			h.Images.Remove(bad);
			h.Frame();
			Assert.Equal(i + 1, h.Errors.Count);
		}
	}

	// Cameras and the UI write sRGB bytes, which it would be sampled without decoding.
	[GpuFact]
	public void LinearImageAsRenderTargetIsReported()
	{
		using var h = new RenderHarness();
		var linear = Image.NewRenderTarget(8, 8);
		linear.Format = ImageFormat.Rgba8Unorm;
		var target = h.Images.Add(linear);
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Red), target: target);
		h.Frame();
		h.Frame();
		Assert.Contains("Rgba8UnormSrgb", Assert.Single(h.Errors).Error.Message);
		Assert.False(h.GpuImages.TryGet(target, out _));
	}

	[GpuFact]
	public void LaterCameraSeesThePictureOfAnEarlierOne()
	{
		using var h = new RenderHarness();
		var picture = h.Images.Add(Image.NewRenderTarget(8, 8));
		var first = h.SpawnCamera(-1, ClearColorConfig.Custom(Color.Red), target: picture);
		h.App.GetWorld().Set(first, Transform.FromXY(1000, 0));
		h.Spawn(new Quad { Image = picture });
		h.Frame();
		Assert.Equal(Red, h.Pixel(32, 32));
	}

	private sealed class Seen { public int Value; }

	[GpuFact]
	public void ExtractSeesThisFramesUpdate()
	{
		using var h = new RenderHarness();
		var written = 0;
		h.Render.App.AddResource(new Seen());
		h.App.AddSystem(() => { written++; }).InStage(Stage.Update).Build();
		h.App.AddSystem((RenderRes<Seen> seen) => { seen.Value.Value = written; }).InStage(RenderStages.Extract).Build();
		for (var frame = 1; frame <= 3; frame++)
		{
			h.Frame();
			Assert.Equal(frame, h.Render.App.GetResource<Seen>().Value);
		}
	}

	[GpuFact]
	public void RenderResIsAWriteOfItsResource()
	{
		using var h = new RenderHarness();
		h.Render.App.AddResource(new Seen());
		h.Render.App.AddResource("other");
		var param = new RenderRes<Seen>();
		Assert.True(param.GetAccess().ConflictsWith(new RenderRes<Seen>().GetAccess()));
		Assert.False(param.GetAccess().ConflictsWith(new RenderRes<string>().GetAccess()));

		param.Initialize(h.App);
		param.Fetch(h.App);
		var replaced = new Seen();
		h.Render.App.AddResource(replaced);
		param.Fetch(h.App);
		Assert.Same(replaced, param.Value);
	}

	[GpuFact]
	public void ErrorOfARenderSystemGoesToTheGameOnce()
	{
		using var h = new RenderHarness();
		h.Render.App.AddSystem(() => throw new InvalidOperationException("boom")).InStage(RenderSteps.Queue).Build();
		h.Render.App.AddSystem(() => throw new InvalidOperationException("late boom")).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(["boom", "late boom"], h.Errors.Select(e => e.Error.Message).Order());
		Assert.Equal(Black, h.Pixel(32, 32));
	}

	[GpuFact]
	public void MessagesThatWereReportedAreNotKeptWithoutEnd()
	{
		using var h = new RenderHarness();
		void Report(string message) => h.Render.Device.Errors.Add("test", message);
		Report("first");
		h.Frame();
		Report("first");
		h.Frame();
		Assert.Single(h.Errors);
		for (var i = 0; i < 2000; i++)
			Report($"message {i}");
		h.Frame();
		Assert.Equal(2001, h.Errors.Count);
		Report("first"); // forgotten since
		h.Frame();
		Assert.Equal(2002, h.Errors.Count);
	}

	[GpuFact]
	public void UiDrawsOverEveryCameraInSrgbSpace()
	{
		using var h = new RenderHarness();
		h.SpawnCamera(1, ClearColorConfig.Custom(Color.Red));
		var render = h.Render.App;
		render.AddSystem((ResMut<Outputs> outputs) =>
		{
			Assert.True(outputs.Value.TryGet(new() { Image = h.Target }, out var output));
			Assert.Equal((64, 64), (output.Width, output.Height));
			h.Render.Device.BeginPass("test", new(output.Unorm, LoadOp.Clear, new(0.5f, 0, 0, 1))).End();
		}).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		h.Frame();
		Assert.InRange(h.Pixel(32, 32).R, 127, 128);
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void WrongPassIsTheSourceOfItsError()
	{
		using var h = new RenderHarness();
		h.Render.App.AddSystem((ResMut<Outputs> outputs) =>
		{
			outputs.Value.TryGet(new() { Image = h.Target }, out var output);
			foreach (var label in new[] { "good pass", "bad pass", "last pass" })
			{
				var pass = h.Render.Device.BeginPass(label, new(output.Unorm, LoadOp.Load));
				if (label == "bad pass")
					pass.Draw(3);
				pass.End();
			}
		}).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		h.Frame();
		h.Frame();
		Assert.Equal("bad pass", Assert.Single(h.Errors).Source);
	}

	[GpuFact]
	public void DisposeTwiceThenUpdate()
	{
		var h = new RenderHarness();
		h.Spawn(new Quad());
		h.Frame();
		h.Render.Dispose();
		h.Render.Dispose();
		h.Images.Add(Image.FromPixels(1, 1, new byte[4]));
		h.Frame();
		Assert.Throws<ObjectDisposedException>(() => h.Render.ReadImage(h.Target));
		Assert.Empty(h.Errors);

		// The device was lent to it.
		using var other = new RenderHarness();
		other.Frame();
		Assert.Equal(Black, other.Pixel(0, 0));
	}

	[GpuFact]
	public unsafe void EveryGpuObjectIsReleased()
	{
		static string Kept()
		{
			WGPUGlobalReport report;
			wgpuDevicePoll(RenderHarness.Device.Device, true, null);
			wgpuGenerateReport(RenderHarness.Device.Instance, &report);
			ref var hub = ref report.hub;
			return $"textures {hub.textures.numAllocated}, views {hub.textureViews.numAllocated}, buffers {hub.buffers.numAllocated}, groups {hub.bindGroups.numAllocated}, "
				+ $"layouts {hub.bindGroupLayouts.numAllocated}/{hub.pipelineLayouts.numAllocated}, samplers {hub.samplers.numAllocated}, "
				+ $"shaders {hub.shaderModules.numAllocated}, pipelines {hub.renderPipelines.numAllocated}, commands {hub.commandBuffers.numAllocated}";
		}

		var before = Kept();
		using (var h = new RenderHarness())
		{
			h.SpawnCamera(1, ClearColorConfig.None, new() { Width = 20, Height = 20 });
			h.Spawn(new Quad { Image = h.Images.Add(Image.FromPixels(1, 1, new byte[4])) });
			h.Spawn(new Quad());
			h.Frame();
			h.Frame();
			var warm = Kept();
			var target = h.Target;
			for (var i = 0; i < 10; i++)
			{
				// Another size each frame, and a new image in place of the last.
				h.Images.GetMut(target).Width = 64 + i % 2;
				h.Images.Remove(h.Images.Add(Image.FromPixels(1, 1, new byte[4])));
				h.Spawn(new Quad());
				h.Frame();
				h.Frame();
			}
			h.Images.GetMut(target).Width = 64;
			h.Frame();
			h.Frame();
			Assert.Equal(warm, Kept());
			Assert.Empty(h.Errors);
		}
		Assert.Equal(before, Kept());
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		using var h = new RenderHarness();
		h.SpawnCamera(1, ClearColorConfig.None, new() { Width = 20, Height = 20 });
		for (var i = 0; i < 100; i++)
			h.Spawn(new Quad { Z = i % 7, Center = new(i % 50 - 25, 0), Phase = (QuadPhase)(i % 3) });

		long before = 0, allocated = 0;
		h.App.AddStage(s_beforeExtract).After(Stage.Last).Before(RenderStages.Extract);
		h.App.AddStage(s_afterRender).After(RenderStages.Render);
		h.App.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); }).InStage(s_beforeExtract).Build();
		h.App.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; }).InStage(s_afterRender).Build();
		for (var i = 0; i < 60; i++)
			h.App.Update();
		allocated = 0;
		for (var i = 0; i < 100; i++)
			h.App.Update();
		Assert.Equal(0, allocated);
		Assert.Empty(h.Errors);
	}

	private static readonly Stage s_beforeExtract = Stage.Custom("BeforeExtract"), s_afterRender = Stage.Custom("AfterRender");

	[GpuFact]
	public void LostDeviceIsReportedOnceAndTheGameGoesOn()
	{
		using var device = WgpuDevice.Create();
		var app = new App(ThreadingMode.Single);
		var errors = new List<string>();
		var updates = 0;
		app.SetErrorHandler((source, error) => errors.Add($"{source}: {error.Message}"));
		app.AddPlugin(new RenderPlugin { Device = device });
		app.AddSystem(() => { updates++; }).InStage(Stage.Update).Build();
		app.GetWorld().Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(8, 8)) } });
		app.Update();
		Assert.Empty(errors);

		wgpuDeviceDestroy(device.Device);
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Contains("lost", Assert.Single(errors));
		Assert.Equal(5, updates);
		app.GetResource<RenderApp>().Dispose();
	}

	[GpuFact]
	public unsafe void NoSystemRunsWhenTheDeviceWasLostBetweenFrames()
	{
		using var device = WgpuDevice.Create();
		var app = new App(ThreadingMode.Single);
		var errors = new List<string>();
		var drawn = 0;
		app.SetErrorHandler((source, error) => errors.Add(error.Message));
		app.AddPlugin(new RenderPlugin { Device = device });
		app.GetResource<RenderApp>().App.AddSystem(() => { drawn++; }).InStage(RenderSteps.Queue).Build();
		app.Update();
		wgpuDeviceDestroy(device.Device);
		app.Update();
		app.Update();
		Assert.Equal(1, drawn);
		Assert.Contains("lost", Assert.Single(errors));
		app.GetResource<RenderApp>().Dispose();
	}

	[Fact]
	public void RenderPluginWithoutADeviceNamesTheOneThatHasIt()
	{
		var app = new App(ThreadingMode.Single);
		Assert.Contains("WgpuPlugin", Assert.Throws<InvalidOperationException>(() => app.AddPlugin(new RenderPlugin())).Message);
		Assert.False(app.HasResource<RenderApp>());
	}

	[Fact]
	public void DrawingBringsNoGraphicsLibrary()
	{
		Type[] drawing = [typeof(RenderPlugin), typeof(Pbr.PbrPlugin), typeof(UiRenderPlugin), typeof(Gltf.GltfFile)];
		Assert.DoesNotContain(drawing.SelectMany(type => type.Assembly.GetReferencedAssemblies()),
			used => used.Name!.Contains("WebGPU") || used.Name.Contains("Wgpu") || used.Name.Contains("Alimer"));
	}

	private static Handle<Image> SpawnRedCamera(App app)
	{
		var target = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(8, 8));
		app.GetWorld().Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Image = target }, ClearColor = ClearColorConfig.Custom(Color.Red) });
		return target;
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void DeviceIsDisposedLastAndOnceWhenTheRenderAppOwnsIt(bool owns)
	{
		var device = new BlankDevice();
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new RenderPlugin { Device = device, OwnsDevice = owns });
		SpawnRedCamera(app);
		app.Update();
		Assert.NotEmpty(device.Live);

		app.GetResource<RenderApp>().Dispose();
		app.GetResource<RenderApp>().Dispose();
		app.Update();
		Assert.Empty(device.Live);
		Assert.Equal(owns ? [0] : [], device.Disposals);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void RenderPluginThatThrowsLeavesNothingOnTheDevice(bool owns)
	{
		var device = new BlankDevice();
		var app = new App(ThreadingMode.Single);
		app.AddSchedule(RenderStages.Extract); // so that it cannot be a stage
		Assert.Throws<InvalidOperationException>(() => app.AddPlugin(new RenderPlugin { Device = device, OwnsDevice = owns }));
		Assert.Empty(device.Live);
		Assert.Contains("MakeLayout", device.Calls); // it had made some before it threw
		Assert.Equal(owns ? [0] : [], device.Disposals);
		app.Update();
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void SecondRenderPluginLeavesItsDeviceToTheCaller()
	{
		BlankDevice first = new(), second = new();
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new RenderPlugin { Device = first, OwnsDevice = true });
		app.AddPlugin(new RenderPlugin { Device = second, OwnsDevice = true });
		Assert.Same(first, app.GetResource<RenderApp>().Device);
		app.GetResource<RenderApp>().Dispose();
		Assert.Equal([0], first.Disposals);
		Assert.Empty(second.Disposals);
		Assert.Empty(first.Mistakes);
		Assert.Empty(second.Mistakes);
	}

	public enum Ended { ThrewBeforeItsSystems, ThrewAfterItsSystems, Disposed }

	/// <summary>Adds all that draws to an app whose <see cref="RenderApp"/> is disposed, by <see cref="RenderPlugin"/> when it threw or by the game, and runs it.</summary>
	private static void DrawAfterTheEnd(IPlugin rendering, Ended how)
	{
		var app = new App(ThreadingMode.Single);
		var errors = new List<string>();
		app.SetErrorHandler((source, error) => errors.Add($"{source}: {error.Message}"));
		if (how == Ended.ThrewBeforeItsSystems)
			app.AddSchedule(RenderStages.Extract);
		if (how == Ended.ThrewAfterItsSystems)
			app.AddResource<Assets<Image>>(null!); // SpritePlugin adds an image
		Assert.Equal(how != Ended.Disposed, Record.Exception(() => app.AddPlugin(rendering)) is not null);
		if (how == Ended.ThrewAfterItsSystems)
			app.AddResource(new Assets<Image>());
		var render = app.GetResource<RenderApp>();
		if (how == Ended.Disposed)
			render.Dispose();

		app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto });
		// They throw without what RenderPlugin had not added yet.
		foreach (var plugin in new IPlugin[] { new Pbr.PbrPlugin(), new Material2dPlugin<DocExamples.StripeMaterial>() })
			Assert.Equal(how != Ended.Disposed, Record.Exception(() => app.AddPlugin(plugin)) is not null);

		var target = SpawnRedCamera(app);
		app.GetWorld().Entity().Set(new Sprite()).Set(Transform.FromXY(0, 0));
		app.GetWorld().Entity().Set(new Mesh2d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Circle(5)) });
		app.GetWorld().Entity().Set(UI.Node.Default).Set(new UI.Text("after"));
		app.AddResource(new UI.Markup.MarkupDocuments()); // its images are limited to what the device takes
		app.Update();
		app.Update();
		Assert.Throws<ObjectDisposedException>(() => render.ReadImage(target));
		Assert.Empty(errors);
	}

	[Theory]
	[InlineData(Ended.ThrewBeforeItsSystems, true)]
	[InlineData(Ended.ThrewBeforeItsSystems, false)]
	[InlineData(Ended.ThrewAfterItsSystems, true)]
	[InlineData(Ended.ThrewAfterItsSystems, false)]
	[InlineData(Ended.Disposed, true)]
	[InlineData(Ended.Disposed, false)]
	public void DrawingAfterTheEndLeavesNothingOnTheDevice(Ended how, bool owns)
	{
		var device = new BlankDevice();
		DrawAfterTheEnd(new RenderPlugin { Device = device, OwnsDevice = owns }, how);
		Assert.Empty(device.LateCalls);
		Assert.Empty(device.Live);
		Assert.Empty(device.Mistakes);
	}

	[GpuTheory]
	[InlineData(Ended.ThrewBeforeItsSystems)]
	[InlineData(Ended.ThrewAfterItsSystems)]
	[InlineData(Ended.Disposed)]
	public void DrawingAfterTheEndDoesNotEndTheProcess(Ended how) => DrawAfterTheEnd(new WgpuPlugin(), how);

	// Those that were opened and not disposed, of the whole process.
	private static int OpenGpus => LiveDevices(null).Count;

	[System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = "s_live")]
	private static extern ref System.Collections.Concurrent.ConcurrentDictionary<nint, WgpuErrors> LiveDevices(WgpuErrors? _);

	[GpuFact]
	public void WgpuPluginDrawsWithoutAWindow()
	{
		var open = OpenGpus;
		var app = new App(ThreadingMode.Single);
		app.SetErrorHandler((source, error) => Assert.Fail($"{source}: {error.Message}"));
		app.AddPlugin(new WgpuPlugin());
		app.AddPlugin(new WgpuPlugin());
		app.AddPlugin(new RenderPlugin());
		Assert.Equal(open + 1, OpenGpus);

		var target = SpawnRedCamera(app);
		app.Update();
		var render = app.GetResource<RenderApp>();
		Assert.Equal([255, 0, 0, 255], render.ReadImage(target)[..4]);

		render.Dispose();
		Assert.Equal(open, OpenGpus);
		render.Dispose();
		render.Device.Dispose();
		app.Update();
	}

	[GpuFact]
	public void WgpuPluginAfterAnotherDeviceOpensNone()
	{
		var shared = RenderHarness.Device;
		var open = OpenGpus;
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new RenderPlugin { Device = shared });
		app.AddPlugin(new WgpuPlugin());
		Assert.Same(shared, app.GetResource<RenderApp>().Device);
		Assert.Equal(open, OpenGpus);
		app.GetResource<RenderApp>().Dispose();
		Assert.Equal(open, OpenGpus);
	}

	[GpuFact]
	public void WgpuPluginClosesItsGpuWhenRenderPluginThrows()
	{
		var open = OpenGpus;
		var app = new App(ThreadingMode.Single);
		app.AddSchedule(RenderStages.Extract);
		Assert.Contains("Extract", Assert.Throws<InvalidOperationException>(() => app.AddPlugin(new WgpuPlugin())).Message);
		Assert.Equal(open, OpenGpus);
		app.Update();
	}

	[WindowsGpuFact]
	public void BackendVariable()
	{
		Assert.Equal("DX12", ReadBackend("dx12"));
		Assert.Equal("Vulkan", ReadBackend("vulkan"));
		// An unknown value is ignored, with a message.
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(ReadBackend("quantum"), "quantum"));
	}

	/// <summary>wgpu takes OpenGL where there is no other, as on a Linux without Vulkan, and draws nothing there.</summary>
	[Fact]
	public void OpenGlOnlyWhenNamed()
	{
		Assert.Equal(WebGPU.WGPUInstanceBackend.Primary, WgpuDevice.BackendsOf(null, out _));
		Assert.Equal(WebGPU.WGPUInstanceBackend.Primary, WgpuDevice.BackendsOf("quantum", out var unknown));
		Assert.Equal("quantum", unknown);
		Assert.Equal(WebGPU.WGPUInstanceBackend.GL, WgpuDevice.BackendsOf("GL", out unknown));
		Assert.Null(unknown);
	}

	// Another process: a device reads the variable once, when it is made.
	private static string ReadBackend(string backend) => ChildProcess.Run(nameof(BackendChild), backend);

	/// <summary>Writes the graphics API and the errors.</summary>
	[ChildFact]
	public void BackendChild()
	{
		using var h = new RenderHarness();
		h.Frame();
		h.Frame();
		var text = RenderHarness.Device.GraphicsApi;
		foreach (var (source, error) in h.Errors)
			text += $" {source} {error.Message}";
		File.WriteAllText(ChildProcess.Result!, text);
	}
}
