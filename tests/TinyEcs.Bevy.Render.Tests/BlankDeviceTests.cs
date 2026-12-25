using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What needs no GPU to be known: that the renderer keeps the rules of <see cref="RenderDevice"/>, and what the base of all devices does itself.</summary>
public sealed class BlankDeviceTests
{
	private static readonly WindowHandle s_window = new(WindowSystem.Win32, 1, 1);

	private static readonly ShaderStage s_shader = new("test", null, """
		@vertex fn vertex() -> @builtin(position) vec4f { return vec4f(); }
		@fragment fn fragment() -> @location(0) vec4f { return vec4f(); }
		""", []);

	private static string[] ErrorsOf(RenderDevice device)
	{
		List<(string Source, Exception Error)> errors = [];
		device.Errors.Drain(errors);
		return [.. errors.Select(e => $"{e.Source}: {e.Error.Message}")];
	}

	/// <summary>Disposes a device in a pass, twice, and then calls all that is public.</summary>
	internal static void UseAfterDispose(RenderDevice device)
	{
		TextureDescriptor described = new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.Sampled | TextureUsage.CopySource | TextureUsage.CopyTarget);
		ViewDescriptor viewed = new(TextureFormat.Rgba8Unorm);
		SamplerDescriptor sampled = new(ImageFilter.Nearest, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: false);
		BindingLayout[] bindings = [new(0, BindingKind.Texture, ShaderStages.Fragment)];
		PipelineDescriptor drawn = new(s_shader, s_shader, [], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0);

		var buffer = device.CreateBuffer("test", BufferUsage.Vertex, 16);
		var texture = device.CreateTexture("test", described);
		var view = device.CreateView("test", texture, viewed);
		var sampler = device.CreateSampler("test", sampled);
		var layout = device.CreateLayout("test", bindings);
		var group = device.CreateBindGroup("test", layout, [new(0, view)]);
		var pipeline = device.CreatePipeline("test", drawn);
		var computes = device.CreateComputePipeline("test", s_compute);
		Assert.All((nint[])[buffer.Value, texture.Value, view.Value, sampler.Value, layout.Value, group.Value, pipeline.Value, computes.Value], id => Assert.NotEqual(0, id));
		device.BeginFrame();
		var pass = device.BeginPass("open", new(view, LoadOp.Clear));
		device.Dispose();
		device.Dispose();
		Assert.Empty(ErrorsOf(device));

		Assert.Throws<ObjectDisposedException>(() => device.CreateBuffer("late", BufferUsage.Vertex, 16));
		Assert.Throws<ObjectDisposedException>(() => device.CreateTexture("late", described));
		Assert.Throws<ObjectDisposedException>(() => device.CreateView("late", texture, viewed));
		Assert.Throws<ObjectDisposedException>(() => device.CreateView("late", default, viewed));
		Assert.Throws<ObjectDisposedException>(() => device.CreateSampler("late", sampled));
		Assert.Throws<ObjectDisposedException>(() => device.CreateLayout("late", bindings));
		Assert.Throws<ObjectDisposedException>(() => device.CreateBindGroup("late", layout, [new(0, view)]));
		Assert.Throws<ObjectDisposedException>(() => device.CreatePipeline("late", drawn));
		Assert.Throws<ObjectDisposedException>(() => device.CreateComputePipeline("late", s_compute));
		Assert.Throws<ObjectDisposedException>(device.BeginFrame);

		device.WriteBuffer(buffer, 0, new byte[16]);
		device.WriteTexture(texture, 0, 0, 4, 4, new byte[64], 16);
		device.WriteTexture(texture, 0, 0, 4, 4, new byte[64], 0);
		Assert.Null(device.ReadTexture(texture, 4, 4));
		device.Release(buffer);
		device.Release(texture);
		device.Release(view);
		device.Release(sampler);
		device.Release(layout);
		device.Release(group);
		device.Release(pipeline);
		device.Release(computes);
		Assert.False(device.CheckFrame());
		Assert.False(device.ConfigureWindow(s_window, 4, 4, PresentMode.AutoVsync, out _));
		Assert.False(device.AcquireWindow(out var none));
		Assert.True(none.IsNull);
		Assert.False(device.SubmitFrame());
		device.DropFrame();
		device.PresentWindow();
		device.ReleaseWindow();
		Assert.True(device.MaxTextureSize > 0);
		Assert.NotEmpty(device.GraphicsApi);
		Assert.Empty(ErrorsOf(device));

