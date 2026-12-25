using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What <see cref="RenderDevice"/> promises, of the one that uses wgpu.</summary>
public sealed class WgpuDeviceTests : UiScene
{
	private Handle<Image> Red2x2(bool mipmaps = false) => _h.Images.Add(new Image
	{
		Width = 2, Height = 2, Filter = ImageFilter.Nearest, Mipmaps = mipmaps,
		Data = [255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255],
	});

	private bool HasText()
	{
		for (var y = 0; y < 20; y++)
		for (var x = 0; x < 100; x++)
		{
			if (At(x, y).X > 0)
				return true;
		}
		return false;
	}

	private void FramesWithout(string label, int count = 3)
	{
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			for (var i = 0; i < count; i++)
				_h.Frame();
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}

	[GpuTheory]
	[InlineData("camera view")]
	[InlineData("camera samples view")]
	[InlineData("camera depth view")]
	[InlineData("image view")]
	[InlineData("sampler")]
	[InlineData("glyphs view")]
	public void RefusedViewOrSamplerDrawsNothing(string label)
	{
		Start();
		_h.App.GetWorld().Set(_h.Camera, Msaa.Sample4);
		if (label == "sampler")
			_h.Frame(); // the target has its own then
		var image = Red2x2();
		if (label == "image view")
			label = $"{GpuImages.NameOf(image)} view";
		_h.Spawn(new Sprite { Image = image, CustomSize = new(40) }, new Transform());
		Node(0, 0, 100, 20).Set(new Text("HHH")).Set(new TextFont { Size = 20 }).Set(new TextColor(White));

		FramesWithout(label);
		var isText = label == "glyphs view";
		Is(isText ? Red : Black, (50, 45));
		Assert.Equal(!isText, HasText());
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal((label, "refused by a test"), (source, error.Message));

		_h.Errors.Clear();
		_h.Images.GetMut(_h.Target).Height = 80;
		var picture = _h.Images.GetMut(image);
		(picture.Height, picture.Data) = (1, [255, 0, 0, 255, 255, 0, 0, 255]);
		Frames();
		Is(Red, (50, 45));
		Assert.True(HasText());
	}

	[WindowsGpuFact]
	public void RefusedViewOfTheWindowDrawsNothing()
	{
		using var p = new WindowSurfaceTests.Presenter();
		p.Device.Refuses = label => label == "window view";
		Assert.Equal(0, p.Frames());
		Assert.Equal("window view: refused by a test", Assert.Single(p.Errors));
		p.Device.Refuses = null;
		p.Resize(400, 300);
		Assert.InRange(p.Frames(), 5, 6);
		Assert.Single(p.Errors);
	}

	[GpuFact]
	public void ImageWithARefusedMipmapViewIsDrawnWithoutThem()
	{
		Start();
		var image = Red2x2(mipmaps: true);
		_h.Spawn(new Sprite { Image = image, CustomSize = new(40) }, new Transform());
		FramesWithout("mipmap view", 5);
		Assert.Equal(["mipmap view", GpuImages.NameOf(image)], _h.Errors.Select(e => e.Source));
		Is(Red, (50, 45));
	}

	[GpuTheory]
	[InlineData("ui backdrop view")]
	[InlineData("ui backdrop blur view")]
	public void BackdropWithARefusedViewIsLeftOut(string label)
	{
		Start();
		Box(0, 0, 50, 100, White);
		Node(30, 30, 40, 40).Set(new BackdropBlur { Radius = 4 });
		FramesWithout(label);
		Assert.Equal(label, Assert.Single(_h.Errors).Source);
		Is(White, (49, 50));
		Is(Black, (50, 50));
	}

	[GpuFact]
	public void ReleaseAndWriteOfNoneDoNothing()
	{
		RenderDevice device = RenderHarness.Device;
		var errors = device.Errors.Count;
		device.Release(default(BufferId));
		device.Release(default(TextureId));
		device.Release(default(TextureViewId));
		device.Release(default(SamplerId));
		device.Release(default(BindGroupLayoutId));
		device.Release(default(BindGroupId));
		device.Release(default(PipelineId));
		device.WriteBuffer(default, 0, [1, 2, 3, 4]);
		device.WriteTexture(default, 0, 0, 1, 1, [1, 2, 3, 4], 4);
		Assert.True(device.CreateView("none", default, new(TextureFormat.Rgba8Unorm)).IsNull);
		Assert.Equal(errors, device.Errors.Count);
	}