		// As outside of any frame.
		pass.Draw(3);
		pass.End();
		device.BeginPass("late", new(view, LoadOp.Clear)).End();
		device.BeginComputePass("later").End();
		device.CopyTexture(texture, 0, 0, texture, 4, 4);
		Assert.Equal(["open: it was used after it ended", "late: it began outside of a frame", "later: it began outside of a frame", "texture: it was copied in a pass or outside of a frame"], ErrorsOf(device));
	}

	[Fact]
	public void DisposedDeviceDoesNothing()
	{
		var device = new BlankDevice();
		UseAfterDispose(device);
		Assert.Equal([8], device.Disposals);
		Assert.Equal(["MaxTextureSize"], device.LateCalls); // the test's own
		Assert.Empty(device.Mistakes);
	}

	private static readonly PipelineDescriptor s_shadow = new(s_shader, default, [], [], TextureFormat.None, 1, BlendMode.DepthOnly, CullMode.None, false, 0);

	private static readonly PipelineDescriptor s_two = new(s_shader, s_shader, [], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Opaque, CullMode.None, false, 0, SecondFormat: TextureFormat.Rg16Float);

	private static readonly ComputePipelineDescriptor s_compute = new(new("test", null, "@compute @workgroup_size(1) fn compute() {}", []), []);

	/// <summary>One of each kind of object, for one mistake with them.</summary>
	public sealed class Bench
	{
		public readonly BlankDevice Device = new();
		public readonly BufferId Uniform, Vertices, Indices;
		public readonly TextureId Texture, Target, Depth;
		public readonly TextureViewId View, TargetView, DepthView, DepthLayers;
		public readonly SamplerId Compares;
		public readonly BindGroupLayoutId Layout, ShadowLayout;
		public readonly BindGroupId Group;
		public readonly PipelineId Pipeline;

		public Bench()
		{
			Uniform = Device.CreateBuffer("uniform", BufferUsage.Uniform, 16);
			Vertices = Device.CreateBuffer("vertices", BufferUsage.Vertex, 16);
			Device.WriteBuffer(Vertices, 0, new byte[16]);
			Indices = Device.CreateBuffer("indices", BufferUsage.Index, 16);
			Texture = Device.CreateTexture("texture", new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
			Target = Device.CreateTexture("target", new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
			View = Device.CreateView("view", Texture, new(TextureFormat.Rgba8Unorm));
			TargetView = Device.CreateView("target view", Target, new(TextureFormat.Rgba8Unorm));
			Layout = Device.CreateLayout("layout", [new(0, BindingKind.Uniform, ShaderStages.Vertex, 16), new(1, BindingKind.Texture, ShaderStages.Fragment)]);
			Group = Device.CreateBindGroup("group", Layout, [new(0, Uniform), new(1, View)]);
			Pipeline = MakePipeline(TextureFormat.Rgba8Unorm);

			Depth = Device.CreateTexture("depth", new(4, 4, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled, Layers: 2));
			DepthView = Device.CreateView("depth view", Depth, new(TextureFormat.Depth32Float, Layer: 1));
			DepthLayers = Device.CreateView("depth layers", Depth, new(TextureFormat.Depth32Float, Kind: ViewKind.Array));
			Compares = Device.CreateSampler("compares", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, false, Compares: true));
			ShadowLayout = Device.CreateLayout("shadow layout", [new(0, BindingKind.DepthTextureArray, ShaderStages.Fragment), new(1, BindingKind.ComparisonSampler, ShaderStages.Fragment)]);
		}

		public PipelineId MakePipeline(TextureFormat format, BindGroupLayoutId layout = default) => Device.CreatePipeline("pipeline",
			new(s_shader, s_shader, [layout.IsNull ? Layout : layout], [new(16, false, [new(VertexFormat.Float32x4, 0, 0)])], format, 1, BlendMode.Replace, CullMode.None, false, 0));

		public TextureId MakeTexture(TextureFormat format, TextureUsage usage) => Device.CreateTexture("other", new(4, 4, format, usage));

		public TextureId MakeLayers(int layers) => Device.CreateTexture("layers", new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget, Layers: layers));

		public TextureViewId MakeCube() => Device.CreateView("cube", MakeLayers(6), new(TextureFormat.Rgba8Unorm, Kind: ViewKind.Cube));

		/// <summary>A view of a texture that is drawn into, and read as well unless it says otherwise.</summary>
		public TextureViewId MakeTarget(TextureFormat format, int samples = 1, TextureUsage usage = TextureUsage.Target | TextureUsage.Sampled)
			=> Device.CreateView("other", Device.CreateTexture("other", new(4, 4, format, usage, Samples: samples)), new(format));

		/// <summary>A bind group with one texture.</summary>
		public BindGroupId MakeGroup(BindingKind kind, TextureViewId view) => Device.CreateBindGroup("late", Device.CreateLayout("one", [new(0, kind, ShaderStages.Fragment)]), [new(0, view)]);

		public BindGroupLayoutId CubeLayout => Device.CreateLayout("cube layout", [new(0, BindingKind.CubeTexture, ShaderStages.Fragment)]);

		/// <summary>A bind group whose buffer gets its offset when the group is set.</summary>
		public BindGroupId MakeGroupWithOffset() => Device.CreateBindGroup("offset", Device.CreateLayout("offset", [new(0, BindingKind.Uniform, ShaderStages.Vertex, 16, HasOffset: true)]), [new(0, Uniform, 0, 16)]);

		/// <summary>A binding that a dispatch writes.</summary>
		public static BindingLayout Written(uint slot = 0, TextureFormat format = TextureFormat.R32Float) => new(slot, BindingKind.StorageTexture, ShaderStages.Compute, Format: format);

		/// <summary>A texture that dispatches write and read.</summary>
		public TextureId MakeStorage(TextureFormat format = TextureFormat.R32Float, int levels = 1)
			=> Device.CreateTexture("storage", new(4, 4, format, TextureUsage.Storage | TextureUsage.Sampled, levels));

		/// <summary>A view of one, or of one of its levels.</summary>
		public TextureViewId MakeStorageView(TextureId texture, int? level = null) => Device.CreateView("storage view", texture, new(TextureFormat.R32Float, level));

		/// <summary>A buffer that dispatches write, and that holds draws. The CPU wrote it, unless it says otherwise.</summary>
		public BufferId MakeDraws(ulong size = 40, bool isWritten = true)
		{
			var buffer = Device.CreateBuffer("draws", BufferUsage.Indirect | BufferUsage.Storage, size);
			if (isWritten)
				Device.WriteBuffer(buffer, 0, new byte[size]);
			return buffer;
		}

		/// <summary>A buffer that a dispatch writes.</summary>
		public static BindingLayout WrittenBuffer(uint slot = 0) => new(slot, BindingKind.StorageWrite, ShaderStages.Compute, 16);

		/// <summary>A buffer that a dispatch only reads.</summary>
		public static BindingLayout ReadBuffer(uint slot = 0) => new(slot, BindingKind.Storage, ShaderStages.Compute, 16);

		/// <summary>A dispatch in a pass of its own, with these buffers from binding 0 on.</summary>
		public void Dispatch(BindingLayout[] layout, params BufferId[] buffers)
		{
			var pass = BeginCompute();
			SetUp(pass, layout, [.. buffers.Select((buffer, slot) => new Binding((uint)slot, buffer))]);
			pass.Dispatch(1, 1);
			pass.End();
		}

		/// <summary>A buffer that dispatches write, and that draws read as vertices.</summary>
		public BufferId MakeResults() => Device.CreateBuffer("results", BufferUsage.Vertex | BufferUsage.Storage, 64);

		/// <summary>An indirect draw that has all else it needs, in a pass of its own.</summary>
		public void DrawIndirect(BufferId draws, ulong offset = 0, int count = 1, BufferId? vertices = null)
		{
			var pass = Ready();
			if (vertices is { } other)
				pass.SetVertexBuffer(0, other);
			pass.DrawIndexedIndirect(draws, offset, count);
			pass.End();
		}

		/// <summary>Sets a bind group with these, and a pipeline for it.</summary>
		public void SetUp(ComputeEncoder pass, BindingLayout[] layout, params Binding[] bindings)
		{
			var made = Device.CreateLayout("compute layout", layout);
			pass.SetPipeline(Device.CreateComputePipeline("compute pipeline", s_compute with { Groups = [made] }));
			pass.SetBindGroup(0, Device.CreateBindGroup("compute group", made, bindings));
		}

		/// <summary>As <see cref="Begin()"/>, for dispatches.</summary>
		public ComputeEncoder BeginCompute()
		{
			BeginFrame();
			return Device.BeginComputePass("computes");
		}

		private void BeginFrame()
		{
			if (Device.Calls.LastIndexOf("StartFrame") <= Device.Calls.FindLastIndex(call => call is "Submit" or "Drop"))
				Device.BeginFrame();
		}

		/// <summary>In a frame, begun when there is none.</summary>
		public PassEncoder Begin() => Begin(new(TargetView, LoadOp.Clear));

		/// <summary>The same, into something else.</summary>
		public PassEncoder Begin(in PassDescriptor pass)
		{
			BeginFrame();
			return Device.BeginPass("pass", pass);
		}

		/// <summary>A pass that has all it needs for a draw.</summary>
		public PassEncoder Ready()
		{
			var pass = Begin();
			pass.SetPipeline(Pipeline);
			pass.SetBindGroup(0, Group);
			pass.SetVertexBuffer(0, Vertices);
			pass.SetIndexBuffer(Indices);
			return pass;
		}

		/// <summary>The same, drawn and ended.</summary>
		public void Draw()
		{
			var pass = Ready();
			pass.DrawIndexed(3);
			pass.End();
		}
	}

	private static readonly BufferId s_unknown = new(99);

	private static T Released<T>(T id, Action<T> release)
	{
		release(id);
		return id;
	}

	/// <summary>What it says of a mistake, and the mistake. The first ones are what the base of all devices sees itself.</summary>
	public static TheoryData<string, Action<Bench>> Kinds => new()
	{
		{ "pass: it was given a pipeline that is none", b => b.Begin().SetPipeline(default) },
		{ "group: its bind group has nothing at binding 1", b => b.Device.CreateBindGroup("group", b.Layout, [new(0, b.Uniform), new(1, default(TextureViewId))]) },
		{ "second: it began before the last one ended", b => { b.Begin(); b.Device.BeginPass("second", new(b.TargetView, LoadOp.Clear)); } },
		{ "pass: it was used after it ended", b => { var pass = b.Begin(); pass.End(); pass.End(); } },
		{ "frame: it began before the last one was submitted or dropped", b => { b.Device.BeginFrame(); b.Device.BeginFrame(); } },

		{ "pass: its target is none", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(default, LoadOp.Clear, Depth: b.DepthView)); } },
		{ "pass: its depth buffer is none", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(default, LoadOp.Clear, KeepDepth: true)); } },
		{ "pass: its depth buffer is none", b => b.Begin(new(b.TargetView, LoadOp.Clear, LoadDepth: true)) },
		{ "pass: it has a second target, but its first is none", b => b.Begin(new(default, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true, Second: b.TargetView)) },
		{ "late: it is of the layer -1", b => b.Device.CreateView("late", b.Texture, new(TextureFormat.Rgba8Unorm, Layer: -1)) },
		{ "late: it has no fragment shader", b => b.Device.CreatePipeline("late", s_shadow with { Format = TextureFormat.Rgba8Unorm, Blend = BlendMode.Opaque }) },
		{ "late: it is for None with Opaque", b => b.Device.CreatePipeline("late", s_shadow with { Fragment = s_shader, Blend = BlendMode.Opaque }) },
		{ "late: it is for R8Unorm with DepthOnly", b => b.Device.CreatePipeline("late", s_shadow with { Format = TextureFormat.R8Unorm }) },
		{ "pass: it resolves, but its target is none", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(default, LoadOp.Clear, Resolve: b.TargetView, Depth: b.DepthView, KeepDepth: true)); } },
		{ "late: it draws lines, which this GPU cannot", b => { b.Device.HasLines = false; b.Device.CreatePipeline("late", s_shadow with { Lines = true }); } },
		{ "late: it clamps depth, which this GPU cannot", b => { b.Device.HasDepthClamp = false; b.Device.CreatePipeline("late", s_shadow with { ClampsDepth = true }); } },
		{ "late: it shows cubes, which this GPU cannot read", b => { b.Device.HasCubeArrays = false; b.Device.CreateView("late", b.Depth, new(TextureFormat.Depth32Float, Kind: ViewKind.CubeArray)); } },
		{ "late: its binding 2 is of cubes, which this GPU cannot read", b => { b.Device.HasCubeArrays = false; b.Device.CreateLayout("late", [new(2, BindingKind.DepthCubeArray, ShaderStages.Fragment)]); } },

		{ "release of a buffer that is unknown or released", b => b.Device.Release(s_unknown) },
		{ "release of a buffer that is unknown or released", b => { b.Device.Release(b.Vertices); b.Device.Release(b.Vertices); } },
		{ "release of a texture that is unknown or released", b => { b.Device.Release(b.Texture); b.Device.Release(b.Texture); } },
		{ "release of a view that is unknown or released", b => { b.Device.Release(b.View); b.Device.Release(b.View); } },
		{ "release of a sampler that is unknown or released", b => b.Device.Release(new SamplerId(99)) },
		{ "release of a layout that is unknown or released", b => { b.Device.Release(b.Layout); b.Device.Release(b.Layout); } },
		{ "release of a bind group that is unknown or released", b => { b.Device.Release(b.Group); b.Device.Release(b.Group); } },
		{ "release of a pipeline that is unknown or released", b => { b.Device.Release(b.Pipeline); b.Device.Release(b.Pipeline); } },
		{ "write into a buffer that is unknown or released", b => b.Device.WriteBuffer(Released(b.Vertices, b.Device.Release), 0, new byte[4]) },
		{ "write into a texture that is unknown or released", b => b.Device.WriteTexture(Released(b.Texture, b.Device.Release), 0, 0, 1, 1, new byte[4], 4) },
		{ "read of a texture that is unknown or released", b => b.Device.ReadTexture(Released(b.Texture, b.Device.Release), 1, 1) },
		{ "late: a view of a texture that is unknown or released", b => b.Device.CreateView("late", Released(b.Texture, b.Device.Release), new(TextureFormat.Rgba8Unorm)) },
		{ "late: a bind group with a layout that is unknown or released", b => b.Device.CreateBindGroup("late", Released(b.Layout, b.Device.Release), [new(0, b.Uniform), new(1, b.View)]) },
		{ "late: a bind group with something at binding 1 that is unknown or released", b => b.Device.CreateBindGroup("late", b.Layout, [new(0, b.Uniform), new(1, Released(b.View, b.Device.Release))]) },
		{ "pipeline: a pipeline with a layout that is unknown or released", b => { b.Device.Release(b.Layout); b.MakePipeline(TextureFormat.Rgba8Unorm); } },
		{ "copy from a texture that is unknown or released", b => { b.Device.BeginFrame(); b.Device.CopyTexture(Released(b.Target, b.Device.Release), 0, 0, b.Texture, 4, 4); } },
		{ "copy to a texture that is unknown or released", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.Target, 0, 0, Released(b.Texture, b.Device.Release), 4, 4); } },
		{ "copy of R8Unorm into Rgba8Unorm", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.MakeTexture(TextureFormat.R8Unorm, TextureUsage.CopySource), 0, 0, b.Texture, 4, 4); } },
		{ "texture: a copy from a texture without CopySource", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.Texture, 0, 0, b.MakeTexture(TextureFormat.Rgba8Unorm, TextureUsage.CopyTarget), 4, 4); } },
		{ "target: a copy to a texture without CopyTarget", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.MakeTexture(TextureFormat.Rgba8Unorm, TextureUsage.CopySource), 0, 0, b.Target, 4, 4); } },
		{ "other: a copy of a texture onto itself", b => { b.Device.BeginFrame(); var both = b.MakeTexture(TextureFormat.Rgba8Unorm, TextureUsage.CopySource | TextureUsage.CopyTarget); b.Device.CopyTexture(both, 0, 0, both, 2, 2); } },
		{ "vertices: a buffer was written at 2, not at a multiple of 4", b => b.Device.WriteBuffer(b.Vertices, 2, new byte[4]) },
		{ "vertices: a buffer was written with 3 bytes, not a multiple of 4", b => b.Device.WriteBuffer(b.Vertices, 0, new byte[3]) },
		{ "late: a bind group with a buffer from 4 on, not from a multiple of 256", b => b.Device.CreateBindGroup("late", b.Layout, [new(0, b.Uniform, 4), new(1, b.View)]) },
		{ "pass: a bind group with the offset 4, not a multiple of 256", b => b.Begin().SetBindGroup(0, b.MakeGroupWithOffset(), 4) },
		{ "pass: a bind group without the offset that its layout has", b => b.Begin().SetBindGroup(0, b.MakeGroupWithOffset()) },
		{ "pass: a bind group with an offset that its layout does not have", b => b.Begin().SetBindGroup(0, b.Group, 256) },
		{ "pass: a target that is unknown or released", b => { b.Device.Release(b.TargetView); b.Begin(); } },
		{ "pass: a target to resolve to that is unknown or released", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(b.TargetView, LoadOp.Clear, Resolve: new(99))); } },
		{ "pass: a depth buffer that is unknown or released", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(b.TargetView, LoadOp.Clear, Depth: new(99))); } },
		{ "pass: a pipeline that is unknown or released", b => b.Begin().SetPipeline(Released(b.Pipeline, b.Device.Release)) },
		{ "pass: a bind group that is unknown or released", b => b.Begin().SetBindGroup(0, Released(b.Group, b.Device.Release)) },
		{ "pass: a vertex buffer that is unknown or released", b => b.Begin().SetVertexBuffer(0, Released(b.Vertices, b.Device.Release)) },
		{ "pass: an index buffer that is unknown or released", b => b.Begin().SetIndexBuffer(Released(b.Indices, b.Device.Release)) },

		{ "pipeline: a pipeline was released in the pass that uses it", b => { b.Ready(); b.Device.Release(b.Pipeline); } },
		{ "group: a bind group was released in the pass that uses it", b => { b.Ready(); b.Device.Release(b.Group); } },
		{ "vertices: a buffer was released in the pass that uses it", b => { b.Ready(); b.Device.Release(b.Vertices); } },
		{ "indices: a buffer was released in the pass that uses it", b => { b.Ready(); b.Device.Release(b.Indices); } },
		{ "target view: a view was released in the pass that uses it", b => { b.Ready(); b.Device.Release(b.TargetView); } },

		{ "vertices: a buffer was written after a command of the frame used it", b => { b.Draw(); b.Device.WriteBuffer(b.Vertices, 0, new byte[4]); } },
		{ "indices: a buffer was written after a command of the frame used it", b => { b.Draw(); b.Device.WriteBuffer(b.Indices, 0, new byte[4]); } },
		{ "uniform: a buffer was written after a command of the frame used it", b => { b.Draw(); b.Device.WriteBuffer(b.Uniform, 0, new byte[4]); } },
		{ "texture: a texture was written after a command of the frame used it", b => { b.Draw(); b.Device.WriteTexture(b.Texture, 0, 0, 1, 1, new byte[4], 4); } },
		{ "target: a texture was written after a command of the frame used it", b => { b.Begin().End(); b.Device.WriteTexture(b.Target, 0, 0, 1, 1, new byte[4], 4); } },
		{ "target: a texture was written after a command of the frame used it", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.Target, 0, 0, b.Texture, 4, 4); b.Device.WriteTexture(b.Target, 0, 0, 1, 1, new byte[4], 4); } },
		{ "texture: a texture was written after a command of the frame used it", b => { b.Device.BeginFrame(); b.Device.CopyTexture(b.Target, 0, 0, b.Texture, 4, 4); b.Device.WriteTexture(b.Texture, 0, 0, 1, 1, new byte[4], 4); } },

		{ "pass: a draw without a pipeline", b => b.Begin().Draw(3) },
		{ "pass: a draw without bind group 0 of its pipeline", b => { var pass = b.Begin(); pass.SetPipeline(b.Pipeline); pass.SetVertexBuffer(0, b.Vertices); pass.Draw(3); } },
		{ "pass: a draw without bind group 0 of its pipeline", b =>
			{
				var other = b.Device.CreateLayout("other", [new(0, BindingKind.Uniform, ShaderStages.Vertex, 16)]);
				var pass = b.Ready();
				pass.SetBindGroup(0, b.Device.CreateBindGroup("other", other, [new(0, b.Uniform)]));
				pass.Draw(3);
			} },
		{ "pass: a draw without vertex buffer 0 of its pipeline", b => { var pass = b.Begin(); pass.SetPipeline(b.Pipeline); pass.SetBindGroup(0, b.Group); pass.Draw(3); } },
		{ "pass: a draw without an index buffer", b => { var pass = b.Begin(); pass.SetPipeline(b.Pipeline); pass.SetBindGroup(0, b.Group); pass.SetVertexBuffer(0, b.Vertices); pass.DrawIndexed(3); } },
		{ "late: a view of layer 2 of a texture that has 2", b => b.Device.CreateView("late", b.Depth, new(TextureFormat.Depth32Float, Layer: 2)) },
		{ "late: a view of a cube of a texture that has 5 layers, not six", b => b.Device.CreateView("late", b.MakeLayers(5), new(TextureFormat.Rgba8Unorm, Kind: ViewKind.Cube)) },
		{ "layers: a texture was written in layer 6, and has 6", b => b.Device.WriteTexture(b.MakeLayers(6), 0, 0, 1, 1, new byte[4], 4, layer: 6) },
		{ "texture: it was written to the layer -1", b => b.Device.WriteTexture(b.Texture, 0, 0, 1, 1, new byte[4], 4, layer: -1) },
		{ "late: a bind group with a Texture at binding 0, which is a CubeTexture", b => b.Device.CreateBindGroup("late", b.CubeLayout, [new(0, b.View)]) },
		{ "late: a bind group with a CubeTexture at binding 1, which is a Texture", b => b.Device.CreateBindGroup("late", b.Layout, [new(0, b.Uniform), new(1, b.MakeCube())]) },
		{ "pass: it draws into all layers of a texture at once", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(b.MakeCube(), LoadOp.Clear)); } },
		{ "late: a view of cubes of a texture that has 2 layers, not six for each", b => b.Device.CreateView("late", b.Depth, new(TextureFormat.Depth32Float, Kind: ViewKind.CubeArray)) },
		{ "late: a bind group with a DepthTextureArray at binding 0, which is a DepthCubeArray", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("cubes", [new(0, BindingKind.DepthCubeArray, ShaderStages.Fragment)]), [new(0, b.DepthLayers)]) },
		{ "late: a bind group with a DepthTexture at binding 0, which is a DepthTextureArray", b => b.Device.CreateBindGroup("late", b.ShadowLayout, [new(0, b.DepthView), new(1, b.Compares)]) },
		{ "late: a bind group with a Sampler at binding 1, which is a ComparisonSampler", b => b.Device.CreateBindGroup("late", b.ShadowLayout,
			[new(0, b.DepthLayers), new(1, b.Device.CreateSampler("sampler", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, false)))]) },
		{ "pass: it draws into all layers of a texture at once", b => { b.Device.BeginFrame(); b.Device.BeginPass("pass", new(default, LoadOp.Clear, Depth: b.DepthLayers, KeepDepth: true)); } },
		{ "pass: a pipeline for None in a pass over Rgba8Unorm", b => b.Begin().SetPipeline(b.Device.CreatePipeline("shadow", s_shadow)) },
		{ "pass: a pipeline for R8Unorm in a pass over Rgba8Unorm", b => b.Begin().SetPipeline(b.MakePipeline(TextureFormat.R8Unorm)) },

		{ "pass: a pipeline for R8Unorm as the second format in a pass with Rg16Float", b => b.Begin(new(b.TargetView, LoadOp.Clear, Second: b.MakeTarget(TextureFormat.Rg16Float))).SetPipeline(b.Device.CreatePipeline("two", s_two with { SecondFormat = TextureFormat.R8Unorm })) },
		{ "pass: a pipeline for None as the second format in a pass with Rg16Float", b => b.Begin(new(b.TargetView, LoadOp.Clear, Second: b.MakeTarget(TextureFormat.Rg16Float))).SetPipeline(b.Pipeline) },
		{ "pass: a pipeline for Rg16Float as the second format in a pass with None", b => b.Begin().SetPipeline(b.Device.CreatePipeline("two", s_two)) },
		{ "pass: it goes on with a depth that no pass of the frame kept", b => b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, LoadDepth: true)) },
		{ "pass: it goes on with a depth that no pass of the frame kept", b => // but one of the frame before
			{
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true)).End();
				b.Device.SubmitFrame();
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, LoadDepth: true));
			} },
		{ "pass: it goes on with a depth that no pass of the frame kept", b => // but one that went on with it
			{
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true)).End();
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, LoadDepth: true)).End();
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, LoadDepth: true));
			} },
		{ "pass: a bind group with a depth that no pass of the frame kept", b => b.Begin().SetBindGroup(0, b.MakeGroup(BindingKind.DepthTexture, b.DepthView)) },
		{ "pass: a bind group with a depth that no pass of the frame kept", b =>
			{
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView)).End();
				b.Begin().SetBindGroup(0, b.MakeGroup(BindingKind.DepthTextureArray, b.DepthLayers));
			} },
		{ "late: a bind group with a texture without Sampled at binding 0", b => b.MakeGroup(BindingKind.DepthTexture, b.MakeTarget(TextureFormat.Depth32Float, usage: TextureUsage.Target)) },
		{ "late: a bind group with a MultisampledDepthTexture at binding 0, which is a DepthTexture", b => b.MakeGroup(BindingKind.DepthTexture, b.MakeTarget(TextureFormat.Depth32Float, 4)) },
		{ "late: a bind group with a MultisampledTexture at binding 0, which is a Texture", b => b.MakeGroup(BindingKind.Texture, b.MakeTarget(TextureFormat.Rg16Float, 4)) },
		{ "late: a bind group with a Texture at binding 0, which is a MultisampledTexture", b => b.MakeGroup(BindingKind.MultisampledTexture, b.View) },
		{ "pass: a bind group with a texture that the pass draws into", b =>
			{
				var second = b.MakeTarget(TextureFormat.Rg16Float);
				b.Begin(new(b.TargetView, LoadOp.Clear, Second: second)).SetBindGroup(0, b.MakeGroup(BindingKind.Texture, second));
			} },
		{ "other: a texture in Rg16Float, without CanPrepass", b => { b.Device.HasPrepass = false; b.MakeTexture(TextureFormat.Rg16Float, TextureUsage.Target); } },
		{ "other: a texture in Rgb10a2Unorm, without CanPrepass", b => { b.Device.HasPrepass = false; b.MakeTexture(TextureFormat.Rgb10a2Unorm, TextureUsage.Target); } },
		{ "late: a layout with a DepthTexture, without CanPrepass", b => { b.Device.HasPrepass = false; b.Device.CreateLayout("late", [new(0, BindingKind.DepthTexture, ShaderStages.Fragment)]); } },
		{ "late: a layout with a MultisampledDepthTexture, without CanPrepass", b => { b.Device.HasPrepass = false; b.Device.CreateLayout("late", [new(0, BindingKind.MultisampledDepthTexture, ShaderStages.Fragment)]); } },
		{ "late: a layout with a MultisampledTexture, without CanPrepass", b => { b.Device.HasPrepass = false; b.Device.CreateLayout("late", [new(0, BindingKind.MultisampledTexture, ShaderStages.Fragment)]); } },
		{ "pass: it keeps the depth of a pass with colours, without CanPrepass", b => { b.Device.HasPrepass = false; b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true)); } },
		{ "pass: it goes on with a depth, without CanPrepass", b =>
			{
				b.Device.HasPrepass = false;
				b.Begin(new(default, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true)).End(); // as for a shadow map, which every device can
				b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, LoadDepth: true));
			} },
		{ "pass: a bind group with a texture that the pass draws into", b => // one layer of all
			b.Begin(new(b.TargetView, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true)).SetBindGroup(0, b.MakeGroup(BindingKind.DepthTextureArray, b.DepthLayers)) },

		// Compute shaders. First what the base of all devices sees.
		{ "late: it has no compute shader", b => b.Device.CreateComputePipeline("late", s_compute with { Shader = default }) },
		{ "late: its Groups are null", b => b.Device.CreateComputePipeline("late", s_compute with { Groups = null! }) },
		{ "late: its bind group 1 has no layout", b => b.Device.CreateComputePipeline("late", s_compute with { Groups = [b.Layout, default] }) },
		{ "late: its binding 3 is a storage texture without a format", b => b.Device.CreateLayout("late", [Bench.Written(3, TextureFormat.None)]) },
		{ "computes: it began outside of a frame", b => b.Device.BeginComputePass("computes").End() },
		{ "computes: it began before the last one ended", b => { b.Begin(); b.BeginCompute(); } },
		{ "computes: it began before the last one ended", b => { b.BeginCompute(); b.BeginCompute(); } },
		{ "pass: it began before the last one ended", b => { b.BeginCompute(); b.Begin(); } },
		{ "texture: it was copied in a pass or outside of a frame", b => { b.BeginCompute(); b.Device.CopyTexture(b.Target, 0, 0, b.Texture, 4, 4); } },
		{ "computes: it was not ended", b => { b.BeginCompute(); b.Device.SubmitFrame(); } },
		{ "computes: it was given a pipeline that is none", b => b.BeginCompute().SetPipeline(default) },
		{ "computes: it was given a bind group that is none", b => b.BeginCompute().SetBindGroup(0, default) },
		{ "computes: it was given a dispatch with a negative number", b => b.BeginCompute().Dispatch(1, 1, -1) },

		{ "release of a compute pipeline that is unknown or released", b => b.Device.Release(new ComputePipelineId(99)) },
		{ "late: a compute pipeline that writes 5 textures at once, which CanCompute does not promise", b => b.Device.CreateComputePipeline("late", s_compute with { Groups =
			[b.Device.CreateLayout("four", [.. Enumerable.Range(0, 4).Select(slot => Bench.Written((uint)slot))]), b.Device.CreateLayout("one", [Bench.Written()])] }) },
		{ "late: a compute pipeline with a layout that is unknown or released", b => b.Device.CreateComputePipeline("late", s_compute with { Groups = [Released(b.Layout, b.Device.Release)] }) },
		{ "computes: a pipeline that is unknown or released", b => b.BeginCompute().SetPipeline(Released(b.Device.CreateComputePipeline("late", s_compute), b.Device.Release)) },
		{ "computes: a bind group that is unknown or released", b => b.BeginCompute().SetBindGroup(0, Released(b.Group, b.Device.Release)) },
		{ "late: a compute pipeline was released in the pass that uses it", b => { var pipeline = b.Device.CreateComputePipeline("late", s_compute); b.BeginCompute().SetPipeline(pipeline); b.Device.Release(pipeline); } },
		{ "group: a bind group was released in the pass that uses it", b => { b.BeginCompute().SetBindGroup(0, b.Group); b.Device.Release(b.Group); } },
		{ "uniform: a buffer was written after a command of the frame used it", b =>
			{
				var pass = b.BeginCompute();
				b.SetUp(pass, [new(0, BindingKind.Uniform, ShaderStages.Compute, 16)], new Binding(0, b.Uniform));
				pass.Dispatch(1, 1);
				b.Device.WriteBuffer(b.Uniform, 0, new byte[4]);
			} },
		{ "computes: a bind group with the offset 4, not a multiple of 256", b => b.BeginCompute().SetBindGroup(0, b.MakeGroupWithOffset(), 4) },
		{ "computes: a bind group without the offset that its layout has", b => b.BeginCompute().SetBindGroup(0, b.MakeGroupWithOffset()) },
		{ "computes: a bind group with an offset that its layout does not have", b => b.BeginCompute().SetBindGroup(0, b.Group, 256) },
		{ "computes: a bind group with a depth that no pass of the frame kept", b => b.BeginCompute().SetBindGroup(0, b.MakeGroup(BindingKind.DepthTexture, b.DepthView)) },
		{ "computes: a dispatch without a pipeline", b => b.BeginCompute().Dispatch(1, 1) },
		{ "computes: a dispatch without bind group 0 of its pipeline", b => { var pass = b.BeginCompute(); pass.SetPipeline(b.Device.CreateComputePipeline("late", s_compute with { Groups = [b.Layout] })); pass.Dispatch(1, 1); } },
		{ "computes: a dispatch that reads a texture that it writes", b => // also another level of it
			{
				var (texture, pass) = (b.MakeStorage(levels: 2), b.BeginCompute());
				b.SetUp(pass, [Bench.Written(), new(1, BindingKind.UnfilteredTexture, ShaderStages.Compute)], new(0, b.MakeStorageView(texture, 0)), new(1, b.MakeStorageView(texture, 1)));
				pass.Dispatch(1, 1);
			} },
		{ "computes: a dispatch that writes the same level of a texture twice", b =>
			{
				var (texture, pass) = (b.MakeStorage(), b.BeginCompute());
				b.SetUp(pass, [Bench.Written(0), Bench.Written(1)], new(0, b.MakeStorageView(texture)), new(1, b.MakeStorageView(texture, 0)));
				pass.Dispatch(1, 1);
			} },

		{ "late: a bind group with a texture without Storage at binding 0", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.Written()]), [new(0, b.MakeTarget(TextureFormat.R32Float))]) },
		{ "late: a bind group with a texture without Sampled at binding 0", b => b.MakeGroup(BindingKind.UnfilteredTexture, b.MakeTarget(TextureFormat.R32Float, usage: TextureUsage.Storage)) },
		{ "late: a bind group with a storage texture in R32Float at binding 0, which is in R32Uint", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.Written(format: TextureFormat.R32Uint)]), [new(0, b.MakeStorageView(b.MakeStorage()))]) },
		{ "late: a bind group with a storage texture of several levels at binding 0", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.Written()]), [new(0, b.MakeStorageView(b.MakeStorage(levels: 2)))]) },
		{ "late: a bind group with a CubeTexture at binding 0, which is a StorageTexture", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.Written()]), [new(0, b.MakeCube())]) },
		{ "late: a bind group with a UnfilteredTexture at binding 0, which is a Texture", b => b.MakeGroup(BindingKind.Texture, b.MakeStorageView(b.MakeStorage())) },
		{ "late: a bind group with a UintTexture at binding 0, which is a UnfilteredTexture", b => b.MakeGroup(BindingKind.UnfilteredTexture, b.MakeTarget(TextureFormat.R32Uint)) },
		{ "late: a layout with a StorageTexture in Rgba8Unorm for Compute, which CanCompute does not promise", b => b.Device.CreateLayout("late", [Bench.Written(format: TextureFormat.Rgba8Unorm)]) },
		{ "late: a layout with a StorageTexture in R32Float for Fragment, which CanCompute does not promise", b => b.Device.CreateLayout("late", [Bench.Written() with { Stages = ShaderStages.Fragment }]) },

		{ "other: a texture in R32Float for Sampled, without CanCompute", b => { b.Device.HasCompute = false; b.MakeTexture(TextureFormat.R32Float, TextureUsage.Sampled); } },
		{ "other: a texture in R32Uint for Sampled, without CanCompute", b => { b.Device.HasCompute = false; b.MakeTexture(TextureFormat.R32Uint, TextureUsage.Sampled); } },
		{ "other: a texture in Rgba8Unorm for Storage, without CanCompute", b => { b.Device.HasCompute = false; b.MakeTexture(TextureFormat.Rgba8Unorm, TextureUsage.Storage); } },
		{ "late: a layout with a StorageTexture for Compute, without CanCompute", b => { b.Device.HasCompute = false; b.Device.CreateLayout("late", [Bench.Written()]); } },
		{ "late: a layout with a UnfilteredTexture for Fragment, without CanCompute", b => { b.Device.HasCompute = false; b.Device.CreateLayout("late", [new(0, BindingKind.UnfilteredTexture, ShaderStages.Fragment)]); } },
		{ "late: a layout with a UintTexture for Fragment, without CanCompute", b => { b.Device.HasCompute = false; b.Device.CreateLayout("late", [new(0, BindingKind.UintTexture, ShaderStages.Fragment)]); } },
		{ "late: a layout with a Uniform for Vertex, Compute, without CanCompute", b => { b.Device.HasCompute = false; b.Device.CreateLayout("late", [new(0, BindingKind.Uniform, ShaderStages.Vertex | ShaderStages.Compute, 16)]); } },

		// Indirect draws, and buffers that dispatches write. First what the base of all devices sees.
		{ "pass: it draws indirectly, which this GPU cannot", b => { var draws = b.MakeDraws(); b.Device.HasIndirect = false; b.DrawIndirect(draws); } },
		{ "pass: it was given a buffer of draws that is none", b => b.DrawIndirect(default) },
		{ "pass: it was given a draw with a negative number", b => b.DrawIndirect(b.MakeDraws(), count: -1) },
		{ "pass: it was given draws that do not begin at a multiple of 4", b => b.DrawIndirect(b.MakeDraws(), 6) },
		{ "pass: it was used after it ended", b => { var draws = b.MakeDraws(); var pass = b.Ready(); pass.End(); pass.DrawIndexedIndirect(draws, 0, 1); } },

		{ "pass: a buffer of draws that is unknown or released", b => b.DrawIndirect(s_unknown) },
		{ "draws: a buffer was released in the pass that uses it", b => { var draws = b.MakeDraws(); b.Ready().DrawIndexedIndirect(draws, 0, 1); b.Device.Release(draws); } },
		{ "pass: an indirect draw from a buffer without Indirect", b => b.DrawIndirect(b.Vertices) },
		{ "pass: an indirect draw beyond the end of its buffer", b => b.DrawIndirect(b.MakeDraws(), 24) },
		{ "pass: an indirect draw beyond the end of its buffer", b => b.DrawIndirect(b.MakeDraws(), 0, 3) },
		{ "pass: an indirect draw beyond the end of its buffer", b => b.DrawIndirect(b.MakeDraws(), ulong.MaxValue - 3) },
		{ "pass: an indirect draw with numbers that neither the CPU nor a dispatch of the frame wrote", b => b.DrawIndirect(b.MakeDraws(isWritten: false)) },
		{ "pass: an indirect draw with numbers that neither the CPU nor a dispatch of the frame wrote", b => // that of an earlier frame wrote over those of the CPU, or was dropped
			{
				var draws = b.MakeDraws();
				b.Dispatch([Bench.WrittenBuffer()], draws);
				b.Device.SubmitFrame();
				b.DrawIndirect(draws);
			} },
		{ "pass: an indirect draw with numbers that neither the CPU nor a dispatch of the frame wrote", b => // one that only reads them
			{
				var draws = b.MakeDraws(isWritten: false);
				b.Dispatch([Bench.ReadBuffer()], draws);
				b.DrawIndirect(draws);
			} },
		{ "pass: an indirect draw with a vertex buffer 0 that neither the CPU nor a dispatch of the frame wrote", b => b.DrawIndirect(b.MakeDraws(), vertices: b.MakeResults()) },
		{ "pass: an indirect draw with a vertex buffer 0 that neither the CPU nor a dispatch of the frame wrote", b => // the dispatch comes too late
			{
				var (draws, results) = (b.MakeDraws(), b.MakeResults());
				b.DrawIndirect(draws, vertices: results);
				b.Dispatch([Bench.WrittenBuffer()], results);
			} },
		{ "pass: a draw without an index buffer", b =>
			{
				var draws = b.MakeDraws();
				var pass = b.Begin();
				pass.SetPipeline(b.Pipeline);
				pass.SetBindGroup(0, b.Group);
				pass.SetVertexBuffer(0, b.Vertices);
				pass.DrawIndexedIndirect(draws, 0, 1);
			} },
		{ "draws: a buffer was written after a command of the frame used it", b => { var draws = b.MakeDraws(); b.Dispatch([Bench.WrittenBuffer()], draws); b.Device.WriteBuffer(draws, 0, new byte[4]); } },
		{ "draws: a buffer was written after a command of the frame used it", b => { var draws = b.MakeDraws(); b.DrawIndirect(draws); b.Device.WriteBuffer(draws, 0, new byte[4]); } },
		{ "computes: a dispatch that has a buffer that it writes at two bindings", b => b.Dispatch([Bench.WrittenBuffer(), Bench.ReadBuffer(1)], [.. Enumerable.Repeat(b.MakeDraws(), 2)]) },
		{ "computes: a dispatch that has a buffer that it writes at two bindings", b => b.Dispatch([Bench.WrittenBuffer(), Bench.WrittenBuffer(1)], [.. Enumerable.Repeat(b.MakeDraws(), 2)]) },
		{ "late: a compute pipeline with 9 storage buffers, which CanDrawIndirect does not promise", b => b.Device.CreateComputePipeline("late", s_compute with { Groups =
			[b.Device.CreateLayout("four", [.. Enumerable.Range(0, 4).Select(slot => Bench.WrittenBuffer((uint)slot))]), b.Device.CreateLayout("five", [.. Enumerable.Range(0, 5).Select(slot => Bench.ReadBuffer((uint)slot))])] }) },
		{ "late: a bind group with a buffer without Storage at binding 0", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.ReadBuffer()]), [new(0, b.Vertices)]) },
		{ "late: a bind group with a buffer without Storage at binding 0", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.WrittenBuffer()]), [new(0, b.Vertices)]) },
		{ "late: a bind group with 18 bytes of a storage buffer at binding 0, not a multiple of 4", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.WrittenBuffer()]), [new(0, b.MakeDraws(), 0, 18)]) },
		{ "late: a bind group with 18 bytes of a storage buffer at binding 0, not a multiple of 4", b => b.Device.CreateBindGroup("late", b.Device.CreateLayout("one", [Bench.ReadBuffer()]), [new(0, b.Device.CreateBuffer("odd", BufferUsage.Storage, 256 + 18), 256)]) },
		{ "late: a layout with a StorageWrite for Vertex, which CanDrawIndirect does not promise", b => b.Device.CreateLayout("late", [Bench.WrittenBuffer() with { Stages = ShaderStages.Vertex }]) },
		{ "late: a layout with a StorageWrite for Compute, without CanDrawIndirect", b => { b.Device.HasIndirect = false; b.Device.CreateLayout("late", [Bench.WrittenBuffer()]); } },
		{ "late: a layout with a StorageWrite for Fragment, without CanWriteInFragments", b => { b.Device.HasFragmentWrites = false; b.Device.CreateLayout("late", [Bench.WrittenBuffer() with { Stages = ShaderStages.Fragment }]); } },
		{ "late: a layout with a StorageWrite for Compute, without CanCompute", b => { b.Device.HasCompute = false; b.Device.CreateLayout("late", [Bench.WrittenBuffer()]); } },
		{ "late: a buffer for Vertex, Indirect, without CanDrawIndirect", b => { b.Device.HasIndirect = false; b.Device.CreateBuffer("late", BufferUsage.Vertex | BufferUsage.Indirect, 16); } },
	};

	[Theory]
	[MemberData(nameof(Kinds))]
	public void ItFindsMistakes(string expected, Action<Bench> mistake)
	{
		var bench = new Bench();
		mistake(bench);
		Assert.Equal([expected], [.. ErrorsOf(bench.Device), .. bench.Device.Mistakes]);
	}

	[Fact]
	public void WithoutCanPrepass()
	{
		var b = new Bench();
		var second = b.MakeTarget(TextureFormat.Rg16Float);
		b.Device.HasPrepass = false;
		b.Device.Calls.Clear();
		Assert.True(b.Device.CreatePipeline("late", s_two).IsNull);
		b.Begin(new(b.TargetView, LoadOp.Clear, Second: second)).End();
		Assert.False(b.Device.SubmitFrame());
		const string mistake = "it has a second target, which this GPU cannot draw into";
		Assert.Equal([$"late: {mistake}", $"pass: {mistake}"], ErrorsOf(b.Device));
		Assert.Equal(["StartFrame", "Drop"], b.Device.Calls);
		Assert.Empty(b.Device.Mistakes);
	}

	[Fact]
	public void WithoutCanCompute()
	{
		var b = new Bench();
		b.Device.HasCompute = false;
		b.Device.Calls.Clear();
		Assert.True(b.Device.CreateComputePipeline("late", s_compute).IsNull);
		var pass = b.BeginCompute();
		pass.SetPipeline(new(1));
		pass.SetBindGroup(0, b.Group);
		pass.Dispatch(1, 1);
		pass.End();
		Assert.False(b.Device.SubmitFrame());
		const string mistake = "it computes, which this GPU cannot";
		Assert.Equal([$"late: {mistake}", $"computes: {mistake}"], ErrorsOf(b.Device));
		Assert.Equal(["StartFrame", "Drop"], b.Device.Calls);
		Assert.Empty(b.Device.Mistakes);
	}

	// One without compute shaders that says it can has not understood the question.
	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void WithoutCanDrawIndirect(bool computes, bool drawsIndirectly)
	{
		var b = new Bench();
		var draws = b.MakeDraws();
		(b.Device.HasCompute, b.Device.HasIndirect) = (computes, drawsIndirectly);
		b.Device.Calls.Clear();
		var pass = b.Begin();
		pass.DrawIndexedIndirect(draws, 0, 0);
		pass.DrawIndexedIndirect(draws, 0, 1);
		pass.DrawIndexed(3);
		pass.End();
		Assert.False(b.Device.SubmitFrame());
		Assert.Equal(["pass: it draws indirectly, which this GPU cannot"], ErrorsOf(b.Device));
		Assert.Equal(["StartFrame", "StartPass", "Drop"], b.Device.Calls);
		Assert.Equal(0, b.Device.Draws);
		Assert.Empty(b.Device.Mistakes);
	}

	[Fact]
	public void WrittenBuffersThatAreAllowed()
	{
		var b = new Bench();
		b.Device.KeepsData = true;
		var (draws, own) = (b.MakeDraws(isWritten: false), b.MakeDraws());
		var results = b.MakeResults();
		for (var frame = 0; frame < 3; frame++)
		{
			b.Device.BeginFrame();
			b.Device.WriteBuffer(results, 0, new byte[4]); // before the dispatch
			// Written, read by the next dispatch of the pass, by turns; and one that is only read may be at two bindings.
			var pass = b.BeginCompute();
			b.SetUp(pass, [Bench.WrittenBuffer(), Bench.ReadBuffer(1), Bench.ReadBuffer(2)], new(0, results), new(1, own), new(2, own));
			pass.Dispatch(1, 1);
			b.SetUp(pass, [Bench.WrittenBuffer(), Bench.ReadBuffer(1)], new(0, draws), new(1, results));
			pass.Dispatch(1, 1);
			pass.End();
			for (var view = 0; view < 2; view++)
			{
				var drawing = b.Ready();
				drawing.SetVertexBuffer(0, results);
				drawing.DrawIndexedIndirect(draws, (ulong)view * 20, 1);
				drawing.DrawIndexedIndirect(own, 0, 2); // the numbers of the CPU stay good
				drawing.DrawIndexedIndirect(own, 40, 0);
				drawing.End();
			}
			if (frame == 1)
				b.Device.DropFrame();
			else
			{
				if (frame == 2)
					b.Device.Release(draws); // its pass has ended, the frame has not
				Assert.True(b.Device.SubmitFrame());
			}
			// Each call is one draw, whatever its numbers are.
			Assert.Equal(4, b.Device.Draws);
			Assert.Equal([(1, draws, 0, 1), (1, own, 0, 2), (2, draws, 20, 1), (2, own, 0, 2)], b.Device.Drawn.Select(draw => (draw.Pass, draw.Indirect!.Value.Buffer, draw.Indirect.Value.Offset, draw.Indirect.Value.Count)));
			Assert.All(b.Device.Drawn, draw => Assert.Equal((0, 0, true), (draw.First, draw.Instances, draw.Buffers.ContainsKey(0))));
		}
		// Eight storage buffers in the compute shader; those of other stages do not count.
		BindingLayout[] nine = [.. Enumerable.Range(0, 8).Select(slot => Bench.WrittenBuffer((uint)slot)), new(8, BindingKind.Storage, ShaderStages.Fragment, 16)];
		b.Device.CreateComputePipeline("eight", s_compute with { Groups = [b.Device.CreateLayout("nine", nine)] });
		Assert.Empty(ErrorsOf(b.Device));
		Assert.Empty(b.Device.Mistakes);
	}

	[Fact]
	public void WrongFrameIsDroppedWithoutFinishingIt()
	{
		var b = new Bench();
		b.Device.Calls.Clear();
		b.Begin().SetPipeline(default);
		Assert.False(b.Device.CheckFrame());
		Assert.False(b.Device.SubmitFrame());
		Assert.Equal(["StartFrame", "StartPass", "Drop"], b.Device.Calls);

		b.Draw();
		Assert.True(b.Device.CheckFrame());
		Assert.True(b.Device.SubmitFrame());
	}

	[Fact]
	public void FrameThatTheDeviceRefusedIsNotSubmitted()
	{
		var device = new BlankDevice();
		device.BeginFrame();
		device.Errors.Lost = "refused"; // all that Check looks at
		Assert.False(device.CheckFrame());
		device.Errors.Lost = null;
		Assert.False(device.CheckFrame());
		Assert.False(device.SubmitFrame());
		Assert.Equal(["StartFrame", "Check", "Drop"], device.Calls);
	}

	[Fact]
	public void AppWithoutAWindowLeavesThatOfAnotherAlone()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var window = h.App.GetWorld().Entity().Set(new Window { LogicalSize = new(320, 200), Handle = s_window }).Set<PrimaryWindow>().ID;
		var other = new RenderHarness(device: device);
		for (var i = 0; i < 3; i++)
		{
			h.Frame();
			other.Frame();
		}
		other.Dispose();
		Assert.Equal(3, device.Calls.Count(call => call == "Present"));
		Assert.DoesNotContain("FreeWindow", device.Calls);

		h.Get<Window>(window).Handle = default;
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Single(device.Calls, "FreeWindow");
	}

	// Draws with a pipeline whose layout for the camera's view is its own, as docs/render.md says.
	private sealed class OwnViewDrawer : IDrawer
	{
		private readonly PipelineId _pipeline;

		public OwnViewDrawer(RenderDevice device)
		{
			var view = device.CreateLayout("own view", [new(0, BindingKind.Uniform, ShaderStages.Vertex | ShaderStages.Fragment, 160, HasOffset: true)]);
			_pipeline = device.CreatePipeline("own view", new(s_shader, s_shader, [view], [], TextureFormat.Rgba8UnormSrgb, 4, BlendMode.BlendWithDepth, CullMode.None, false, 0));
		}

		public void Prepare(int view, Span<PhaseItem> run) { }

		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
		{
			pass.Encoder.SetPipeline(_pipeline);
			pass.Encoder.Draw(3);
		}
	}

	[Fact]
	public void WhatIsAllowedIsNoMistake()
	{
		var b = new Bench();
		var device = b.Device;
		device.Release(b.View); // the bind group keeps it
		device.Release(b.Texture);
		for (var frame = 0; frame < 3; frame++)
		{
			device.WriteBuffer(b.Vertices, 0, new byte[4]);
			device.BeginFrame();
			var pass = b.Ready();
			device.WriteBuffer(b.Uniform, 0, new byte[4]); // set, but not drawn with yet
			pass.Draw(3);
			pass.End();
			b.Draw();
			if (frame == 1)
				device.DropFrame();
			else
				Assert.True(device.SubmitFrame());
		}
		var used = b.Ready();
		used.Draw(3);
		used.End();
		device.Release(b.Pipeline); // its pass has ended, the frame has not
		device.Release(b.Group);
		Assert.True(device.SubmitFrame());
		Assert.Equal(["pass"], device.Passes);
		Assert.Equal(1, device.Draws);

		// Depth alone, kept for a later pass of the frame.
		b = new Bench();
		b.Device.BeginFrame();
		var shadow = b.Device.BeginPass("shadow", new(default, LoadOp.Clear, Depth: b.DepthView, KeepDepth: true));
		shadow.SetPipeline(b.Device.CreatePipeline("shadow", s_shadow with { ClampsDepth = true }));
		shadow.Draw(3);
		shadow.End();
		var shows = b.Begin();
		shows.SetBindGroup(0, b.Device.CreateBindGroup("shadow", b.ShadowLayout, [new(0, b.DepthLayers), new(1, b.Compares)]));
		shows.SetPipeline(b.MakePipeline(TextureFormat.Rgba8Unorm, b.ShadowLayout));
		shows.SetVertexBuffer(0, b.Vertices);
		shows.Draw(3);
		shows.End();
		Assert.True(b.Device.SubmitFrame());
		Assert.Empty(b.Device.Mistakes);

		// Two targets and their depth, which the next pass reads, the one after it goes on with, and the last one reads again.
		foreach (var samples in new[] { 1, 4 })
		{
			b = new Bench();
			var (second, depth) = (b.MakeTarget(TextureFormat.Rg16Float, samples), b.MakeTarget(TextureFormat.Depth32Float, samples));
			BindGroupId[] read =
			[
				b.MakeGroup(samples == 1 ? BindingKind.Texture : BindingKind.MultisampledTexture, second),
				b.MakeGroup(samples == 1 ? BindingKind.DepthTexture : BindingKind.MultisampledDepthTexture, depth),
			];
			var first = b.Begin(new(b.MakeTarget(TextureFormat.Rgba8Unorm, samples), LoadOp.Clear, Depth: depth, KeepDepth: true, Second: second));
			first.SetPipeline(b.Device.CreatePipeline("two", s_two with { Samples = samples }));
			first.Draw(3);
			first.End();
			foreach (var loads in new[] { false, true, false })
			{
				var next = b.Begin(new(b.TargetView, LoadOp.Clear, Depth: loads ? depth : default, KeepDepth: loads, LoadDepth: loads));
				next.SetBindGroup(0, read[0]);
				if (!loads)
					next.SetBindGroup(1, read[1]);
				next.End();
			}
			Assert.True(b.Device.SubmitFrame());
			Assert.Empty(b.Device.Mistakes);
		}

		// Depth between two passes, in four levels of one texture, which the next dispatch reads together, and the last pass what that wrote. Two textures by turns.
		b = new Bench();
		var kept = b.MakeTarget(TextureFormat.Depth32Float);
		var levels = b.MakeStorage(levels: 4);
		TextureViewId[] turns = [b.MakeStorageView(b.MakeStorage()), b.MakeStorageView(b.MakeStorage())];
		BindingLayout[] both = [Bench.Written(), new(1, BindingKind.UnfilteredTexture, ShaderStages.Compute)];
		b.Begin(new(b.TargetView, LoadOp.Clear, Depth: kept, KeepDepth: true)).End();
		var computes = b.BeginCompute();
		b.SetUp(computes, [.. Enumerable.Range(0, 4).Select(level => Bench.Written((uint)level)), new(4, BindingKind.DepthTexture, ShaderStages.Compute)],
			[.. Enumerable.Range(0, 4).Select(level => new Binding((uint)level, b.MakeStorageView(levels, level))), new(4, kept)]);
		computes.Dispatch(1, 1);
		b.SetUp(computes, both, new(0, turns[0]), new(1, b.MakeStorageView(levels)));
		computes.Dispatch(1, 1);
		b.SetUp(computes, both, new(0, turns[1]), new(1, turns[0]));
		computes.Dispatch(1, 1);
		b.SetUp(computes, both, new(0, turns[0]), new(1, turns[1]));
		computes.Dispatch(1, 1);
		computes.Dispatch(0, 1);
		computes.End();
		var goesOn = b.Begin(new(b.TargetView, LoadOp.Clear, Depth: kept, LoadDepth: true));
		goesOn.SetBindGroup(0, b.MakeGroup(BindingKind.UnfilteredTexture, turns[0]));
		goesOn.End();
		Assert.True(b.Device.SubmitFrame());
		Assert.Equal(["pass", "computes", "pass"], b.Device.Passes);
		Assert.Empty(b.Device.Mistakes);

		// The faces of a cube, written one by one and read together.
		b = new Bench();
		var faces = b.MakeLayers(6);
		for (var face = 0; face < 6; face++)
			b.Device.WriteTexture(faces, 0, 0, 4, 4, new byte[64], 16, face);
		b.Device.CreateBindGroup("cube", b.CubeLayout, [new(0, b.Device.CreateView("cube", faces, new(TextureFormat.Rgba8Unorm, Kind: ViewKind.Cube)))]);
		Assert.Empty(ErrorsOf(b.Device));
		Assert.Empty(b.Device.Mistakes);

		// Set before the pipeline, whose layout is another one with the same bindings.
		b = new Bench();
		var same = b.Device.CreateLayout("same", [new(1, BindingKind.Texture, ShaderStages.Fragment), new(0, BindingKind.Uniform, ShaderStages.Vertex, 16)]);
		var early = b.Begin();
		early.SetBindGroup(0, b.Group);
		early.SetVertexBuffer(0, b.Vertices);
		early.SetPipeline(b.MakePipeline(TextureFormat.Rgba8Unorm, same));
		early.Draw(3);
		early.End();
		Assert.Empty(ErrorsOf(b.Device));
		Assert.Empty(b.Device.Mistakes);

		using var h = new RenderHarness(device: device);
		var number = h.Render.App.GetResource<RenderPhases>().AddDrawer(new OwnViewDrawer(device));
		h.Render.App.AddSystem((ResMut<RenderPhases> phases) => phases.Value[0].Transparent.Add(new() { Drawer = number })).InStage(RenderSteps.Queue).Build();
		h.Frame();
		Assert.Equal(2, device.Draws); // its own, and the camera's picture over the target
		Assert.Empty(h.Errors);
		Assert.Empty(ErrorsOf(device));
		Assert.Empty(device.Mistakes);
	}

	// Draws with a group 0 of its own, and gives the camera's back.
	private sealed class OwnGroupDrawer(RenderDevice device) : IDrawer
	{
		private readonly BindGroupLayoutId _layout = device.CreateLayout("own group", [new(0, BindingKind.Uniform, ShaderStages.Fragment, 16)]);

		public bool GivesBack = true;

		public void Prepare(int view, Span<PhaseItem> run) { }

		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
		{
			var encoder = pass.Encoder;
			encoder.SetPipeline(device.CreatePipeline("own group", new(s_shader, s_shader, [_layout], [], TextureFormat.Rgba8UnormSrgb, 4, BlendMode.BlendWithDepth, CullMode.None, false, 0)));
			encoder.SetBindGroup(0, device.CreateBindGroup("own group", _layout, [new(0, device.CreateBuffer("own group", BufferUsage.Uniform, 16))]));
			encoder.Draw(3);
			if (GivesBack)
				pass.BindView();
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void DrawerMayBindAGroupOfItsOwnInThePlaceOfTheView(bool givesBack)
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var phases = h.Render.App.GetResource<RenderPhases>();
		var (own, view) = (phases.AddDrawer(new OwnGroupDrawer(device) { GivesBack = givesBack }), phases.AddDrawer(new OwnViewDrawer(device)));
		h.Render.App.AddSystem((ResMut<RenderPhases> phases) => phases.Value[0].Transparent.AddRange([new() { Drawer = own }, new() { Drawer = view }])).InStage(RenderSteps.Queue).Build();
		h.Frame();
		Assert.Equal(givesBack, device.Mistakes.Count == 0);
	}

	public enum UiTarget { Window, Image, ImageOfACamera }

	// Fills its element, with objects of its own.
	private sealed class Painter : IUiPainter
	{
		private BindGroupLayoutId _layout;
		private BufferId _color;
		private BindGroupId _group;
		private PipelineId _pipeline;

		public void Paint(ref UiPaintContext context)
		{
			var device = context.Device;
			if (_layout.IsNull)
			{
				_layout = device.CreateLayout("painter", [new(0, BindingKind.Uniform, ShaderStages.Fragment, 16)]);
				_color = device.CreateBuffer("painter", BufferUsage.Uniform, 16);
				_group = device.CreateBindGroup("painter", _layout, [new(0, _color)]);
				_pipeline = device.CreatePipeline("painter", new(s_shader, s_shader, [_layout], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Blend, CullMode.None, false, 0));
			}
			device.WriteBuffer(_color, 0, MemoryMarshal.AsBytes<Vector4>([Vector4.One]));
			context.Pass.SetPipeline(_pipeline);
			context.Pass.SetBindGroup(0, _group);
			context.Pass.Draw(3);
		}

		public void Release(RenderDevice device)
		{
			device.Release(_layout);
			device.Release(_color);
			device.Release(_group);
			device.Release(_pipeline);
		}
	}

	/// <summary>One of all that is drawn: in a window, in images, and by a UI over one of them.</summary>
	private sealed class Scene
	{
		private readonly RenderHarness _h;
		private readonly BlankDevice _device;
		private readonly Painter _painter = new();
		private readonly List<ulong> _things = [];
		private readonly ulong _window, _second;
		private ulong _mask;
		private readonly Handle<Image> _page;
		private int _z;

		private World World => _h.App.GetWorld();

		public List<(string Source, Exception Error)> Errors => _h.Errors;

		/// <summary>The labels of all passes there were.</summary>
		public readonly HashSet<string> Passes = [];

		public Scene(BlankDevice device, UiTarget where, bool hasPointShadows = true, bool asksGpuToCull = false)
		{
			_device = device;
			_h = new(plugins: app => app.AddPlugin(new PbrPlugin()), device: device, executor: new ThreadedSystemExecutor(4));
			_h.CullsOnGpu(asksGpuToCull);
			var app = _h.App;
			app.FewThings = 1;
			_window = World.Entity().Set(new Window { LogicalSize = new(320, 200), Handle = s_window }).Set<PrimaryWindow>().ID;
			_page = _h.Images.Add(Image.NewRenderTarget(128, 128));
			app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = where == UiTarget.Window ? default : new() { Image = _page } });
			app.AddPlugin(new UiTextEditPlugin());
			app.AddPlugin(new UiMaterialPlugin<DocExamples.CooldownMaterial> { FragmentShader = _h.Shaders.Add(new Shader { Source = DocExamples.CooldownMaterial.Shader }) });
			app.AddPlugin(new FpsOverlayPlugin());
			app.AddPlugin(new WireframePlugin()).AddPlugin(new Wireframe2dPlugin());
			app.GetResource<WireframeConfig>().Global = app.GetResource<Wireframe2dConfig>().Global = true;
			app.AddPlugin(new Material2dPlugin<DocExamples.StripeMaterial> { FragmentShader = _h.Shaders.Add(new Shader { ImportName = "test::stripes", Source = DocExamples.StripeMaterial.Shader }) });
			app.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = _h.Shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });

			var photo = _h.Images.Add(new Image { Width = 8, Height = 8, Data = new byte[256], Mipmaps = true });
			var small = _h.Images.Add(Image.FromPixels(4, 4, new byte[64]));
			var picture = _h.Images.Add(Image.NewRenderTarget(32, 32));

			// Cameras: to an image that others show, to the window in 2D and 3D, and to the harness's own image.
			_h.SpawnCamera(-1, ClearColorConfig.Default, target: picture);
			if (where == UiTarget.ImageOfACamera)
				_h.SpawnCamera(-1, ClearColorConfig.Default, target: _page);
			World.Entity().Set(new Camera2d());
			_second = World.Entity().Set(new Window { LogicalSize = new(100, 80), Handle = new(WindowSystem.Win32, 2, 1) }).ID;
			World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Window = _second } });
			World.Entity().Set(Msaa.Off).Set(new Camera2d()).Set(new Smaa()).Set(new Fxaa()).Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Viewport = new() { X = 10, Y = 10, Width = 50, Height = 50 } });
			var sky = new Skybox { Image = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black)) };
			foreach (var (order, msaa) in new[] { (2, Msaa.Sample4), (3, Msaa.Off) })
			{
				var camera = World.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(msaa).Set(new Camera3d()).Set(new Camera { Order = order, ClearColor = ClearColorConfig.None }).Set(sky).Set(new MotionBlur()).Set(new VolumetricFog()).Set(new AtmosphereSettings())
					.Set(new DepthOfField { Mode = msaa == Msaa.Off ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Gaussian });
				if (msaa == Msaa.Off)
					camera.Set(ClusterConfig.XYZ(4, 3, 2)).Set(new OrderIndependentTransparencySettings()).Set<Hdr>().Set(new ScreenSpaceReflections()).Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing());
				if (asksGpuToCull && device.CanDrawIndirect)
					camera.Set<OcclusionCulling>();
			}
			World.Entity().Set(new Camera2d()).Set(new ContrastAdaptiveSharpening { Denoise = true }).Set(new LensDistortion()).Set(new ChromaticAberration()).Set(new Vignette()).Set(new Bloom()).Set(new Fxaa()).Set(Tonemapping.Reinhard).Set(new Camera { Order = 4, ClearColor = ClearColorConfig.None });
			World.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set<Hdr>().Set(new Camera { Order = 5, ClearColor = ClearColorConfig.None }).Set(sky)
				.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky.Image }).Set(new DistanceFog());
			var last = World.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(Bloom.OldSchool).Set(DebandDither.Enabled).Set(new Fxaa()).Set(sky)
				.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky.Image }).Set(new DistanceFog { DirectionalLightColor = Color.White })
				.Set(new Camera { Order = 6, ClearColor = ClearColorConfig.None, Viewport = new() { Width = 50, Height = 40 } });
			if (device.HasIndirect) // or it is reported
				last.Set(new AutoExposure());

			Sprites(photo, small, picture, _page);
			_things.Add(World.Entity().Set(new Transform()).Set(new Sprite { Image = _h.Images.Add(new Image { Width = 4, Height = 4, Data = new byte[128], Format = ImageFormat.Rgba16Float, Mipmaps = true }) }).ID);
			Tiles();
			Texts();
			app.GetResource<GizmoConfigStore>().Group<AabbGizmoConfigGroup>().DrawAll = true;
			app.AddSystem((Gizmos gizmos) => gizmos.Sphere(default, 1, Color.Red, 32 * _h.App.GetResource<Assets<Mesh>>().Count)).InStage(Stage.Update).Build();
			Meshes(photo, picture);
			Bars();
			Faces();
			Cubes(photo, picture);
			Ranges();
			Lights(photo, small, hasPointShadows);
			Probes(sky.Image, hasMaps: hasPointShadows);
			_h.Spawn(Screenshot.PrimaryWindow());
			_h.Spawn(Screenshot.Image(_page));
			_h.Spawn(new Quad());
			_h.Spawn(new Quad { Image = small, Phase = QuadPhase.Opaque });
			Ui(photo, picture);
		}

		private void Sprites(Handle<Image> photo, Handle<Image> small, Handle<Image> picture, Handle<Image> page)
		{
			void Add(Sprite sprite) => _things.Add(World.Entity().Set(Transform.FromXYZ(0, 0, ++_z)).Set(sprite).ID);
			var layout = _h.App.GetResource<Assets<TextureAtlasLayout>>().Add(TextureAtlasLayout.FromGrid(new(2, 2), 2, 2));
			Add(Sprite.FromColor(Color.Red, new(10, 10)));
			Add(new() { Image = photo });
			Add(new() { Image = photo, AlphaMode = SpriteAlphaMode.Opaque });
			Add(new() { Image = photo, AlphaMode = SpriteAlphaMode.Mask(0.5f) });
			Add(new() { Image = small, CustomSize = new(20, 20), ImageMode = SpriteImageMode.Sliced(new() { Border = BorderRect.All(1) }) });
			Add(new() { Image = small, CustomSize = new(20, 20), ImageMode = SpriteImageMode.Tiled(true, true, 1) });
			Add(new() { Image = small, Atlas = new() { Layout = layout, Index = 1 } });
			Add(new() { Image = picture });
			Add(new() { Image = page });
		}

		private void Tiles()
		{
			Handle<Image>[] tilesets = [.. new[] { true, false }.Select(mipmaps => _h.Images.Add(new Image { Width = 4, Height = 4, Data = new byte[4 * 4 * 4 * 3], ArrayLayers = 3, Mipmaps = mipmaps }))];
			foreach (var (tileset, alpha) in new[] { (0, AlphaMode2d.Opaque), (0, AlphaMode2d.Blend), (1, AlphaMode2d.Blend), (1, AlphaMode2d.Mask(0.5f)) })
				_things.Add(World.Entity().Set(Transform.FromXYZ(0, 0, ++_z)).Set(new TilemapChunk { ChunkSize = new(3, 2), TileDisplaySize = new(4), Tileset = tilesets[tileset], AlphaMode = alpha })
					.Set(new TilemapChunkTileData { Tiles = new TileData[6] }).ID);
		}

		private void Texts()
		{
			foreach (var text in (string[])["Text in the world", "Another\nfont"])
			{
				var entity = World.Entity().Set(Transform.FromXYZ(0, 0, ++_z)).Set(new Text2d(text) { Font = Assets<Font>().Add(FontTests.Roboto), FontSize = 12 }).Set(new TextBounds { Width = 60 });
				_things.Add(entity.ID);
				var span = World.Entity().Set(new Text2dSpan(" and more") { Font = Assets<Font>().Add(FontTests.Roboto.Heavier()), FontSize = 30, Color = Color.Red }).ID;
				entity.AddChild(span);
				_things.Add(span);
			}
		}

		private void Meshes(Handle<Image> photo, Handle<Image> picture)
		{
			void Add<T>(Mesh mesh, T material) where T : struct, IMaterial2d<T> => _things.Add(World.Entity().Set(Transform.FromXYZ(0, 0, ++_z))
				.Set(new Mesh2d { Mesh = Assets<Mesh>().Add(mesh) }).Set(new MeshMaterial2d<T> { Material = Assets<T>().Add(material) }).ID);
			Add(Mesh.Rectangle(10, 10), new ColorMaterial { Texture = photo });
			Add(Mesh.Circle(10), new ColorMaterial { AlphaMode = AlphaMode2d.Blend });
			Add(new() { Positions = [new(0, 0, 0), new(9, 0, 0), new(0, 9, 0)] }, new ColorMaterial { Texture = picture, AlphaMode = AlphaMode2d.Mask(0.5f) });
			Add(Mesh.Rectangle(5, 5), new DocExamples.StripeMaterial { Color = Color.Green, Stripes = 2 });
		}

		private void Cubes(Handle<Image> photo, Handle<Image> picture)
		{
			void Add(StandardMaterial material, float mirror = 1) => _things.Add(World.Entity().Set(new Transform { Scale = new(mirror, 1, 1) })
				.Set(new Mesh3d { Mesh = Assets<Mesh>().Add(Mesh.Cuboid()) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(material) }).ID);
			Add(photo);
			Add(photo, mirror: -1);
			Add(new() { BaseColorTexture = picture, AlphaMode = AlphaMode.Blend, CullMode = CullMode.None });
			Add(new() { AlphaMode = AlphaMode.Mask(0.5f), DepthBias = 1 });
			_mask = _things[^1];
			Add(new() { AlphaMode = AlphaMode.Premultiplied });
			Add(new() { AlphaMode = AlphaMode.Add });
			Add(new() { BaseColorTexture = photo, MetallicRoughnessTexture = photo, EmissiveTexture = photo, OcclusionTexture = photo });
			_things.Add(World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(Mesh.Cuboid()) })
				.Set(new MeshMaterial3d<DocExamples.Stripes3d> { Material = Assets<DocExamples.Stripes3d>().Add(new()) }).ID);

			var withTangents = Mesh.Cuboid();
			withTangents.GenerateTangents();
			_things.Add(World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(withTangents) })
				.Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(new() { NormalMapTexture = photo }) }).ID);
			// Each in shaders of its own.
			foreach (var material in new StandardMaterial[]
			{
				new() { Clearcoat = 1 }, new() { Clearcoat = 1, ClearcoatTexture = photo, ClearcoatRoughnessTexture = photo, ClearcoatNormalTexture = photo, AlphaMode = AlphaMode.Mask(0.5f) },
				new() { AnisotropyStrength = 1 }, new() { AnisotropyStrength = 1, AnisotropyTexture = photo, AlphaMode = AlphaMode.Blend },
				new() { DepthMap = photo, AlphaMode = AlphaMode.Mask(0.5f) }, new() { DepthMap = photo, ParallaxMappingMethod = ParallaxMappingMethod.Relief(), Unlit = true },
				new() { DiffuseTransmission = 1 }, new() { DiffuseTransmission = 1, DiffuseTransmissionTexture = photo, ThicknessTexture = photo, AlphaMode = AlphaMode.Mask(0.5f) },
				new() { SpecularTransmission = 1 }, new() { SpecularTransmission = 1, SpecularTransmissionTexture = photo, ThicknessTexture = photo, AlphaMode = AlphaMode.Blend },
				new() { SpecularTransmission = 1, DiffuseTransmission = 1, AlphaMode = AlphaMode.Mask(0.5f) },
				new() { SpecularTexture = photo, SpecularTintTexture = photo },
			})
			{
				_things.Add(World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(withTangents) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(material) }).ID);
			}
			var withUvs1 = Mesh.Cuboid();
			withUvs1.Uvs1 = withUvs1.Uvs;
			// The last one has none yet.
			foreach (var (material, image) in new (StandardMaterial, Handle<Image>)[]
			{
				(new(), photo), (new(), picture), (new() { LightmapExposure = 2, AlphaMode = AlphaMode.Mask(0.5f) }, photo), (new() { AlphaMode = AlphaMode.Blend }, photo), (new() { SpecularTransmission = 1 }, photo), (new(), default),
			})
			{
				_things.Add(World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(withUvs1) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(material) })
					.Set(new Lightmap { Image = image }).ID);
			}
		}

		private void Bars()
		{
			foreach (var material in new StandardMaterial[] { new(), new() { AlphaMode = AlphaMode.Mask(0.5f) }, new() { AlphaMode = AlphaMode.Blend }, new() { SpecularTransmission = 1 } })
			{
				var skin = SkinScene.Skin(World, new());
				_things.Add(World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(SkinScene.Bar()) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(material) }).Set(skin).ID);
				_things.Add(skin.Joints[1]);
			}
		}

		private void Faces()
		{
			foreach (var material in new StandardMaterial[] { new(), new() { AlphaMode = AlphaMode.Mask(0.5f) }, new() { AlphaMode = AlphaMode.Blend } })
			{
				foreach (var hasJoints in new[] { false, true })
				{
					var face = World.Entity().Set(new Mesh3d { Mesh = Assets<Mesh>().Add(SkinScene.Face(SkinScene.Bar(), hasJoints)) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Assets<StandardMaterial>().Add(material) })
						.Set(new MorphWeights(0.5f, 0, 1)).Set(new MeshMorphWeights());
					if (hasJoints)
						face.Set(SkinScene.Skin(World, new()));
					_things.Add(face.ID);
				}
			}
		}

		/// <summary>Of each kind of mesh some that fade and some that do not.</summary>
		private void Ranges()
		{
			foreach (var (i, thing) in _things.Where(World.Has<Mesh3d>).ToArray().Index())
			{
				if (i % 3 > 0)
					World.Entity(thing).Set(i % 3 == 1 ? new VisibilityRange { EndMargin = new(i, i + 5) } : VisibilityRange.Abrupt(1, 20 + i));
			}
		}

		private void Lights(Handle<Image> photo, Handle<Image> small, bool hasPointShadows)
		{
			void Add<T>(T light) where T : struct => _things.Add(World.Entity().Set(Transform.FromXYZ(0, 0, 3)).Set(light).ID);
			Add(new PointLight { ShadowMapsEnabled = hasPointShadows });
			Add(new SpotLight { ShadowMapsEnabled = true });
			Add(new DirectionalLight { ShadowMapsEnabled = true });
			World.Entity(_things[^4]).Set<NotShadowReceiver>();
			World.Entity(_things[^5]).Set<NotShadowCaster>();
			for (var i = 1; i < 4; i++)
				World.Entity(_things[^i]).Set<VolumetricLight>();
			Add(new RectLight());
			Add(new ClusteredDecal { BaseColorTexture = photo, NormalMapTexture = small });
			Add(new ForwardDecal());
			World.Entity(_things[^1]).Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { DepthFadeFactor = 8 }) });
			Add(new FogVolume());
			Add(new Atmosphere { Medium = _h.App.GetResource<Assets<ScatteringMedium>>().Add(ScatteringMedium.Earth) });
			Add(new FogVolume { DensityTexture = _h.Images.Add(new() { Width = 2, Height = 2, ArrayLayers = 3, Data = new byte[48] }) });
		}

		private void Probes(Handle<Image> sky, bool hasMaps)
		{
			for (var i = 0; i < 3; i++)
			{
				var probe = World.Entity().Set(new Transform { Scale = new(3) }).Set(new LightProbe());
				if (hasMaps && i == 0)
					probe.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
				else if (hasMaps && i == 1)
					probe.Set(new EnvironmentMapLight { DiffuseMap = sky, SpecularMap = sky });
				else if (hasMaps)
					probe.Set(new AtmosphereEnvironmentMapLight());
				probe.Set(new IrradianceVolume { Voxels = _h.Images.Add(new() { Width = 2, Height = 2, ArrayLayers = 3 * (i + 1), Data = new byte[48 * (i + 1)] }) });
				_things.Add(probe.ID);
			}
		}

		private void Ui(Handle<Image> photo, Handle<Image> picture)
		{
			EntityView Add(float x, float y, float width = 60, float height = 20)
			{
				var node = World.Entity().Set(new GlobalZIndex(++_z))
					.Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(width), Height = Val.Px(height) });
				_things.Add(node.ID);
				return node;
			}
			Add(0, 0).Set(new BackgroundColor(UiColor.Red)).Set(BorderRadius.All(4)).Set(new BoxShadow { Color = UiColor.Black, BlurRadius = 6 });
			Add(0, 10).Set(new Text("Text")).Set(new TextFont { Size = 14 }).Set(new TextColor(UiColor.White)).Set(TextShadow.Default).Set(new Outline { Color = UiColor.Red, Width = 1 })
				.Set(new Underline()).Set(new UnderlineColor(UiColor.Red)).Set(new Strikethrough()).Set(new TextBackgroundColor(UiColor.Blue));
			var viewport = _h.SpawnCamera(-2, ClearColorConfig.Default, target: _h.Images.Add(Image.NewRenderTarget(8, 8)));
			Add(70, 10).Set(new ViewportNode { Camera = viewport });
			Add(0, 0).Set(new BackgroundColor(UiColor.Red)).Set(new BackdropBlur { Radius = 2 }).Set(new Text("Own")).Set(new UiTargetCamera(viewport));
			Add(5, 5, 40, 40).Set(new BackdropBlur { Radius = 4 });
			Add(50, 5, 20, 20).Set(new BackgroundColor(UiColor.Red)).Set(new BackdropBlur { Radius = 4 }).Set(UiTransform.FromRotation(0.5f));
			Add(10, 10).Set(new UiGradient([new Gradient { Stops = [(0, UiColor.Red), (1, UiColor.Transparent)] }]));
			Add(20, 20, 30, 30).Set(new BackdropBlur { Radius = 2 });
			var framed = Add(20, 30).Set(new BorderGradient([new Gradient { ColorSpace = InterpolationColorSpace.Oklaba, Stops = [(0, UiColor.Red), (1, UiColor.Blue)] }])).Set(new BoxShadow { Color = UiColor.Black, More = [new() { Color = UiColor.Red, BlurRadius = 3 }] });
			framed.Get<UiNode>().Border = UiRect.All(3);
			(framed.Get<UiNode>().Overflow, framed.Get<UiNode>().OverflowClipMargin) = (Overflow.Clip, OverflowClipMargin.ContentBox.WithMargin(2));
			Add(30, 30).Set(new BackgroundColor(UiColor.Red)).Set(Visibility.Hidden);
			Add(20, 40).Set(new UiImage { ImageData = photo });
			Add(20, 40).Set(new UiImage { ImageData = new UiImageDraw { Image = picture, Fit = ImageFit.Stretch with { Slice = 1 } } });
			Add(20, 60).Set(new UiCustom { Data = _painter });
			Add(20, 60).Set(new MaterialNode<DocExamples.CooldownMaterial> { Material = Assets<DocExamples.CooldownMaterial>().Add(new() { Left = 0.5f }) });
			var field = Add(20, 80).Set(new Text("Field")).Set(new TextFont { Size = 16 }).Set(new TextInput()).Set(new EditableText()).Set(new Interaction());
			_h.App.GetResource<InputFocus>().Entity = field.ID;
		}

		private Assets<T> Assets<T>() where T : notnull => _h.App.GetResource<Assets<T>>();

		private IEnumerable<Handle<T>> All<T>() where T : notnull
			=> Enumerable.Range(0, Assets<T>().Count).Select(i => new Handle<T>((uint)i, 1)).Where(handle => Assets<T>().TryGet(handle, out _)).ToArray();

		/// <summary>Another size for all that has one, and more of everything.</summary>
		public void ChangeEverything()
		{
			World.Get<Window>(_window).LogicalSize = new(400, 300);
			World.Get<Window>(_second).LogicalSize = new(150, 120);
			foreach (var handle in All<Image>())
			{
				var image = Assets<Image>().GetMut(handle);
				(image.Width, image.Height) = (image.Width * 2, image.Height * 2);
				if (image.Data is not null)
					image.Data = new byte[image.Data.Length * 4];
			}
			var ball = Mesh.Sphere(2, 10);
			ball.GenerateTangents();
			var bent = Mesh.Sphere(2, 10);
			(bent.Joints, bent.JointWeights) = (new VertexJoints[bent.Positions.Length], new Vector4[bent.Positions.Length]);
			var plastered = Mesh.Sphere(2, 10);
			plastered.Uvs1 = plastered.Uvs;
			// More targets than there is room for so far.
			var targets = Enumerable.Repeat(new MorphTarget { Positions = new Vector3[ball.Positions.Length] }, 20).ToArray();
			foreach (var handle in All<Mesh>())
			{
				ref var mesh = ref Assets<Mesh>().GetMut(handle);
				var shape = mesh.Uvs1 is not null ? plastered : mesh.Joints is null ? ball : bent;
				mesh = mesh.MorphTargets is null ? shape
					: new() { Positions = shape.Positions, Normals = shape.Normals, Tangents = shape.Tangents, Uvs = shape.Uvs, Indices = shape.Indices, Joints = shape.Joints, JointWeights = shape.JointWeights, MorphTargets = targets };
			}
			foreach (var handle in All<Shader>())
				Assets<Shader>().GetMut(handle).Source += "\n// changed";
			foreach (var handle in All<ColorMaterial>())
				Assets<ColorMaterial>().GetMut(handle).Color = Color.Blue;
			foreach (var handle in All<StandardMaterial>())
				Assets<StandardMaterial>().GetMut(handle).BaseColor = Color.Blue;
			foreach (var handle in All<DocExamples.StripeMaterial>())
				Assets<DocExamples.StripeMaterial>().GetMut(handle).Stripes = 9;
			foreach (var thing in _things.Where(World.Has<TextFont>).ToArray())
			{
				World.Get<TextFont>(thing).Size = 60;
				World.Get<Text>(thing).Value += string.Concat(Enumerable.Range('!', 90).Select(c => (char)c));
			}
			foreach (var thing in _things.Where(World.Has<Text2d>).ToArray())
			{
				World.Get<Text2d>(thing).FontSize = 80;
				World.Get<Text2d>(thing).Value += string.Concat(Enumerable.Range('!', 90).Select(c => (char)c));
			}
			foreach (var thing in _things.Where(World.Has<Text2dSpan>).ToArray())
				World.Get<Text2dSpan>(thing).FontSize = 90;
			foreach (var thing in _things.Where(World.Has<BackdropBlur>).ToArray())
			{
				World.Get<UiNode>(thing).Width = Val.Px(100);
				World.Get<BackdropBlur>(thing).Radius = 9;
			}
			foreach (var thing in _things.Where(World.Has<TilemapChunk>).ToArray())
			{
				// One tile, or more than a buffer has room for.
				if (thing % 2 == 0)
					World.Get<TilemapChunkTileData>(thing).Tiles[4] = new(2);
				else
					(World.Get<TilemapChunk>(thing).ChunkSize, World.Get<TilemapChunkTileData>(thing).Tiles) = (new(600, 500), new TileData[300_000]);
			}
			for (var i = 0; i < 100; i++)
				Sprites(new(0, 1), new(0, 1), new(0, 1), new(0, 1));
			for (var i = 0; i < 10; i++)
			{
				Bars();
				Faces();
			}
			Ranges();
			for (var i = 0; i < 100; i++)
				_things.Add(World.Entity().Set(Transform.FromXYZ(i % 10 - 5, i / 10 - 5, 1)).Set(new PointLight { Range = 2 }).ID);
			var edit = _h.App.GetResource<ActiveTextEdit>();
			(edit.State.SelectStart, edit.State.SelectEnd, edit.State.Cursor) = (1, 4, 4);
		}

		/// <summary>Every second thing, and every second asset but the image that the UI is drawn into.</summary>
		public void RemoveHalf()
		{
			static IEnumerable<T> Half<T>(IEnumerable<T> all) => all.Where((_, i) => i % 2 == 1).ToArray();
			foreach (var thing in Half(_things))
				World.Delete(thing);
			foreach (var handle in Half(All<Image>().Where(image => image != _page)))
				Assets<Image>().Remove(handle);
			foreach (var handle in Half(All<Mesh>()))
				Assets<Mesh>().Remove(handle);
			foreach (var handle in Half(All<ColorMaterial>()))
				Assets<ColorMaterial>().Remove(handle);
			foreach (var handle in Half(All<StandardMaterial>()))
				Assets<StandardMaterial>().Remove(handle);
			foreach (var handle in Half(All<Font>()))
				Assets<Font>().Remove(handle);
		}

		public void Frame()
		{
			_device.Calls.Clear();
			_device.Labels.Clear();
			if (World.Exists(_mask))
				World.Get<Transform>(_mask).Translation.X += 0.1f;
			_h.Frame();
			Assert.Empty(_h.Errors);
			Assert.Empty(_device.Mistakes);
			Assert.True(_device.Draws > 0);
			Assert.Equal(2, _device.Calls.Count(call => call == "Present"));
			Passes.UnionWith(_device.Labels);
		}

		public void Update() => _h.Frame();

		public byte[] Read() => _h.Render.ReadImage(_h.Target);

		public void Run()
		{
			Frame();
			Frame();
			ChangeEverything();
			Frame();
			RemoveHalf();
			Frame();
			Frame();
		}

		public void Dispose()
		{
			_painter.Release(_device);
			_h.Dispose();
		}
	}

	[Theory]
	[InlineData(UiTarget.Window)]
	[InlineData(UiTarget.Image)]
	[InlineData(UiTarget.ImageOfACamera)]
	[InlineData(UiTarget.Window, false)]
	[InlineData(UiTarget.Window, true, false)]
	[InlineData(UiTarget.Window, true, true, true)]
	[InlineData(UiTarget.Image, true, true, true)]
	[InlineData(UiTarget.Window, true, true, true, false)]
	public void SceneKeepsTheRules(UiTarget ui, bool hasDepthClamp = true, bool hasCubeArrays = true, bool asksGpuToCull = false, bool hasIndirect = true)
	{
		var device = new BlankDevice { HasDepthClamp = hasDepthClamp, HasCubeArrays = hasCubeArrays, HasIndirect = hasIndirect };
		var scene = new Scene(device, ui, hasPointShadows: hasCubeArrays, asksGpuToCull);
		scene.Run();
		Assert.Equal(asksGpuToCull && hasIndirect, scene.Passes.Remove("mesh culling"));
		Assert.Equal(asksGpuToCull && hasIndirect, scene.Passes.Remove("occlusion culling"));
		Assert.Equal(hasCubeArrays, device.Live.Contains("point shadow map"));
		// Nothing of it was left out without a word.
		Assert.Equal(hasIndirect, scene.Passes.Remove("auto exposure"));
		Assert.Equal(["atmosphere", "blit pass", "bloom pass", "camera pass", "clear pass", "decal images", "depth of field", "environment filter", "irradiance volumes", "mipmap", "motion blur", "prepass", "reflections", "scene depth", "shadow pass", "ssao", "ssao denoise", "ssao depth", "taa", "transparency", "ui", "ui backdrop", "ui painter", "volumetric fog"], scene.Passes.Order());
		foreach (var shader in (string[])["tinyecs::sprite", "tinyecs::tilemap_chunk", "tinyecs::text2d", "tinyecs::gizmos", "tinyecs::blit", "tinyecs::final_pass", "tinyecs::fxaa", "tinyecs::bloom", "tinyecs::mipmap", "tinyecs::ui_quad", "tinyecs::ui_backdrop", "tinyecs::frame_time_graph", "tinyecs::color_material", "tinyecs::wireframe2d", "tinyecs::wireframe", "tinyecs::standard_material",
			"tinyecs::mesh3d_vertex", "tinyecs::standard_material_prepass", "tinyecs::prepass", "tinyecs::prepass_sky", "tinyecs::skybox", "tinyecs::environment_filter", "tinyecs::motion_blur", "tinyecs::depth_of_field", "tinyecs::volumetric_fog", "tinyecs::atmosphere_tables", "tinyecs::ssao_depth", "tinyecs::ssao", "tinyecs::ssao_denoise", "tinyecs::screen_space_reflections", "tinyecs::scene_depth", "tinyecs::decal_images", "tinyecs::order_independent_transparency", "tinyecs::smaa", "tinyecs::contrast_adaptive_sharpening", "test::stripes"])
			Assert.Contains(device.Live, label => label.StartsWith("pipeline of") && label.EndsWith(shader));
		Assert.Contains("ui", device.Labels); // in the last frame too
		// Only where there is a near plane that is in the way.
		Assert.Equal(hasDepthClamp, device.Clamping.Count > 0);
	}

	// Written down before there was Hdr: who does not use it gets no more passes for it.
	[Theory]
	[BothWays]
	public void CameraWithoutHdrRecordsWhatItDid(bool isOnGpu)
	{
		var device = new BlankDevice();
		using var h = WholeScene.Create(device, hasEffects: false);
		h.CullsOnGpu(isOnGpu);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
		string[] sun = [.. Enumerable.Repeat("shadow pass", 4)], points = [.. Enumerable.Repeat("shadow pass", 7)];
		Assert.Equal(
		[
			.. points, .. sun, "camera pass", "clear pass", "blit pass", // into the image that a mesh shows
			.. sun, "camera pass", "clear pass", "blit pass",
			.. sun, "camera pass", "blit pass",
			"camera pass", "blit pass", "ui" /* that of a camera */, "ui", "ui painter",
		], device.PassesBut(isOnGpu));
	}

	[Fact]
	public void WithoutTextNothingOfIt()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		h.Spawn(Sprite.FromColor(Color.Red, new(10, 10)));
		h.Frame();
		h.Frame();
		string[] OfText() => [.. device.Live.Where(label => label.Contains("text2d") || label.Contains("glyph") || label == "text")];
		Assert.Equal(["text"], OfText()); // the layout
		Assert.Equal(2, device.Draws);

		h.Spawn(new Text2d("a") { Font = h.App.GetResource<Assets<Font>>().Add(FontTests.Roboto) });
		h.Frame();
		Assert.Equal(3, device.Draws);
		Assert.True(OfText().Length > 3);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void WithoutGizmosNothingOfThem()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		h.Spawn(Sprite.FromColor(Color.Red, new(10, 10)));
		var draws = false;
		h.App.AddSystem((Gizmos gizmos) =>
		{
			if (draws)
				gizmos.Line2d(default, Vector2.One, Color.Red);
		}).InStage(Stage.Update).Build();
		h.Frame();
		h.Frame();
		Assert.DoesNotContain(device.Live, label => label.Contains("gizmos"));
		Assert.Equal(2, device.Draws);
		draws = true;
		h.Frame();
		Assert.Equal(3, device.Draws);
		Assert.Contains("gizmos", device.Live);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays]
	public void WithoutJointsNothingOfThem(bool isOnGpu)
	{
		var device = new BlankDevice();
		using var h = WholeScene.Create(device, hasJoints: false);
		h.CullsOnGpu(isOnGpu);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Contains("OPAQUE", device.Defines);
		Assert.DoesNotContain(device.Live.Concat(device.Defines), name => name.Contains("joint", StringComparison.OrdinalIgnoreCase) || name.Contains("skin", StringComparison.OrdinalIgnoreCase)
			|| name.Contains("morph", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void RefusedHdrTextureLeavesTheRest()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, device: device);
		h.App.GetWorld().Entity(h.SpawnCamera(0, ClearColorConfig.Default)).Set<Hdr>();
		h.SpawnCamera(1, ClearColorConfig.None);
		var asked = 0;
		device.Refuses = label => label == "camera" && asked++ == 0; // that of the first camera
		for (var i = 0; i < 3; i++)
		{
			h.Frame();
			Assert.Equal(["blit pass", "camera pass", "clear pass"], device.Passes.Order());
		}
		Assert.Equal("camera", Assert.Single(h.Errors).Source);
		Assert.Equal(2, asked);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void HdrSwitchedWhilePlayingFreesTheOtherTexture()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var camera = h.App.GetWorld().Entity(h.Camera);
		foreach (var isHdr in new[] { false, true, false, true })
		{
			if (isHdr)
				camera.Set<Hdr>();
			else
				camera.Unset<Hdr>();
			h.Frame();
			Assert.Single(device.Live, label => label == "camera");
			Assert.Single(device.Live, label => label == "camera depth");
		}
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	private static RenderHarness ShadowScene(BlankDevice device)
	{
		var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		world.Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
		foreach (var light in new[] { 0, 1 })
			world.Entity().Set(Transform.FromXYZ(0, 0, 3 + light)).Set(new SpotLight { ShadowMapsEnabled = true });
		world.Entity().Set(new DirectionalLight { ShadowMapsEnabled = true });
		return h;
	}

	private sealed class Thrower : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => throw new InvalidOperationException("no luck");
	}

	[Theory]
	[BothWays]
	public void DrawerThatThrowsInAShadowPassLeavesNoPassOpen(bool isOnGpu)
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		h.CullsOnGpu(isOnGpu);
		h.Frame();
		string[] passes = ["clear pass", .. Enumerable.Repeat("shadow pass", 6), "camera pass", "blit pass"];
		Assert.Equal(passes.Order(), device.PassesBut(isOnGpu).Order());
		Assert.Equal(8, device.Draws); // the cube in six maps and in the picture, and that over the target
		var number = h.Render.App.GetResource<RenderPhases>().AddDrawer(new Thrower());
		h.Render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			for (var view = 1; view <= 6; view++)
				phases.Value[view].Opaque.Add(new() { Drawer = number });
		}).InStage(RenderSteps.Queue).Build();
		h.Frame();
		Assert.Equal((nameof(Thrower), "no luck"), (Assert.Single(h.Errors).Source, h.Errors[0].Error.Message));
		Assert.Equal(passes.Order(), device.PassesBut(isOnGpu).Order());
		Assert.Equal(8, device.Draws);
		Assert.Equal("Submit", device.Calls.Last(call => call is "Submit" or "Drop"));
		Assert.Empty(device.Mistakes);
	}

	// Whatever of it fails: nothing is drawn with what is not there, the message comes once, and all is well when it works again.
	[Theory]
	[InlineData("shadow maps", 2)] // the cube without shadows, and the picture over the target
	[InlineData("shadow map", 2)]
	[InlineData("lights", 7)] // the maps, but nothing that is lit
	[InlineData("views", 0)]
	public void ShadowsTheGpuRefuses(string label, int draws)
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		device.Refuses = asked => asked == label;
		for (var i = 0; i < 3; i++)
			h.Frame();
		device.Refuses = null;
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
		Assert.Equal(label == "lights" ? 6 : 0, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Equal(draws, device.Draws);

		h.App.GetResource<DirectionalLightShadowMap>().Size = 512;
		h.Frame();
		Assert.Equal(6, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	/// <summary>How often something was made, but for the bind group with which each frame gets over its target, while <paramref name="frames"/> frames ran.</summary>
	private static int Makes(BlankDevice device, RenderHarness h, int frames, Action<int>? before = null)
	{
		device.Calls.Clear();
		for (var i = 0; i < frames; i++)
		{
			before?.Invoke(i);
			h.Frame();
		}
		return device.Calls.Count(call => call.StartsWith("Make")) - frames;
	}

	// Else a game with too many lights would ask for hundreds of megabytes in every frame.
	[Theory]
	[InlineData("shadow maps")]
	[InlineData("shadow map")]
	[InlineData("shadow maps", "no shadow maps")]
	public void RefusedMapsAreNotAskedForAgain(params string[] labels)
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		List<string> asked = [];
		device.Refuses = label =>
		{
			if (!labels.Contains(label))
				return false;
			asked.Add(label);
			return true;
		};
		h.Frame();
		Assert.Equal(labels, asked);
		Assert.Equal(0, Makes(device, h, 100));
		// But for the 1x1 one, without which nothing lit is drawn: that every 60 frames.
		Assert.Equal([.. labels, .. labels[1..]], asked);

		// Also not by a light that blinks. Without it the maps are fewer, and those are there.
		device.Refuses = label => label == labels[0] && h.Render.App.GetResource<ShadowMaps>().Views.Count == 6;
		void Blink(int frame)
		{
			foreach (var (_, sun) in h.App.GetWorld().Query<Data<DirectionalLight>>())
				sun.Ref.ShadowMapsEnabled = frame % 2 == 1;
		}
		Makes(device, h, 2, Blink);
		Assert.Equal(2, device.Live.Count(label => label == "shadow map"));
		Assert.Equal(0, Makes(device, h, 100, Blink));
		// Nor for more of them.
		asked.Clear();
		device.Refuses = label =>
		{
			asked.Add(label);
			return false;
		};
		h.App.GetWorld().Entity().Set(new Transform()).Set(new SpotLight { ShadowMapsEnabled = true });
		h.Frame();
		Assert.DoesNotContain("shadow maps", asked);
		Assert.Equal(labels.Length, h.Errors.Count);
		Assert.Empty(device.Mistakes);
	}

	// Although one of them was needed for a while after the others.
	[Fact]
	public void MapsAreGivenBack60FramesAfterTheLastLight()
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		var world = h.App.GetWorld();
		void Spots(int casting)
		{
			foreach (var (_, spot) in world.Query<Data<SpotLight>>())
				spot.Ref.ShadowMapsEnabled = casting-- > 0;
		}
		h.Frame();
		foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
			sun.Ref.ShadowMapsEnabled = false;
		Spots(1);
		Makes(device, h, 30);
		Spots(0);
		Makes(device, h, 59);
		Assert.Contains("shadow map", device.Live);
		h.Frame();
		Assert.DoesNotContain("shadow map", device.Live);
		Assert.Equal(1, h.Render.App.GetResource<ShadowMaps>().Flat.Size);
		Assert.Equal(0, Makes(device, h, 180));
	}

	/// <summary>With one point light, and nothing else that casts shadows.</summary>
	private static (RenderHarness H, EntityView Light) PointShadowScene(BlankDevice device)
	{
		var h = ShadowScene(device);
		var world = h.App.GetWorld();
		foreach (var (_, spot) in world.Query<Data<SpotLight>>())
			spot.Ref.ShadowMapsEnabled = false;
		foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
			sun.Ref.ShadowMapsEnabled = false;
		return (h, world.Entity().Set(Transform.FromXYZ(0, 0, 3)).Set(new PointLight { ShadowMapsEnabled = true }));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RefusalIsForgottenOnceNothingCastsFor60Frames(bool isPoint)
	{
		var device = new BlankDevice();
		var h = isPoint ? PointShadowScene(device).H : ShadowScene(device);
		var world = h.App.GetWorld();
		var maps = isPoint ? "point shadow maps" : "shadow maps";
		void Switch(bool on)
		{
			foreach (var (_, spot) in world.Query<Data<SpotLight>>())
				spot.Ref.ShadowMapsEnabled = on && !isPoint;
			foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
				sun.Ref.ShadowMapsEnabled = on && !isPoint;
			foreach (var (_, point) in world.Query<Data<PointLight>>())
				point.Ref.ShadowMapsEnabled = on;
		}
		var asked = 0;
		var isRefused = true;
		device.Refuses = label =>
		{
			asked += label == maps ? 1 : 0;
			return label == maps && isRefused;
		};
		// A light that blinks, and is off for 59 frames each time, does not ask again.
		for (var i = 0; i < 300; i++)
		{
			Switch(i % 60 == 0);
			h.Frame();
		}
		Assert.Equal(1, asked);
		Switch(false);
		h.Frame();
		Assert.Equal(1, asked);
		isRefused = false;
		Switch(true);
		h.Frame();
		Assert.Equal(3, asked); // the texture and its view
		Assert.Equal(6, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
		h.Dispose();
		Assert.Empty(device.Live);
	}

	[Theory]
	[InlineData("no shadow maps")]
	[InlineData("no point shadow maps")]
	public void TextureWithoutShadowsIsAskedForAgain(string label)
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		foreach (var (_, spot) in h.App.GetWorld().Query<Data<SpotLight>>())
			spot.Ref.ShadowMapsEnabled = false;
		foreach (var (_, sun) in h.App.GetWorld().Query<Data<DirectionalLight>>())
			sun.Ref.ShadowMapsEnabled = false;
		var asked = 0;
		device.Refuses = name => name == label && ++asked > 0;
		for (var i = 0; i < 60; i++)
			h.Frame();
		Assert.Equal((1, 1), (asked, device.Draws)); // the picture over the target, but not the cube in it
		h.Frame();
		Assert.Equal(2, asked);
		device.Refuses = null;
		for (var i = 0; i < 59; i++)
			h.Frame();
		Assert.Equal(1, device.Draws);
		h.Frame();
		Assert.Equal(2, device.Draws);
		Assert.Equal(0, Makes(device, h, 120));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	// The two kinds of maps have nothing to do with each other.
	[Theory]
	[InlineData("point shadow maps")]
	[InlineData("point shadow map")]
	public void RefusedPointMapsLeaveTheOthers(string label)
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 3)).Set(new PointLight { ShadowMapsEnabled = true });
		device.Refuses = asked => asked == label;
		h.Frame();
		Assert.Equal(6, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Equal(0, Makes(device, h, 10));
		Assert.Single(h.Errors);
		device.Refuses = asked => asked == "shadow maps";
		h.App.GetResource<PointLightShadowMap>().Size = 512;
		h.App.GetResource<DirectionalLightShadowMap>().Size = 512;
		h.Frame();
		Assert.Equal(6, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Equal(6, device.Live.Count(live => live == "point shadow map"));
		Assert.Equal(0, device.Live.Count(live => live == "shadow map"));
		Assert.Equal(2, h.Errors.Count);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void WithoutCubeArraysPointLightsShineWithoutShadows()
	{
		var device = new BlankDevice { HasCubeArrays = false };
		var (h, light) = PointShadowScene(device);
		h.Frame();
		h.Frame();
		Assert.Equal(("lights", "This GPU has no cube array textures: point lights cast no shadows."), (Assert.Single(h.Errors).Source, h.Errors[0].Error.Message));
		Assert.DoesNotContain("shadow pass", device.Passes);
		Assert.Equal(2, device.Draws);
		light.Get<PointLight>().ShadowMapsEnabled = false;
		h.Frame();
		light.Get<PointLight>().ShadowMapsEnabled = true;
		var count = device.Errors.Count;
		h.Frame();
		h.Frame();
		Assert.Equal(count, device.Errors.Count);
		Assert.Single(h.Errors);
		// Such a GPU would refuse a shader that has them.
		var shaders = Enumerable.Range(0, h.Shaders.Count).Select(i => h.Shaders.GetMut(new((uint)i, 1)));
		Assert.DoesNotContain(shaders, shader => shader.Source.Contains("texture_depth_cube_array"));
		Assert.Empty(device.Mistakes);
		h.Dispose();
		Assert.Empty(device.Live);
	}

	[Fact]
	public void MapsThatAreNotNeededAreGivenBack()
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		var world = h.App.GetWorld();
		void Sun(bool casts)
		{
			foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
				sun.Ref.ShadowMapsEnabled = casts;
		}
		void Spots(params bool[] casts)
		{
			var i = 0;
			foreach (var (_, spot) in world.Query<Data<SpotLight>>())
				spot.Ref.ShadowMapsEnabled = casts[i++];
		}
		int Layers() => device.Live.Count(label => label == "shadow map");
		h.Frame();
		Assert.Equal(6, Layers());
		// They come and go: 59 frames without the sun are not enough.
		Assert.Equal(0, Makes(device, h, 180, i => Sun(i % 60 == 0)));
		Assert.Equal(6, Layers());

		// The most that was needed meanwhile stays.
		Sun(true);
		h.Frame();
		Sun(false);
		Makes(device, h, 60, i => Spots(true, i % 7 == 4));
		Assert.Equal(2, Layers());
		Assert.Equal(1, device.Passes.Count(pass => pass == "shadow pass"));
		Assert.Equal(0, Makes(device, h, 180, i => Spots(true, i % 60 == 0)));

		Spots(true, false);
		Makes(device, h, 60);
		Assert.Equal(1, Layers());
		Spots(false, false);
		// Neither a size that cannot be, nor one that comes while nothing casts, makes maps.
		h.App.GetResource<DirectionalLightShadowMap>().Size = 100_000;
		Makes(device, h, 60);
		Assert.Equal(0, Layers());
		Assert.Equal(1, h.Render.App.GetResource<ShadowMaps>().Flat.Size);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void SceneWithoutShadowsHasNoMaps()
	{
		var device = new BlankDevice();
		using var h = ShadowScene(device);
		var world = h.App.GetWorld();
		foreach (var (light, spot) in world.Query<Data<SpotLight>>())
			spot.Ref.ShadowMapsEnabled = false;
		foreach (var (light, sun) in world.Query<Data<DirectionalLight>>())
			sun.Ref.ShadowMapsEnabled = false;
		h.Frame();
		Assert.DoesNotContain("shadow pass", device.Passes);
		Assert.Equal(1, h.Render.App.GetResource<ShadowMaps>().Flat.Size);
		Assert.DoesNotContain("shadow map", device.Live);
	}

	[Theory]
	[InlineData(UiTarget.Window, false)]
	[InlineData(UiTarget.Image, false)]
	[InlineData(UiTarget.Window, true)]
	public void EverythingIsReleased(UiTarget ui, bool isOnGpu)
	{
		var device = new BlankDevice();
		var scene = new Scene(device, ui, asksGpuToCull: isOnGpu);
		scene.Run();
		Assert.NotEmpty(device.Live);
		scene.Dispose();
		Assert.Empty(device.Live);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void LostDeviceIsReportedOnce()
	{
		var device = new BlankDevice();
		var scene = new Scene(device, UiTarget.Window);
		scene.Frame();
		device.Errors.Lost = "gone";
		device.Calls.Clear();
		for (var i = 0; i < 3; i++)
			scene.Update();
		Assert.Equal(("GPU", "gone"), (Assert.Single(scene.Errors).Source, scene.Errors[0].Error.Message));
		Assert.Equal(["StartFrame", "Drop"], device.Calls); // where a lost device says so

		device.Calls.Clear();
		Assert.Equal("The GPU did not give the pixels of the image.", Assert.Throws<InvalidOperationException>(scene.Read).Message);
		Assert.Empty(device.Calls);

		scene.Dispose();
		device.Dispose();
		Assert.Empty(device.Live);
		Assert.Single(scene.Errors);
		Assert.All(device.Calls, call => Assert.Contains(call, (string[])["Free", "FreeWindow", "Close"]));
	}
}