	[GpuFact]
	public void LayoutsWithTheSameBindingsAreInterchangeable()
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		BindingLayout uniform = new(0, BindingKind.Uniform, ShaderStages.Fragment, 16), sampler = new(1, BindingKind.Sampler, ShaderStages.Fragment);
		BindGroupLayoutId one = device.CreateLayout("one", [uniform, sampler]), other = device.CreateLayout("other", [sampler, uniform]);
		var buffer = device.CreateBuffer("test", BufferUsage.Uniform, 16);
		var sampled = device.CreateSampler("test", new(ImageFilter.Nearest, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false));
		var group = device.CreateBindGroup("test", one, [new(0, buffer), new(1, sampled)]);
		var pipeline = device.CreatePipeline("test", new(s_shader, s_shader, [other], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			var pass = device.BeginPass("test", new(view, LoadOp.Clear));
			pass.SetBindGroup(0, group); // before the pipeline
			pass.SetPipeline(pipeline);
			pass.Draw(3);
			pass.End();
			Assert.True(device.SubmitFrame());
		}));
		device.Release(pipeline);
		device.Release(group);
		device.Release(sampled);
		device.Release(buffer);
		device.Release(one);
		device.Release(other);
		device.Release(view);
		device.Release(texture);
	}

	[GpuFact]
	public void DisposedDeviceDoesNothing() => BlankDeviceTests.UseAfterDispose(WgpuDevice.Create());

	private sealed class NoPipelineDrawer : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.Draw(3);
	}

	private sealed class DrawsNone(Action<PassEncoder> set) : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
		{
			set(pass.Encoder);
			pass.Encoder.Draw(3);
		}
	}

	// Lets a drawer draw before the others, so that nothing is set, while the function says so.
	private void Add(IDrawer drawer, Func<bool> draws)
	{
		var number = _h.Render.App.GetResource<RenderPhases>().AddDrawer(drawer);
		_h.Render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			if (draws())
				phases.Value[0].Transparent.Add(new() { Drawer = number, Z = -1 });
		}).InStage(RenderSteps.Queue).Build();
	}

	[GpuFact]
	public void WhatWasSentInADroppedFrameStays()
	{
		Start();
		var bad = false;
		Add(new NoPipelineDrawer(), () => bad);
		Frames();

		_h.Spawn(new Sprite { Image = Red2x2(), CustomSize = new(20) }, Transform.FromXY(-20, 0));
		var mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(20, 20));
		var material = _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = Color.Blue, AlphaMode = AlphaMode2d.Blend });
		_h.App.GetWorld().Set(_h.Spawn(new Mesh2d { Mesh = mesh }, new MeshMaterial2d<ColorMaterial> { Material = material }), Transform.FromXY(20, 0));
		Node(0, 0, 100, 20).Set(new Text("HHH")).Set(new TextFont { Size = 20 }).Set(new TextColor(White));
		bad = true;
		_h.Frame();
		Assert.Equal("camera pass", Assert.Single(_h.Errors).Source);
		Is(Black, (30, 50), (70, 50));
		Assert.False(HasText());

		bad = false;
		_h.Errors.Clear();
		Frames(1);
		Is(Red, (30, 50));
		Is(Blue, (70, 50));
		Assert.True(HasText());
	}

	[GpuFact]
	public void NewTargetOfADroppedFrameIsClearedInTheNextOne()
	{
		Start(clear: Color.Red);
		var bad = true;
		Add(new NoPipelineDrawer(), () => bad);
		var target = _h.Images.Add(Image.NewRenderTarget(4, 4));
		var other = _h.Images.Add(Image.NewRenderTarget(4, 4));
		_h.Frame();
		Assert.Equal("camera pass", Assert.Single(_h.Errors).Source);
		Assert.Equal([0, 0, 0, 0], _h.Render.ReadImage(target)[..4]);

		bad = false;
		_h.Errors.Clear();
		_h.Images.GetMut(other).IsRenderTarget = false; // no target any more, which is no mistake
		_h.Frame();
		Assert.Equal([255, 0, 0, 255], _h.Render.ReadImage(target)[..4]);
		Assert.Empty(_h.Errors);
	}

	// wgpu keeps a copy of what is written until it is sent something.
	[GpuFact]
	public void WritesOfDroppedFramesDoNotPileUp()
	{
		RenderDevice device = RenderHarness.Device;
		var data = new byte[4 << 20];
		var buffer = device.CreateBuffer("test", BufferUsage.Vertex, (ulong)data.Length);
		static long Memory()
		{
			using var process = System.Diagnostics.Process.GetCurrentProcess();
			return process.PrivateMemorySize64 >> 20;
		}
		void Drop(int frames)
		{
			for (var i = 0; i < frames; i++)
			{
				device.BeginFrame();
				device.WriteBuffer(buffer, 0, data);
				device.DropFrame();
			}
		}
		Drop(10);
		var before = Memory();
		Drop(250); // a GB
		// On a crowded machine the driver gives it back later.
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (Memory() - before > 500 && waited.Elapsed.TotalSeconds < 20)
		{
			Thread.Sleep(50);
			Drop(1); // with a write, as that is what must free it
		}
		Assert.InRange(Memory() - before, long.MinValue, 500);
		device.Release(buffer);
	}

	private static (TextureId Texture, TextureViewId View) Target(int width = 4, int height = 4)
	{
		RenderDevice device = RenderHarness.Device;
		var texture = device.CreateTexture("test", new(width, height, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource | TextureUsage.CopyTarget));
		return (texture, device.CreateView("test", texture, new(TextureFormat.Rgba8Unorm)));
	}

	[GpuFact]
	public void DropAfterSubmitDoesNothing()
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			device.BeginPass("test", new(view, LoadOp.Clear, new(0, 1, 0, 1))).End();
			Assert.True(device.SubmitFrame());
			device.DropFrame();
			device.DropFrame();
		}));
		Assert.Equal([0, 255, 0, 255], device.ReadTexture(texture, 4, 4)![..4]);
		device.Release(view);
		device.Release(texture);
	}

	// A second pass draws over the first by its depth, with a blend that no mode has.
	[GpuFact]
	public void PassThatLoadsDepthGoesOnWithTheOneBefore()
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		var depth = device.CreateTexture("test depth", new(4, 4, TextureFormat.Depth32Float, TextureUsage.Target));
		var depthView = device.CreateView("test depth", depth, new(TextureFormat.Depth32Float));
		PipelineId Pipeline(string z, string color, DepthUse use)
		{
			var stage = new ShaderStage("test", null, $$"""
				@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
					return vec4f(f32((i << 1u) & 2u) * 2.0 - 1.0, 1.0 - f32(i & 2u) * 2.0, {{z}}, 1.0);
				}
				@fragment fn fragment() -> @location(0) vec4f { return vec4f({{color}}); }
				""", []);
			var add = new BlendPart(BlendFactor.One, BlendFactor.One);
			return device.CreatePipeline("test", new(stage, stage, [], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Blend, CullMode.None, false, 0, Custom: new(add, add, use)));
		}
		PipelineId near = default, behind = default, before = default;
		Assert.Empty(ErrorsOf(() =>
		{
			near = Pipeline("0.5", "1.0, 0.0, 0.0, 0.0", DepthUse.TestAndWrite);
			behind = Pipeline("0.2", "0.0, 1.0, 0.0, 0.0", DepthUse.Test);
			before = Pipeline("0.8", "0.0, 0.0, 1.0, 0.0", DepthUse.Test);
			device.BeginFrame();
			var pass = device.BeginPass("first", new(view, LoadOp.Clear, Vector4.UnitW, Depth: depthView, KeepDepth: true));
			pass.SetPipeline(near);
			pass.Draw(3);
			pass.End();
			pass = device.BeginPass("second", new(view, LoadOp.Load, Depth: depthView, LoadDepth: true));
			pass.SetPipeline(behind);
			pass.Draw(3);
			pass.SetPipeline(before);
			pass.Draw(3);
			pass.End();
			Assert.True(device.SubmitFrame());
		}));
		Assert.Equal([255, 0, 255, 255], device.ReadTexture(texture, 4, 4)![..4]);
		foreach (var pipeline in new[] { near, behind, before })
			device.Release(pipeline);
		device.Release(depthView);
		device.Release(depth);
		device.Release(view);
		device.Release(texture);
	}

	[GpuFact]
	public void ReadTextureGivesRowsWithoutGaps()
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target(3, 2);
		byte[] pixels = [.. Enumerable.Range(1, 24).Select(i => (byte)i)];
		device.WriteTexture(texture, 0, 0, 3, 2, pixels, 12);
		Assert.Equal(pixels, device.ReadTexture(texture, 3, 2));
		Assert.Null(device.ReadTexture(default, 3, 2));
		Assert.Null(device.ReadTexture(texture, 0, 2));
		device.Release(view);
		device.Release(texture);
	}

	public static TheoryData<string, Action<PassEncoder>> MistakesInAPass => new()
	{
		{ "it was given a pipeline that is none", pass => pass.SetPipeline(default) },
		{ "it was given a bind group that is none", pass => pass.SetBindGroup(0, default) },
		{ "it was given a vertex buffer that is none or empty", pass => pass.SetVertexBuffer(0, default) },
		{ "it was given a vertex buffer that is none or empty", pass => pass.SetVertexBuffer(0, new(1), size: 0) },
		{ "it was given an index buffer that is none or empty", pass => pass.SetIndexBuffer(default) },
		{ "it was given an index buffer that is none or empty", pass => pass.SetIndexBuffer(new(1), size: 0) },
		{ "it was given a scissor with a negative number", pass => pass.SetScissor(-1, 0, 2, 2) },
		{ "it was given a draw with a negative number", pass => pass.Draw(3, 1, -1) },
		{ "it was given a draw with a negative number", pass => pass.DrawIndexed(-1) },
		{ "it was given a draw with a negative number", pass => pass.DrawIndexedIndirect(new(1), 0, -1) },
		{ "it was given draws that do not begin at a multiple of 4", pass => pass.DrawIndexedIndirect(new(1), 2, 1) },
		{ "it was given draws that do not begin at a multiple of 4", pass => pass.DrawIndexedIndirect(new(1), 2, 0) },
		{ "it was given a buffer of draws that is none", pass => pass.DrawIndexedIndirect(default, 0, 1) },
		{ "it was used after it ended", pass => pass.End() },
		{ "it was used after it ended", pass => { pass.End(); pass.SetViewport(0, 0, 1, 1); } },
		{ "it was used after it ended", pass => { pass.End(); pass.Draw(3); } },
	};

	// Once, with nothing of the frame drawn, and the next one good.
	[GpuTheory]
	[MemberData(nameof(MistakesInAPass))]
	public void MistakeInAPassIsReportedOnce(string message, Action<PassEncoder> mistake)
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		foreach (var isWrong in new[] { true, false })
		{
			Assert.Equal(isWrong ? [("lacking", message)] : [], ErrorsOf(() =>
			{
				device.BeginFrame();
				var pass = device.BeginPass("lacking", new(view, LoadOp.Clear, Vector4.One));
				if (isWrong)
				{
					mistake(pass);
					mistake(pass);
					pass.Draw(3);
				}
				pass.End();
				Assert.Equal(!isWrong, device.CheckFrame());
				device.BeginPass("good", new(view, LoadOp.Load)).End();
				Assert.Equal(!isWrong, device.SubmitFrame());
			}));
			Assert.Equal(isWrong ? 0 : 255, device.ReadTexture(texture, 4, 4)![0]);
		}
		device.Release(view);
		device.Release(texture);
	}

	[GpuFact]
	public void PassThatCannotBeginRecordsNothing()
	{
		var device = RenderHarness.Device;
		var (texture, view) = Target();
		void Refused(string message, TextureViewId target)
		{
			Assert.Equal([("lacking", message)], ErrorsOf(() =>
			{
				var pass = device.BeginPass("lacking", new(target, LoadOp.Clear));
				Assert.True(WgpuDevice.Native(pass).IsNull);
				pass.Draw(3);
				pass.End();
			}));
		}
		Refused("it began outside of a frame", view);
		device.BeginFrame();
		Refused("its target is none", default);
		Assert.Equal([("lacking", "its depth buffer is none")], ErrorsOf(() => device.BeginPass("lacking", new(view, LoadOp.Clear, KeepDepth: true)).End()));
		Assert.Equal([("lacking", "it resolves, but its target is none")], ErrorsOf(() => device.BeginPass("lacking", new(default, LoadOp.Clear, Resolve: view, Depth: view, KeepDepth: true)).End()));
		var open = device.BeginPass("open", new(view, LoadOp.Clear));
		Assert.True(WgpuDevice.Native(open).IsNotNull);
		Refused("it began before the last one ended", view);
		Assert.Empty(ErrorsOf(open.End));
		Assert.True(WgpuDevice.Native(open).IsNull);
		Assert.False(device.SubmitFrame());
		device.Release(view);
		device.Release(texture);
	}

	/// <summary>
	/// Five columns of 4 x 4 pixels, one for each instance, on the shared device. Two meshes share the buffers: a quad has the vertices 2 to 5 and the indices 3 to 8,
	/// a triangle those after them. What nothing draws would cover the first pixel of a column.
	/// </summary>
	private sealed class Columns : IDisposable
	{
		/// <summary>The quad in the columns 1 and 2, nothing, and the triangle in column 4: indices, instances, first index, base vertex and first instance of each.</summary>
		public static readonly uint[] Numbers = [6, 2, 3, 2, 1, 6, 0, 3, 2, 0, 3, 1, 9, 6, 4];

		/// <summary>The same as direct draws.</summary>
		public static void DrawDirectly(PassEncoder pass)
		{
			pass.DrawIndexed(6, 2, 1, 3, 2);
			pass.DrawIndexed(3, 1, 4, 9, 6);
		}

		private readonly RenderDevice _device = RenderHarness.Device;
		private readonly List<Action> _releases = [];
		private readonly TextureId _picture;
		private readonly TextureViewId _target;
		private readonly BufferId _vertices, _indices;
		private readonly PipelineId _pipeline;

		/// <param name="color">What the vertex shader gives, of <c>column</c>, <c>vertex_index</c> and <c>instance_index</c>, all of them numbers. Each triangle has that of its first vertex.</param>
		public Columns(string color)
		{
			Assert.True(_device.CanDrawIndirect);
			(_picture, _target) = Target(20, 4);
			_releases.Add(() => _device.Release(_target));
			_releases.Add(() => _device.Release(_picture));
			_vertices = Buffer<float>(BufferUsage.Vertex, [0, 0, 1, 1, 0, 0, 1, 0, 0, 1, 1, 1, 0, 0, 1, 0, 0, 1]);
			_indices = Buffer<uint>(BufferUsage.Index, [0, 1, 2, 0, 1, 2, 2, 1, 3, 0, 1, 2]);
			ShaderStage shader = new("columns", null, $$"""
				struct Output { @builtin(position) at: vec4f, @location(0) @interpolate(flat) color: vec4f }
				@vertex fn vertex(@location(0) corner: vec2f, @location(1) column: f32, @builtin(vertex_index) vertex: u32, @builtin(instance_index) instance: u32) -> Output {
					let vertex_index = f32(vertex);
					let instance_index = f32(instance);
					return Output(vec4f((column + corner.x) / 5 * 2 - 1, 1 - corner.y * 2, 0, 1), vec4f({{color}}, 0, 255) / 255);
				}
				@fragment fn fragment(in: Output) -> @location(0) vec4f { return in.color; }
				""", []);
			VertexBuffer[] buffers = [new(8, false, [new(VertexFormat.Float32x2, 0, 0)]), new(4, true, [new(VertexFormat.Float32, 0, 1)])];
			PipelineId pipeline = default;
			Assert.Empty(ErrorsOf(() => pipeline = _device.CreatePipeline("columns", s_pipeline with { Vertex = shader, Fragment = shader, Buffers = buffers })));
			_pipeline = pipeline;
			_releases.Add(() => _device.Release(pipeline));
		}

		/// <summary>One with these in it.</summary>
		public BufferId Buffer<T>(BufferUsage usage, T[] data) where T : unmanaged
		{
			var bytes = MemoryMarshal.AsBytes<T>(data);
			var buffer = _device.CreateBuffer("columns", usage, (ulong)bytes.Length);
			_device.WriteBuffer(buffer, 0, bytes);
			_releases.Add(() => _device.Release(buffer));
			return buffer;
		}

		/// <summary>The number of each column.</summary>
		public BufferId Places => Buffer<float>(BufferUsage.Vertex, [0, 1, 2, 3, 4]);

		/// <summary>The red and green of all pixels, after a frame in which nothing is wrong.</summary>
		/// <param name="places">The instances.</param>
		/// <param name="draws">Records the draws.</param>
		/// <param name="before">Records what comes before their pass.</param>
		/// <param name="after">Comes after it, before the frame is submitted.</param>
		public (byte R, byte G)[] Picture(BufferId places, Action<PassEncoder> draws, Action? before = null, Action? after = null)
		{
			Assert.Empty(ErrorsOf(() =>
			{
				_device.BeginFrame();
				before?.Invoke();
				var pass = _device.BeginPass("columns", new(_target, LoadOp.Clear, Vector4.UnitW));
				pass.SetPipeline(_pipeline);
				pass.SetVertexBuffer(0, _vertices);
				pass.SetVertexBuffer(1, places);
				pass.SetIndexBuffer(_indices);
				draws(pass);
				pass.End();
				after?.Invoke();
				Assert.True(_device.SubmitFrame());
			}));
			return [.. _device.ReadTexture(_picture, 20, 4)!.Chunk(4).Select(pixel => (pixel[0], pixel[1]))];
		}

		public void Dispose() => _releases.ForEach(release => release());
	}

	/// <summary>Records a pass with one dispatch.</summary>
	private static void Dispatch(string source, BindGroupLayoutId layout, BindGroupId group, int x)
	{
		RenderDevice device = RenderHarness.Device;
		var pipeline = device.CreateComputePipeline("dispatch", new(new("dispatch", null, source, []), [layout]));
		var pass = device.BeginComputePass("dispatch");
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Dispatch(x, 1);
		pass.End();
		device.Release(pipeline);
	}

	// The numbers and the instances come from a dispatch of the frame, and both buffers are let go of before it is sent.
	private static void DrawsWhatADispatchWrote(string color, Func<int, int, (int, int)> expected)
	{
		RenderDevice device = RenderHarness.Device;
		using Columns columns = new(color);
		var direct = columns.Picture(columns.Places, Columns.DrawDirectly);
		var wanted = columns.Buffer(BufferUsage.Storage, Columns.Numbers);
		var draws = device.CreateBuffer("draws", BufferUsage.Indirect | BufferUsage.Storage, 60);
		var places = device.CreateBuffer("places", BufferUsage.Vertex | BufferUsage.Storage, 20);
		var layout = device.CreateLayout("draws",
			[new(0, BindingKind.Storage, ShaderStages.Compute), new(1, BindingKind.StorageWrite, ShaderStages.Compute, 60), new(2, BindingKind.StorageWrite, ShaderStages.Compute, 20)]);
		var group = device.CreateBindGroup("draws", layout, [new(0, wanted), new(1, draws), new(2, places)]);
		var indirect = columns.Picture(places, pass => pass.DrawIndexedIndirect(draws, 0, 3), before: () => Dispatch("""
			@group(0) @binding(0) var<storage, read> wanted: array<u32>;
			@group(0) @binding(1) var<storage, read_write> draws: array<u32, 15>;
			@group(0) @binding(2) var<storage, read_write> places: array<f32, 5>;
			@compute @workgroup_size(1) fn compute(@builtin(global_invocation_id) id: vec3u) {
				draws[id.x] = wanted[id.x];
				if (id.x < 5) {
					places[id.x] = f32(id.x);
				}
			}
			""", layout, group, 15), after: () =>
		{
			device.Release(group);
			device.Release(draws);
			device.Release(places);
		});
		device.Release(layout);
		Assert.Equal(direct, indirect);
		// The upper left pixel of each column.
		Assert.Equal([(0, 0), expected(2, 1), expected(2, 2), (0, 0), expected(6, 4)], Enumerable.Range(0, 5).Select(column => ((int, int))indirect[column * 4]));
	}

	[GpuFact]
	public void IndirectDrawIsTheSameAsDirect() => DrawsWhatADispatchWrote("column * 40 + 10, 200", (_, instance) => (instance * 40 + 10, 200));

	[GpuFact]
	public void VertexIndexOfAnIndirectDraw() => DrawsWhatADispatchWrote("vertex_index * 20, instance_index * 40", (vertex, instance) => (vertex * 20, instance * 40));

	// The numbers come from the CPU.
	[GpuFact]
	public void OffsetAndCountAreFollowed()
	{
		using Columns columns = new("column * 40 + 10, 200");
		var draws = columns.Buffer(BufferUsage.Indirect, [.. Columns.Numbers[..5], .. Columns.Numbers[10..], .. Columns.Numbers[..5]]);
		var places = columns.Places;
		Assert.Equal(columns.Picture(places, pass => pass.DrawIndexed(3, 1, 4, 9, 6)), columns.Picture(places, pass => pass.DrawIndexedIndirect(draws, 20, 1)));
		Assert.Equal(columns.Picture(places, Columns.DrawDirectly), columns.Picture(places, pass => pass.DrawIndexedIndirect(draws, 0, 2)));
		Assert.All(columns.Picture(places, pass => pass.DrawIndexedIndirect(draws, 20, 0)), pixel => Assert.Equal((0, 0), pixel));
	}

	// Best effort, as for all draws: wgpu can tell.
	[GpuTheory]
	[InlineData(BufferUsage.Indirect, 24, 2)]
	[InlineData(BufferUsage.Indirect, 44, 1)]
	[InlineData(BufferUsage.Storage, 0, 1)]
	public void WrongIndirectDrawIsReported(BufferUsage usage, ulong offset, int count)
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		var buffer = device.CreateBuffer("draws", usage, 60);
		var pipeline = device.CreatePipeline("test", s_pipeline);
		var indices = device.CreateBuffer("indices", BufferUsage.Index, 12);
		var (source, message) = Assert.Single(ErrorsOf(() =>
		{
			device.BeginFrame();
			var pass = device.BeginPass("lacking", new(view, LoadOp.Clear, Vector4.One));
			pass.SetPipeline(pipeline);
			pass.SetIndexBuffer(indices);
			pass.DrawIndexedIndirect(buffer, offset, count);
			pass.End();
			Assert.False(device.SubmitFrame());
		}));
		Assert.Equal("lacking", source);
		Assert.Contains("DrawIndirect", message);
		device.Release(indices);
		device.Release(pipeline);
		device.Release(buffer);
		device.Release(view);
		device.Release(texture);
	}

	[GpuFact]
	public void ProbeReadsWhatWasWritten()
	{
		RenderDevice device = RenderHarness.Device;
		var bytes = new byte[4096];
		new Random(1).NextBytes(bytes);
		var words = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
		var buffer = device.CreateBuffer("probed", BufferUsage.Storage, 4096);
		var layout = device.CreateLayout("probed", [new(0, BindingKind.StorageWrite, ShaderStages.Compute, 4096)]);
		var group = device.CreateBindGroup("probed", layout, [new(0, buffer)]);
		static string Shader(string value) => $$"""
			@group(0) @binding(0) var<storage, read_write> words: array<u32, 1024>;
			@compute @workgroup_size(64) fn compute(@builtin(global_invocation_id) id: vec3u) { words[id.x] = {{value}}; }
			""";
		byte[] written = [], dispatched = [], dropped = [], patched = [];
		Assert.Empty(ErrorsOf(() =>
		{
			Assert.Equal(new byte[4096], BufferProbe.Read(device, buffer, 4096)); // what never was written is zero
			device.WriteBuffer(buffer, 0, bytes);
			written = BufferProbe.Read(device, buffer, 4096);

			// What the CPU writes in a frame is there for its dispatches, and each of these sees what the one before it wrote.
			device.WriteBuffer(buffer, 0, new byte[4096]);
			device.BeginFrame();
			device.WriteBuffer(buffer, 0, bytes);
			Dispatch(Shader("words[id.x] * 3 + 1"), layout, group, 16);
			Dispatch(Shader("words[id.x] ^ (id.x * 2654435761u)"), layout, group, 16);
			Assert.True(device.SubmitFrame());
			dispatched = BufferProbe.Read(device, buffer, 4096);

			device.BeginFrame();
			Dispatch(Shader("0"), layout, group, 16);
			device.DropFrame();
			dropped = BufferProbe.Read(device, buffer, 4096);

			device.WriteBuffer(buffer, 8, [1, 2, 3, 4]); // the rest stays
			patched = BufferProbe.Read(device, buffer, 4096);
		}));
		Assert.Equal(bytes, written);
		for (var i = 0; i < words.Length; i++)
			words[i] = words[i] * 3 + 1 ^ (uint)i * 2654435761;
		Assert.Equal(bytes, dispatched);
		Assert.Equal(bytes, dropped);
		new byte[] { 1, 2, 3, 4 }.CopyTo(bytes, 8);
		Assert.Equal(bytes, patched);
		Assert.Equal(bytes[..12], BufferProbe.Read(device, buffer, 12));
		device.Release(group);
		device.Release(layout);
		device.Release(buffer);
	}

	// A cube filled by Image.CubeDirection shows each direction where the GPU looks for it.
	[GpuFact]
	public void CubeIsSeenByDirection()
	{
		RenderDevice device = RenderHarness.Device;
		const int Size = 32;
		Vector3[] directions = [new(1, 0.3f, -0.6f), new(-1, 0.5f, 0.2f), new(0.4f, 1, 0.7f), new(-0.3f, -1, 0.6f), new(0.2f, 0.6f, 1), new(0.7f, -0.4f, -1)];
		var texture = device.CreateTexture("cube", new(Size, Size, TextureFormat.Rgba16Float, TextureUsage.Sampled | TextureUsage.CopyTarget, Layers: 6));
		var cube = device.CreateView("cube", texture, new(TextureFormat.Rgba16Float, Kind: ViewKind.Cube));
		Vector4[] shown = [];
		Assert.Empty(ErrorsOf(() =>
		{
			for (var face = 0; face < 6; face++)
			{
				var pixels = CubeImageTests.Floats(Size, Size, (x, y) => new(Vector3.Normalize(Image.CubeDirection(face, (x + 0.5f) / Size * 2 - 1, (y + 0.5f) / Size * 2 - 1)) / 2 + new Vector3(0.5f), 1));
				device.WriteTexture(texture, 0, 0, Size, Size, pixels.Data, Size * 8, face);
			}
			shown = CubeProbe.See(cube, 0, directions);
		}));
		for (var i = 0; i < directions.Length; i++)
		{
			var expected = new Vector4(Vector3.Normalize(directions[i]) / 2 + new Vector3(0.5f), 1);
			Assert.True(Vector4.Distance(expected, shown[i]) < 2 / 255f, $"{i}: expected {expected}, got {shown[i]}");
		}
		device.Release(cube);
		device.Release(texture);
	}

	[GpuFact]
	public void CubeOfFiveLayersIsRefused()
	{
		RenderDevice device = RenderHarness.Device;
		var texture = device.CreateTexture("five", new(4, 4, TextureFormat.Rgba16Float, TextureUsage.Sampled | TextureUsage.CopyTarget, Layers: 5));
		var view = new TextureViewId(1);
		Assert.Equal("five view", Assert.Single(ErrorsOf(() => view = device.CreateView("five view", texture, new(TextureFormat.Rgba16Float, Kind: ViewKind.Cube)))).Source);
		Assert.True(view.IsNull);
		Assert.NotEmpty(ErrorsOf(() => device.WriteTexture(texture, 0, 0, 1, 1, new byte[8], 8, layer: 5)));
		device.Release(texture);
	}

	// Two layers of one texture, each drawn in a pass of its own, and both read in a third.
	[GpuFact]
	public void DepthAloneIsKeptByLayer()
	{
		RenderDevice device = RenderHarness.Device;
		var (target, targetView) = Target();
		var texture = device.CreateTexture("depth", new(4, 4, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled, Layers: 2));
		var all = device.CreateView("depth", texture, new(TextureFormat.Depth32Float, Kind: ViewKind.Array));
		TextureViewId[] layers = [device.CreateView("depth", texture, new(TextureFormat.Depth32Float, Layer: 0)), device.CreateView("depth", texture, new(TextureFormat.Depth32Float, Layer: 1))];
		var sampler = device.CreateSampler("depth", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false, Compares: true));
		var layout = device.CreateLayout("depth", [new(0, BindingKind.DepthTextureArray, ShaderStages.Fragment), new(1, BindingKind.ComparisonSampler, ShaderStages.Fragment)]);
		var group = device.CreateBindGroup("depth", layout, [new(0, all), new(1, sampler)]);
		static ShaderStage Shader(string depth) => new("depth", null, $$"""
			@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
				return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, {{depth}}, 1);
			}
			// Leaves the right half as it was.
			@fragment fn fragment(@builtin(position) at: vec4f) {
				if (at.x > 2) {
					discard;
				}
			}
			""", []);
		// The first layer is 0.5 deep in its left half. The second one as deep as the near plane, where the GPU can by something in front of it.
		PipelineDescriptor described = new(Shader("0.5"), Shader("0.5"), [], [], TextureFormat.None, 1, BlendMode.DepthOnly, CullMode.None, false, 0);
		var (discards, clamps) = (device.CreatePipeline("depth", described),
			device.CreatePipeline("depth", described with { Vertex = Shader(device.CanClampDepth ? "2" : "1"), Fragment = default, ClampsDepth = device.CanClampDepth }));
		var shows = device.CreatePipeline("shows", s_pipeline with
		{
			Groups = [layout],
			Vertex = Shader("0"),
			Fragment = new("shows", null, """
				@group(0) @binding(0) var depth: texture_depth_2d_array;
				@group(0) @binding(1) var compares: sampler_comparison;
				@fragment fn fragment(@builtin(position) at: vec4f) -> @location(0) vec4f {
					return vec4f(textureSampleCompareLevel(depth, compares, at.xy / 4, 0, 0.4), textureSampleCompareLevel(depth, compares, at.xy / 4, 0, 0.5),
						textureSampleCompareLevel(depth, compares, at.xy / 4, 1, 0.99), textureSampleCompareLevel(depth, compares, at.xy / 4, 1, 1));
				}
				""", []),
		});
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			foreach (var (layer, pipeline) in new[] { (0, discards), (1, clamps) })
			{
				var pass = device.BeginPass("depth", new(default, LoadOp.Clear, Depth: layers[layer], KeepDepth: true));
				pass.SetPipeline(pipeline);
				pass.Draw(3);
				pass.End();
			}
			var last = device.BeginPass("shows", new(targetView, LoadOp.Clear));
			last.SetPipeline(shows);
			last.SetBindGroup(0, group);
			last.Draw(3);
			last.End();
			Assert.True(device.SubmitFrame());
		}));
		var pixels = device.ReadTexture(target, 4, 4)!;
		Assert.Equal((byte[])[0, 255, 0, 255], pixels[..4]);
		Assert.Equal((byte[])[255, 255, 0, 255], pixels[12..16]);

		foreach (var view in (TextureViewId[])[targetView, all, .. layers])
			device.Release(view);
		foreach (var pipeline in new[] { discards, clamps, shows })
			device.Release(pipeline);
		device.Release(group);
		device.Release(layout);
		device.Release(sampler);
		device.Release(texture);
		device.Release(target);
	}

	/// <summary>Textures of 4 x 1 pixels and what draws into them, on the shared device. All is released at the end.</summary>
	private sealed class Bench : IDisposable
	{
		private readonly RenderDevice _device = RenderHarness.Device;
		private readonly List<Action> _releases = [];

		public (TextureId Texture, TextureViewId View) Make(TextureFormat format, int samples = 1)
		{
			var usage = TextureUsage.Target | TextureUsage.Sampled | (samples == 1 && format != TextureFormat.Depth32Float ? TextureUsage.CopySource : 0);
			var texture = _device.CreateTexture("bench", new(4, 1, format, usage, Samples: samples));
			var view = _device.CreateView("bench", texture, new(format));
			_releases.Add(() => _device.Release(view));
			_releases.Add(() => _device.Release(texture));
			return (texture, view);
		}

		/// <summary>Covers the target. The instances 0, 1 and 2 are 0.4, 0.5 and 0.6 deep.</summary>
		public PipelineId Pipeline(TextureFormat format, int samples, BlendMode blend, TextureFormat second = TextureFormat.None, string first = "1, 0.5, 0, 1")
		{
			ShaderStage shader = new("bench", null, $$"""
				struct Output { @location(0) first: vec4f, @location(1) second: vec2f }
				@vertex fn vertex(@builtin(vertex_index) i: u32, @builtin(instance_index) step: u32) -> @builtin(position) vec4f {
					var depths = array(0.4, 0.5, 0.6);
					return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, depths[step], 1);
				}
				@fragment fn fragment() -> Output { return Output(vec4f({{first}}), vec2f(0.25, -0.5)); }
				""", []);
			var pipeline = _device.CreatePipeline("bench", new(shader, shader, [], [], format, samples, blend, CullMode.None, false, 0, SecondFormat: second));
			_releases.Add(() => _device.Release(pipeline));
			return pipeline;
		}

		/// <summary>Records a pass that covers the target, 0.5 deep.</summary>
		public void Draw(in PassDescriptor described, PipelineId pipeline)
		{
			var pass = _device.BeginPass("draws", described);
			pass.SetPipeline(pipeline);
			pass.Draw(3, 1, 1);
			pass.End();
		}

		/// <summary>Records a pass that draws the first pixel 0.4 deep, the second 0.5, the third 0.6, and the fourth not.</summary>
		public void DrawSteps(in PassDescriptor described, PipelineId pipeline)
		{
			var pass = _device.BeginPass("steps", described);
			pass.SetPipeline(pipeline);
			for (var step = 0; step < 3; step++)
			{
				pass.SetScissor(step, 0, 1, 1);
				pass.Draw(3, 1, step);
			}
			pass.End();
		}

		/// <summary>Records a pass in which a shader loads the first sample of the first pixel. <see cref="Read"/> gives that once the frame was sent.</summary>
		public TextureId Load(TextureViewId view, BindingKind kind)
		{
			var type = kind switch
			{
				BindingKind.DepthTexture => "texture_depth_2d",
				BindingKind.MultisampledDepthTexture => "texture_depth_multisampled_2d",
				BindingKind.MultisampledTexture => "texture_multisampled_2d<f32>",
				_ => "texture_2d<f32>",
			};
			// Two numbers in each pixel, as only pixels of four bytes are read back.
			ShaderStage shader = new("loads", null, $$"""
				@group(0) @binding(0) var loaded: {{type}};
				@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
					return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, 0, 1);
				}
				@fragment fn fragment(@builtin(position) at: vec4f) -> @location(0) vec4f {
					let value = vec4f(textureLoad(loaded, vec2i(0, 0), 0));
					return select(value.zwzw, value.xyxy, at.x < 1);
				}
				""", []);
			var layout = _device.CreateLayout("loads", [new(0, kind, ShaderStages.Fragment)]);
			var group = _device.CreateBindGroup("loads", layout, [new(0, view)]);
			var pipeline = _device.CreatePipeline("loads", s_pipeline with { Vertex = shader, Fragment = shader, Groups = [layout], Format = TextureFormat.Rg16Float });
			_releases.Add(() => _device.Release(pipeline));
			_releases.Add(() => _device.Release(group));
			_releases.Add(() => _device.Release(layout));
			var (texture, target) = Make(TextureFormat.Rg16Float);
			var pass = _device.BeginPass("loads", new(target, LoadOp.Clear));
			pass.SetPipeline(pipeline);
			pass.SetBindGroup(0, group);
			pass.Draw(3);
			pass.End();
			return texture;
		}

		/// <summary>What <see cref="Load"/> gave.</summary>
		public Vector4 Read(TextureId loaded)
		{
			var halves = MemoryMarshal.Cast<byte, Half>(_device.ReadTexture(loaded, 4, 1)!);
			return new((float)halves[0], (float)halves[1], (float)halves[2], (float)halves[3]);
		}

		/// <summary>The red of the four pixels.</summary>
		public byte[] Reds(TextureId picture) => [.. _device.ReadTexture(picture, 4, 1)!.Where((_, i) => i % 4 == 0)];

		public void Dispose() => _releases.ForEach(release => release());
	}

	private static void TwoTargets(int samples)
	{
		RenderDevice device = RenderHarness.Device;
		Assert.True(device.CanPrepass);
		using Bench b = new();
		TextureViewId first = b.Make(TextureFormat.Rgba8Unorm, samples).View, second = b.Make(TextureFormat.Rg16Float, samples).View;
		var pipeline = b.Pipeline(TextureFormat.Rgba8Unorm, samples, BlendMode.Replace, TextureFormat.Rg16Float);
		var kind = samples == 1 ? BindingKind.Texture : BindingKind.MultisampledTexture;
		TextureId ofFirst = default, ofSecond = default, ofLoaded = default, ofCleared = default;
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			b.Draw(new(first, LoadOp.Clear, Second: second), pipeline);
			(ofFirst, ofSecond) = (b.Load(first, kind), b.Load(second, kind));
			device.BeginPass("loads", new(first, LoadOp.Load, Second: second)).End();
			ofLoaded = b.Load(second, kind);
			device.BeginPass("clears", new(first, LoadOp.Clear, Second: second)).End();
			ofCleared = b.Load(second, kind);
			Assert.True(device.SubmitFrame());
		}));
		var color = b.Read(ofFirst) * 255;
		Assert.Equal((255, 0, 255), (MathF.Round(color.X), MathF.Round(color.Z), MathF.Round(color.W)));
		Assert.InRange(MathF.Round(color.Y), 127, 128); // 127.5, which a GPU may round either way
		foreach (var values in new[] { b.Read(ofSecond), b.Read(ofLoaded) })
		{
			Assert.Equal(0.25f, values.X, 0.001f);
			Assert.Equal(-0.5f, values.Y, 0.001f);
		}
		Assert.Equal((0f, 0f), (b.Read(ofCleared).X, b.Read(ofCleared).Y));
	}

	[GpuFact]
	public void TwoTargetsOfDifferentFormats() => TwoTargets(1);

	[GpuFact]
	public void SecondTargetWithFourSamples() => TwoTargets(4);

	[GpuTheory]
	[InlineData(1)]
	[InlineData(4)]
	public void Rgb10a2UnormHoldsANormal(int samples)
	{
		RenderDevice device = RenderHarness.Device;
		using Bench b = new();
		var normal = b.Make(TextureFormat.Rgb10a2Unorm, samples).View;
		var pipeline = b.Pipeline(TextureFormat.Rgb10a2Unorm, samples, BlendMode.Replace, first: "0.5, 0.75, 1, 1");
		TextureId loaded = default;
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			b.Draw(new(normal, LoadOp.Clear), pipeline);
			loaded = b.Load(normal, samples == 1 ? BindingKind.Texture : BindingKind.MultisampledTexture);
			Assert.True(device.SubmitFrame());
		}));
		var value = b.Read(loaded);
		Assert.Equal(0.5f, value.X, 1 / 1023f);
		Assert.Equal(0.75f, value.Y, 1 / 1023f);
		Assert.Equal(1, value.Z, 1 / 1023f);
	}

	// In a pass with colours, and after a shader has read it too.
	private static void KeptDepth(int samples, bool isRead, bool isLoaded)
	{
		RenderDevice device = RenderHarness.Device;
		using Bench b = new();
		var (picture, view) = b.Make(TextureFormat.Rgba8Unorm);
		var target = samples == 1 ? view : b.Make(TextureFormat.Rgba8Unorm, samples).View;
		var depth = b.Make(TextureFormat.Depth32Float, samples).View;
		var pipeline = b.Pipeline(TextureFormat.Rgba8Unorm, samples, BlendMode.Opaque);
		TextureId loaded = default;
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			b.Draw(new(target, LoadOp.Clear, Depth: depth, KeepDepth: true), pipeline);
			if (isRead)
				loaded = b.Load(depth, samples == 1 ? BindingKind.DepthTexture : BindingKind.MultisampledDepthTexture);
			if (isLoaded)
				b.DrawSteps(new(target, LoadOp.Clear, Resolve: samples == 1 ? default : view, Depth: depth, LoadDepth: true), pipeline);
			Assert.True(device.SubmitFrame());
		}));
		if (isRead)
			Assert.Equal(0.5f, b.Read(loaded).X);
		if (isLoaded)
			Assert.Equal((byte[])[0, 255, 255, 0], b.Reds(picture));
	}

	[GpuTheory]
	[InlineData(1)]
	[InlineData(4)]
	public void DepthIsKeptAndLoaded(int samples) => KeptDepth(samples, isRead: false, isLoaded: true);

	[GpuTheory]
	[InlineData(1)]
	[InlineData(4)]
	public void DepthIsRead(int samples) => KeptDepth(samples, isRead: true, isLoaded: false);

	[GpuTheory]
	[InlineData(1)]
	[InlineData(4)]
	public void DepthReadThenLoadedAgain(int samples) => KeptDepth(samples, isRead: true, isLoaded: true);

	// Two cubes, a triangle over the upper right of each side alone: every direction that is on it hits, and the one beside it does not.
	[GpuFact]
	public void CubesHaveTheirSidesInOrder()
	{
		RenderDevice device = RenderHarness.Device;
		Assert.True(device.CanReadCubeArrays);
		var (target, targetView) = Target();
		var texture = device.CreateTexture("cubes", new(8, 8, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled, Layers: 12));
		var all = device.CreateView("cubes", texture, new(TextureFormat.Depth32Float, Kind: ViewKind.CubeArray));
		var sampler = device.CreateSampler("cubes", new(ImageFilter.Nearest, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false, Compares: true));
		var layout = device.CreateLayout("cubes", [new(0, BindingKind.DepthCubeArray, ShaderStages.Fragment), new(1, BindingKind.ComparisonSampler, ShaderStages.Fragment)]);
		var group = device.CreateBindGroup("cubes", layout, [new(0, all), new(1, sampler)]);
		var draws = device.CreatePipeline("cubes", s_pipeline with
		{
			Vertex = new("cubes", null, """
				@vertex fn vertex(@builtin(vertex_index) i: u32, @builtin(instance_index) side: u32) -> @builtin(position) vec4f {
					return vec4f(f32(i >> 1u) * 2, f32(i & 1u) * 2, f32(side + 1) / 16, 1);
				}
				""", []),
			Fragment = default, Format = TextureFormat.None, Blend = BlendMode.DepthOnly, Cull = CullMode.None,
		});
		// As a cube is read everywhere: right and up on each side, z going into the picture.
		var shows = device.CreatePipeline("shows", s_pipeline with
		{
			Groups = [layout],
			Vertex = new("shows", null, """
				@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
					return vec4f(f32(i >> 1u) * 4 - 1, f32(i & 1u) * 4 - 1, 0, 1);
				}
				""", []),
			Fragment = new("shows", null, """
				@group(0) @binding(0) var cubes: texture_depth_cube_array;
				@group(0) @binding(1) var compares: sampler_comparison;
				fn shows(cube: i32, to: vec3f, side: i32) -> bool {
					let depth = f32(cube * 6 + side + 1) / 16;
					return textureSampleCompareLevel(cubes, compares, to, cube, depth - 0.01) == 0 && textureSampleCompareLevel(cubes, compares, to, cube, depth + 0.01) == 1;
				}
				@fragment fn fragment() -> @location(0) vec4f {
					let to = array(vec3f(1, 0, 0), vec3f(-1, 0, 0), vec3f(0, 1, 0), vec3f(0, -1, 0), vec3f(0, 0, 1), vec3f(0, 0, -1));
					let right = array(vec3f(0, 0, -1), vec3f(0, 0, 1), vec3f(1, 0, 0), vec3f(1, 0, 0), vec3f(1, 0, 0), vec3f(-1, 0, 0));
					let up = array(vec3f(0, 1, 0), vec3f(0, 1, 0), vec3f(0, 0, -1), vec3f(0, 0, 1), vec3f(0, 1, 0), vec3f(0, 1, 0));
					var hits = 0;
					var misses = 0;
					for (var i = 0; i < 12; i++) {
						let side = i % 6;
						hits += select(0, 1, shows(i / 6, to[side] + 0.3 * right[side] + 0.3 * up[side], side));
						misses += select(0, 1, shows(i / 6, to[side] - 0.3 * right[side] + 0.3 * up[side], side) || shows(i / 6, to[side] + 0.3 * right[side] - 0.3 * up[side], side));
					}
					return vec4f(f32(hits), f32(misses), 0, 255) / 255;
				}
				""", []),
		});
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			for (var side = 0; side < 12; side++)
			{
				var view = device.CreateView("cubes", texture, new(TextureFormat.Depth32Float, Layer: side));
				var pass = device.BeginPass("cubes", new(default, LoadOp.Clear, Depth: view, KeepDepth: true));
				pass.SetPipeline(draws);
				pass.Draw(3, 1, side);
				pass.End();
				device.Release(view);
			}
			var last = device.BeginPass("shows", new(targetView, LoadOp.Clear));
			last.SetPipeline(shows);
			last.SetBindGroup(0, group);
			last.Draw(3);
			last.End();
			Assert.True(device.SubmitFrame());
		}));
		Assert.Equal((byte[])[12, 0, 0, 255], device.ReadTexture(target, 4, 4)![..4]);

		device.Release(all);
		device.Release(targetView);
		device.Release(draws);
		device.Release(shows);
		device.Release(group);
		device.Release(layout);
		device.Release(sampler);
		device.Release(texture);
		device.Release(target);
	}

	[GpuFact]
	public void PassThatWasNotEndedIsEndedWithTheFrame()
	{
		RenderDevice device = RenderHarness.Device;
		var (texture, view) = Target();
		PassEncoder Begin()
		{
			device.BeginFrame();
			return device.BeginPass("open", new(view, LoadOp.Clear));
		}
		Assert.Equal([("open", "it was not ended")], ErrorsOf(() =>
		{
			Begin();
			Assert.False(device.SubmitFrame());
		}));
		Assert.Empty(ErrorsOf(() =>
		{
			Begin();
			device.DropFrame();
			Assert.False(device.CheckFrame());
			Assert.False(device.SubmitFrame());
		}));
		Assert.Equal([("frame", "it began before the last one was submitted or dropped")], ErrorsOf(() =>
		{
			Begin();
			Begin().End();
			Assert.True(device.SubmitFrame());
		}));
		device.Release(view);
		device.Release(texture);
	}

	[GpuFact]
	public void CopyOfATextureInAFrame()
	{
		RenderDevice device = RenderHarness.Device;
		var (from, view) = Target(3, 2);
		var (to, toView) = Target(2, 2);
		device.WriteTexture(from, 0, 0, 3, 2, [.. Enumerable.Range(1, 24).Select(i => (byte)i)], 12);
		Assert.Empty(ErrorsOf(() =>
		{
			device.BeginFrame();
			device.CopyTexture(from, 1, 1, to, 2, 1);
			device.CopyTexture(from, 0, 0, to, 0, 1);
			Assert.True(device.SubmitFrame());
		}));
		Assert.Equal([17, 18, 19, 20, 21, 22, 23, 24], device.ReadTexture(to, 2, 2)![..8]);

		const string outside = "it was copied in a pass or outside of a frame";
		Assert.Equal([("texture", outside), ("texture", "it was copied from or to one that is none"), ("texture", outside)], ErrorsOf(() =>
		{
			device.CopyTexture(from, 0, 0, to, 1, 1);
			device.BeginFrame();
			device.CopyTexture(default, 0, 0, to, 1, 1);
			var pass = device.BeginPass("test", new(view, LoadOp.Clear));
			device.CopyTexture(from, 0, 0, to, 1, 1);
			pass.End();
			Assert.False(device.SubmitFrame());
		}));
		device.Release(view);
		device.Release(toView);
		device.Release(from);
		device.Release(to);
	}

	[GpuFact]
	public void DrawerThatGivesNoneCostsAFrameNotTheGame()
	{
		Start();
		var draws = false;
		Add(new DrawsNone(pass => pass.SetPipeline(default)), () => draws);
		_h.Spawn(new Sprite { Image = Red2x2(), CustomSize = new(40) }, new Transform());
		Frames();
		draws = true;
		_h.Frame();
		_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(("camera pass", "it was given a pipeline that is none"), (source, error.Message));
		_h.Errors.Clear();
		draws = false;
		Frames();
		Is(Red, (50, 45));
	}

	private sealed class EndsItsPass : IUiPainter
	{
		public void Paint(ref UiPaintContext context) => context.Pass.End();
	}

	[GpuFact]
	public void PainterThatEndsItsPassIsReported()
	{
		Start();
		var node = Node(0, 0, 20, 20).Set(new UiCustom { Data = new EndsItsPass() });
		Box(30, 30, 20, 20, Red);
		_h.Frame();
		_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(("ui painter", "it was used after it ended"), (source, error.Message));
		_h.Errors.Clear();
		node.Set(new UiCustom());
		Frames();
		Is(Red, (35, 35));
	}

	[GpuFact]
	public void WindowThatCannotBeDrawnTo()
	{
		RenderDevice device = RenderHarness.Device;
		WindowHandle window = new(WindowSystem.Win32, 1, 1);
		(string, string)[] tooLarge = [("window", $"it is larger than the {device.MaxTextureSize} pixels on a side that this GPU can draw to")];
		Assert.Equal(tooLarge, ErrorsOf(() =>
		{
			Assert.False(device.ConfigureWindow(window, 10, 10, default, out _)); // the frame was not checked
			device.BeginFrame();
			Assert.True(device.CheckFrame());
			Assert.False(device.ConfigureWindow(default, 10, 10, default, out _));
			Assert.False(device.ConfigureWindow(window, 0, 10, default, out _));
			Assert.False(device.ConfigureWindow(window, 10, device.MaxTextureSize + 1, default, out var format));
			Assert.Equal(TextureFormat.None, format);
			Assert.False(device.AcquireWindow(out var view));
			Assert.True(view.IsNull);
			device.PresentWindow();
			device.ReleaseWindow();
			device.DropFrame();
		}));
	}

	[GpuFact]
	public void BindGroupKeepsWhatItWasMadeWith()
	{
		using var h = new RenderHarness();
		RenderDevice device = RenderHarness.Device;
		var layout = device.CreateLayout("kept",
		[
			new(0, BindingKind.Texture, ShaderStages.Fragment),
			new(1, BindingKind.Sampler, ShaderStages.Fragment),
			new(2, BindingKind.Uniform, ShaderStages.Fragment, 16),
		]);
		var texture = device.CreateTexture("kept", new(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
		var view = device.CreateView("kept", texture, new(TextureFormat.Rgba8Unorm));
		var sampler = device.CreateSampler("kept", new(ImageFilter.Nearest, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false));
		var buffer = device.CreateBuffer("kept", BufferUsage.Uniform, 16);
		device.WriteTexture(texture, 0, 0, 1, 1, [255, 255, 0, 255], 4);
		device.WriteBuffer(buffer, 0, MemoryMarshal.AsBytes<float>([0, 1, 1, 1]));
		var group = device.CreateBindGroup("kept", layout, [new(0, view), new(1, sampler), new(2, buffer)]);
		device.Release(texture);
		device.Release(view);
		device.Release(sampler);
		device.Release(buffer);

		ShaderStage shader = new("kept", null, """
			@group(0) @binding(0) var image: texture_2d<f32>;
			@group(0) @binding(1) var nearest: sampler;
			@group(0) @binding(2) var<uniform> tint: vec4f;
			@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
				return vec4f(f32(i & 1u) * 4.0 - 1.0, f32(i >> 1u) * 4.0 - 1.0, 0.0, 1.0);
			}
			@fragment fn fragment() -> @location(0) vec4f { return textureSampleLevel(image, nearest, vec2f(0.5), 0.0) * tint; }
			""", []);
		var pipeline = device.CreatePipeline("kept", new(shader, shader, [layout], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		h.Frame();
		h.Frame(); // the GPU has let go of what nothing holds

		h.Render.App.AddSystem((Res<Outputs> outputs) =>
		{
			Assert.True(outputs.Value.TryGet(new() { Image = h.Target }, out var output));
			var pass = device.BeginPass("kept", new(output.Unorm, LoadOp.Load));
			pass.SetPipeline(pipeline);
			pass.SetBindGroup(0, group);
			wgpuRenderPassEncoderDraw(WgpuDevice.Native(pass), 3, 1, 0, 0); // as docs/render.md says
			pass.End();
		}).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((0, 255, 0, 255), h.Pixel(32, 32));

		device.Release(group);
		device.Release(layout);
		device.Release(pipeline);
	}

	// Also when both have the same text.
	[GpuTheory]
	[InlineData("fn vertex() -> wrong", "fn fragment() -> wrong")]
	[InlineData("fn both() -> wrong", "fn both() -> wrong")]
	public void TwoSourcesFailUnderTheirNames(string vertex, string fragment)
	{
		using var h = new RenderHarness();
		h.Spawn(new Quad
		{
			Shader = h.Shaders.Add(new() { ImportName = "test::vertex", Source = vertex }),
			Fragment = h.Shaders.Add(new() { ImportName = "test::fragment", Source = fragment }),
		});
		h.Frame();
		h.Frame();
		Assert.Equal(["shader test::vertex", "shader test::fragment"], h.Errors.Select(e => e.Source));
		Assert.All(h.Errors, e => Assert.Contains("wrong", e.Error.Message));
		Assert.Equal((0, 0, 0, 255), h.Pixel(32, 32));
	}

	internal static (string Source, string Message)[] ErrorsOf(Action action)
	{
		var errors = RenderHarness.Device.Errors;
		List<(string Source, Exception Error)> all = [];
		errors.Drain(all);
		all.Clear();
		action();
		errors.Drain(all);
		return [.. all.Select(e => (e.Source, e.Error.Message))];
	}

	private static readonly ShaderStage s_shader = new("test", null, """
		@vertex fn vertex() -> @builtin(position) vec4f { return vec4f(); }
		@fragment fn fragment() -> @location(0) vec4f { return vec4f(); }
		""", []);

	private static readonly PipelineDescriptor s_pipeline = new(s_shader, s_shader, [], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0);

	public static TheoryData<string, PipelineDescriptor> IncompletePipelines => new()
	{
		{ "its bind group 0 has no layout", s_pipeline with { Groups = [default] } },
		{ "its Groups are null", s_pipeline with { Groups = null! } },
		{ "its Buffers are null", s_pipeline with { Buffers = null! } },
		{ "a vertex buffer of it has no Attributes", s_pipeline with { Buffers = [default] } },
		{ "it has no vertex shader", default },
		{ "it has no fragment shader", s_pipeline with { Fragment = default } },
		{ "it is for None with Replace", s_pipeline with { Format = TextureFormat.None } },
		{ "it is for Rgba8Unorm with DepthOnly", s_pipeline with { Blend = BlendMode.DepthOnly } },
		{ "it has no fragment shader", s_pipeline with { Fragment = new("half", null, null!, []), Format = TextureFormat.None, Blend = BlendMode.DepthOnly } },
	};

	[GpuTheory]
	[MemberData(nameof(IncompletePipelines))]
	public void IncompletePipelineIsReported(string message, PipelineDescriptor pipeline)
	{
		PipelineId made = new(1);
		Assert.Equal([("lacking", message)], ErrorsOf(() => made = RenderHarness.Device.CreatePipeline("lacking", pipeline)));
		Assert.True(made.IsNull);
	}

	[GpuFact]
	public void TextureWithoutAFormatIsReported()
	{
		TextureId made = new(1);
		Assert.Equal([("lacking", "it has no format")], ErrorsOf(() => made = RenderHarness.Device.CreateTexture("lacking", default)));
		Assert.True(made.IsNull);
	}

	[GpuFact]
	public void LayoutWithANegativeSizeIsReported()
	{
		BindGroupLayoutId made = new(1);
		Assert.Equal([("lacking", "its binding 3 has the size -1")],
			ErrorsOf(() => made = RenderHarness.Device.CreateLayout("lacking", [new(3, BindingKind.Uniform, ShaderStages.Vertex, -1)])));
		Assert.True(made.IsNull);
	}

	[GpuFact]
	public void NoBytesOfABufferAreNothingToBind()
	{
		RenderDevice device = RenderHarness.Device;
		var layout = device.CreateLayout("test", [new(0, BindingKind.Uniform, ShaderStages.Vertex)]);
		var buffer = device.CreateBuffer("test", BufferUsage.Uniform, 16);
		BindGroupId made = new(1);
		Assert.Equal([("lacking", "its bind group has nothing at binding 0")],
			ErrorsOf(() => made = device.CreateBindGroup("lacking", layout, [new(0, buffer, 0, 0)])));
		Assert.True(made.IsNull);
		device.Release(buffer);
		device.Release(layout);
	}

	[GpuTheory]
	[InlineData(0, 0)]
	[InlineData(0, 1)]
	[InlineData(1, 0)]
	[InlineData(1, 1)]
	public void TextureWriteWithoutARow(int width, int height)
	{
		RenderDevice device = RenderHarness.Device;
		var texture = device.CreateTexture("test", new(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
		var errors = ErrorsOf(() => device.WriteTexture(texture, 0, 0, width, height, [1, 2, 3, 4], 0));
		Assert.Equal(width * height == 0 ? [] : [("texture", "it was written with 0 bytes per row")], errors);
		device.Release(texture);
	}

	[Fact]
	public void ErrorOfAnotherThreadIsNotOfTheCall()
	{
		RenderErrors errors = new();
		WgpuErrors calls = new(errors);
		var began = calls.Begin("good");
		errors.Add("another thread", "wrong");
		Assert.True(calls.End(began));
	}

	[GpuFact]
	public void ErrorOfAnotherThreadIsKeptWhenARefusalIsForgotten()
	{
		RenderDevice device = RenderHarness.Device;
		var asked = 0;
		device.Refuses = _ =>
		{
			if (asked++ > 0)
				return false;
			device.Errors.Add("another thread", "wrong");
			return true;
		};
		try
		{
			var (count, before) = (8, device.Errors.Count);
			BufferId buffer = default;
			Assert.Equal([("another thread", "wrong")], ErrorsOf(() => buffer = device.CreateBuffer("test", BufferUsage.Vertex, 4, 4, ref count)));
			Assert.Equal((4, before + 1), (count, device.Errors.Count));
			Assert.True(buffer.IsNotNull);
			device.Release(buffer);
		}
		finally
		{
			device.Refuses = null;
		}
	}

	[GpuFact]
	public void MostThatIsWrittenAtOnce()
	{
		var device = RenderHarness.Device;
		MeshVertex vertex = default;
		var most = int.MaxValue / 36;
		Assert.True(device.CanWrite(most, 36));
		Assert.Equal(most * 36, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref vertex, most)).Length);
		Assert.False(device.CanWrite(most + 1, 36));
		Assert.Throws<OverflowException>(() =>
		{
			MeshVertex other = default;
			_ = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref other, most + 1)).Length;
		});
	}

	// 1000 bytes stand for the 2 GB.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void MeshTooLargeToWriteIsLeftOut(bool isIndices)
	{
		using var h = new RenderHarness();
		var meshes = h.App.GetResource<Assets<Mesh>>();
		var materials = h.App.GetResource<Assets<ColorMaterial>>();
		var mesh = isIndices ? Mesh.Rectangle(20, 20) : Mesh.RegularPolygon(10, 64);
		if (isIndices)
			mesh.Indices = [.. Enumerable.Repeat(mesh.Indices!, 50).SelectMany(i => i)];
		var large = meshes.Add(mesh);
		var small = meshes.Add(Mesh.Triangle(new(-10, -10), new(10, -10), new(0, 10)));
		h.App.GetWorld().Set(h.Spawn(new Mesh2d { Mesh = large }, new MeshMaterial2d<ColorMaterial> { Material = materials.Add(new()) }), Transform.FromXY(-20, 0));
		h.App.GetWorld().Set(h.Spawn(new Mesh2d { Mesh = small }, new MeshMaterial2d<ColorMaterial> { Material = materials.Add(new()) }), Transform.FromXY(20, 0));
		RenderHarness.Device.MaxWrite = 1000;
		try
		{
			h.Frame();
			h.Frame();
			var (source, error) = Assert.Single(h.Errors);
			Assert.Equal(($"mesh {large.Index} (generation {large.Generation})", "its data is larger than 2 GB"), (source, error.Message));
			Assert.Equal((0, 0, 0, 255), h.Pixel(12, 32));
			Assert.Equal((255, 255, 255, 255), h.Pixel(52, 32));
		}
		finally
		{
			RenderHarness.Device.MaxWrite = int.MaxValue;
		}
		meshes.GetMut(large);
		h.Frame();
		Assert.Equal((255, 255, 255, 255), h.Pixel(12, 32));
	}

	[GpuFact]
	public void InstancesTooLargeToWriteAreLeftOut()
	{
		Start();
		for (var i = 0; i < 20; i++)
			_h.Spawn(new Sprite { CustomSize = new(40) }, new Transform());
		_h.Frame();
		Is(White, (50, 45));
		RenderHarness.Device.MaxWrite = 1000;
		try
		{
			_h.Frame();
			_h.Frame();
			Is(Black, (50, 45));
			var (source, error) = Assert.Single(_h.Errors);
			Assert.Equal(("sprites", "its data is larger than 2 GB"), (source, error.Message));
		}
		finally
		{
			RenderHarness.Device.MaxWrite = int.MaxValue;
		}
		_h.Frame();
		Is(White, (50, 45));
	}
}
