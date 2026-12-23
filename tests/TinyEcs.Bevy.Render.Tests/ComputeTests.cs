using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Compute shaders on the shared device: what they write, and what later dispatches and passes read of it.</summary>
public sealed class ComputeTests : IDisposable
{
	private const TextureFormat Float = TextureFormat.R32Float, Uint = TextureFormat.R32Uint;

	/// <summary>Writes x + 10 * y.</summary>
	private const string Pattern = """
		@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			textureStore(written, id.xy, vec4f(f32(id.x + 10 * id.y)));
		}
		""";

	/// <summary>Writes twice what it reads.</summary>
	private const string Doubles = """
		@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
		@group(0) @binding(1) var read: texture_2d<f32>;
		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			textureStore(written, id.xy, textureLoad(read, id.xy, 0) * 2);
		}
		""";

	private const string Triangle = """
		@vertex fn vertex(@builtin(vertex_index) i: u32, @builtin(instance_index) step: u32) -> @builtin(position) vec4f {
			return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, 0.5 - f32(step) * 0.1, 1);
		}
		""";

	private readonly List<Action> _releases = [];

	private static RenderDevice Device => RenderHarness.Device;

	public void Dispose() => _releases.ForEach(release => release());

	private static BindingLayout Written(uint slot = 0, TextureFormat format = Float) => new(slot, BindingKind.StorageTexture, ShaderStages.Compute, Format: format);

	private static BindingLayout Read(BindingKind kind, ShaderStages stages = ShaderStages.Compute) => new(1, kind, stages);

	private TextureId Texture(int width, int height, TextureFormat format = Float, int levels = 1)
	{
		var texture = Device.CreateTexture("test", new(width, height, format, TextureUsage.Storage | TextureUsage.Sampled | TextureUsage.CopySource, levels));
		_releases.Add(() => Device.Release(texture));
		return texture;
	}

	private TextureViewId View(TextureId texture, TextureFormat format = Float, int? level = null)
	{
		var view = Device.CreateView("test", texture, new(format, level));
		_releases.Add(() => Device.Release(view));
		return view;
	}

	private BindGroupLayoutId Layout(params BindingLayout[] bindings)
	{
		var layout = Device.CreateLayout("test", bindings);
		_releases.Add(() => Device.Release(layout));
		return layout;
	}

	private BindGroupId Group(BindGroupLayoutId layout, params Binding[] bindings)
	{
		var group = Device.CreateBindGroup("test", layout, bindings);
		_releases.Add(() => Device.Release(group));
		return group;
	}

	private ComputePipelineId Pipeline(string source, BindGroupLayoutId layout)
	{
		ComputePipelineId pipeline = default;
		Assert.Empty(WgpuDeviceTests.ErrorsOf(() => pipeline = Device.CreateComputePipeline("test", new(new("test", null, source, []), [layout]))));
		_releases.Add(() => Device.Release(pipeline));
		return pipeline;
	}

	private PipelineId Drawing(string fragment, TextureFormat format, BlendMode blend, params BindGroupLayoutId[] groups)
	{
		ShaderStage shader = new("test", null, Triangle + fragment, []);
		var pipeline = Device.CreatePipeline("test", new(shader, shader, groups, [], format, 1, blend, CullMode.None, false, 0));
		_releases.Add(() => Device.Release(pipeline));
		return pipeline;
	}

	private (TextureId Texture, TextureViewId View) Target(int width, int height)
	{
		var texture = Device.CreateTexture("test", new(width, height, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
		_releases.Add(() => Device.Release(texture));
		return (texture, View(texture, TextureFormat.Rgba8Unorm));
	}

	private static void Dispatch(ComputeEncoder pass, ComputePipelineId pipeline, BindGroupId group, int x = 1, int y = 1)
	{
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Dispatch(x, y);
	}

	/// <summary>A frame in which nothing is wrong.</summary>
	private static void Frame(Action record) => Assert.Empty(WgpuDeviceTests.ErrorsOf(() =>
	{
		Device.BeginFrame();
		record();
		Assert.True(Device.SubmitFrame());
	}));

	/// <summary>The first level of a texture with four bytes for each pixel.</summary>
	private static T[] Pixels<T>(TextureId texture, int width, int height) where T : struct => MemoryMarshal.Cast<byte, T>(Device.ReadTexture(texture, width, height)!).ToArray();

	private static T[] Expect<T>(int width, int height, Func<int, int, T> pixel) => [.. Enumerable.Range(0, width * height).Select(i => pixel(i % width, i / width))];

	[GpuFact]
	public void WritesAPattern()
	{
		Assert.True(Device.CanCompute);
		var (written, reads) = (Layout(Written()), Layout(Read(BindingKind.UnfilteredTexture, ShaderStages.Fragment)));
		var view = View(Texture(9, 5));
		var (picture, target) = Target(9, 5);
		var pattern = Pipeline(Pattern, written);
		var (writes, read) = (Group(written, new Binding(0, view)), Group(reads, new Binding(1, view)));
		var shows = Drawing("""
			@group(0) @binding(1) var shown: texture_2d<f32>;
			@fragment fn fragment(@builtin(position) at: vec4f) -> @location(0) vec4f { return vec4f(textureLoad(shown, vec2u(at.xy), 0).r / 255, 0, 0, 1); }
			""", TextureFormat.Rgba8Unorm, BlendMode.Replace, reads);
		Frame(() =>
		{
			var pass = Device.BeginComputePass("writes");
			Dispatch(pass, pattern, writes, 2);
			pass.End();
			var draws = Device.BeginPass("shows", new(target, LoadOp.Clear));
			draws.SetPipeline(shows);
			draws.SetBindGroup(0, read);
			draws.Draw(3);
			draws.End();
		});
		Assert.Equal(Expect(9, 5, (x, y) => 0xFF000000u | (uint)(x + 10 * y)), Pixels<uint>(picture, 9, 5));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void OneAfterTheOther(bool inTwoPasses)
	{
		var (one, two) = (Layout(Written()), Layout(Written(), Read(BindingKind.UnfilteredTexture)));
		var (first, last) = (View(Texture(9, 5)), Texture(9, 5));
		var (pattern, doubles) = (Pipeline(Pattern, one), Pipeline(Doubles, two));
		var (writes, reads) = (Group(one, new Binding(0, first)), Group(two, new(0, View(last)), new(1, first)));
		Frame(() =>
		{
			var pass = Device.BeginComputePass("first");
			Dispatch(pass, pattern, writes, 2);
			if (inTwoPasses)
			{
				pass.End();
				pass = Device.BeginComputePass("second");
			}
			Dispatch(pass, doubles, reads, 2);
			pass.End();
		});
		Assert.Equal(Expect(9, 5, (x, y) => 2f * (x + 10 * y)), Pixels<float>(last, 9, 5));
	}

	[GpuFact]
	public void FourLevelsAtOnce()
	{
		const int Width = 16, Height = 8;
		var layout = Layout([.. Enumerable.Range(0, 4).Select(level => Written((uint)level))]);
		var levels = Texture(Width, Height, levels: 4);
		var writes = Pipeline("""
			@group(0) @binding(0) var level0: texture_storage_2d<r32float, write>;
			@group(0) @binding(1) var level1: texture_storage_2d<r32float, write>;
			@group(0) @binding(2) var level2: texture_storage_2d<r32float, write>;
			@group(0) @binding(3) var level3: texture_storage_2d<r32float, write>;
			@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
				let value = f32(id.x + 100 * id.y);
				textureStore(level0, id.xy, vec4f(value));
				if (all(id.xy < textureDimensions(level1))) { textureStore(level1, id.xy, vec4f(value + 1000)); }
				if (all(id.xy < textureDimensions(level2))) { textureStore(level2, id.xy, vec4f(value + 2000)); }
				if (all(id.xy < textureDimensions(level3))) { textureStore(level3, id.xy, vec4f(value + 3000)); }
			}
			""", layout);
		// The levels below each other, and -1 beside them.
		var reads = Layout(Written(), Read(BindingKind.UnfilteredTexture));
		var shown = Texture(Width, Height * 4);
		var shows = Pipeline("""
			@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
			@group(0) @binding(1) var levels: texture_2d<f32>;
			@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
				let at = vec2u(id.x, id.y % 8);
				let isIn = all(at < textureDimensions(levels, id.y / 8));
				textureStore(written, id.xy, select(vec4f(-1), textureLoad(levels, at, id.y / 8), isIn));
			}
			""", reads);
		var written = Group(layout, [.. Enumerable.Range(0, 4).Select(level => new Binding((uint)level, View(levels, level: level)))]);
		var read = Group(reads, new(0, View(shown)), new(1, View(levels)));
		Frame(() =>
		{
			var pass = Device.BeginComputePass("levels");
			Dispatch(pass, writes, written, 2);
			Dispatch(pass, shows, read, 2, 4);
			pass.End();
		});
		Assert.Equal(Expect(Width, Height * 4, (x, y) =>
		{
			var (level, row) = (y / Height, y % Height);
			return x < Width >> level && row < Height >> level ? x + 100f * row + 1000 * level : -1;
		}), Pixels<float>(shown, Width, Height * 4));
	}

	[GpuFact]
	public void Integers()
	{
		var (one, two) = (Layout(Written(format: Uint)), Layout(Written(format: Uint), Read(BindingKind.UintTexture)));
		var (first, last) = (View(Texture(2, 1, Uint), Uint), Texture(2, 1, Uint));
		var writes = Pipeline("""
			@group(0) @binding(0) var written: texture_storage_2d<r32uint, write>;
			@compute @workgroup_size(2) fn compute(@builtin(global_invocation_id) id: vec3u) { textureStore(written, id.xy, vec4u(0xDEADBEEF + id.x)); }
			""", one);
		var copies = Pipeline("""
			@group(0) @binding(0) var written: texture_storage_2d<r32uint, write>;
			@group(0) @binding(1) var read: texture_2d<u32>;
			@compute @workgroup_size(2) fn compute(@builtin(global_invocation_id) id: vec3u) { textureStore(written, id.xy, textureLoad(read, id.xy, 0)); }
			""", two);
		var (written, read) = (Group(one, new Binding(0, first)), Group(two, new(0, View(last, Uint)), new(1, first)));
		Frame(() =>
		{
			var pass = Device.BeginComputePass("integers");
			Dispatch(pass, writes, written);
			Dispatch(pass, copies, read);
			pass.End();
		});
		Assert.Equal([0xDEADBEEF, 0xDEADBEF0], Pixels<uint>(last, 2, 1));
	}

	// As ambient occlusion does: between the pass that keeps the depth, and one that goes on with it.
	[GpuFact]
	public void ReadsDepth()
	{
		var texture = Device.CreateTexture("test", new(4, 1, TextureFormat.Depth32Float, TextureUsage.Target | TextureUsage.Sampled));
		_releases.Add(() => Device.Release(texture));
		var depth = View(texture, TextureFormat.Depth32Float);
		var (picture, target) = Target(4, 1);
		var layout = Layout(Written(), Read(BindingKind.DepthTexture));
		var copy = Texture(4, 1);
		var copies = Pipeline("""
			@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
			@group(0) @binding(1) var depth: texture_depth_2d;
			@compute @workgroup_size(4) fn compute(@builtin(global_invocation_id) id: vec3u) { textureStore(written, id.xy, vec4f(textureLoad(depth, id.xy, 0))); }
			""", layout);
		var group = Group(layout, new(0, View(copy)), new(1, depth));
		var white = Drawing("@fragment fn fragment() -> @location(0) vec4f { return vec4f(1); }", TextureFormat.Rgba8Unorm, BlendMode.Opaque);
		void Draw(in PassDescriptor described, int width, int step)
		{
			var pass = Device.BeginPass("draws", described);
			pass.SetPipeline(white);
			pass.SetScissor(0, 0, width, 1);
			pass.Draw(3, 1, step);
			pass.End();
		}
		Frame(() =>
		{
			Draw(new(target, LoadOp.Clear, Depth: depth, KeepDepth: true), 2, 0);
			var pass = Device.BeginComputePass("copies");
			Dispatch(pass, copies, group);
			pass.End();
			Draw(new(target, LoadOp.Clear, Depth: depth, LoadDepth: true), 4, 1); // farther than what is in the left half
		});
		Assert.Equal([0.5f, 0.5f, 0, 0], Pixels<float>(copy, 4, 1));
		Assert.Equal([0, 0, uint.MaxValue, uint.MaxValue], Pixels<uint>(picture, 4, 1));
	}

	[GpuFact]
	public void OffsetsOfUniforms()
	{
		var layout = Layout(Written(), new BindingLayout(1, BindingKind.Uniform, ShaderStages.Compute, 16, HasOffset: true));
		var uniforms = Device.CreateBuffer("test", BufferUsage.Uniform, 512);
		_releases.Add(() => Device.Release(uniforms));
		Device.WriteBuffer(uniforms, 0, MemoryMarshal.AsBytes<Vector4>([new(0, 3, 0, 0)]));
		Device.WriteBuffer(uniforms, 256, MemoryMarshal.AsBytes<Vector4>([new(1, 7, 0, 0)]));
		var written = Texture(2, 1);
		var pipeline = Pipeline("""
			@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
			@group(0) @binding(1) var<uniform> value: vec4f;
			@compute @workgroup_size(1) fn compute() { textureStore(written, vec2u(u32(value.x), 0), vec4f(value.y)); }
			""", layout);
		var group = Group(layout, new(0, View(written)), new(1, uniforms, 0, 16));
		Frame(() =>
		{
			var pass = Device.BeginComputePass("offsets");
			pass.SetPipeline(pipeline);
			foreach (var offset in new[] { 0u, 256u })
			{
				pass.SetBindGroup(0, group, offset);
				pass.Dispatch(1, 1);
			}
			pass.End();
		});
		Assert.Equal([3, 7], Pixels<float>(written, 2, 1));
	}

	private static string WritesOne(int x, string value) => $$"""
		@group(0) @binding(0) var written: texture_storage_2d<r32float, write>;
		@compute @workgroup_size(1) fn compute() { textureStore(written, vec2u({{x}}, 0), vec4f({{value}})); }
		""";

	/// <summary>An app in whose frames each of the shaders is dispatched, with a pipeline of the cache, if it has one.</summary>
	private (RenderHarness Harness, ComputeKey[] Keys) Dispatching(TextureId written, params Shader[] shaders)
	{
		var h = new RenderHarness();
		_releases.Add(h.Dispose);
		var layout = Layout(Written());
		var number = h.Render.App.GetResource<PipelineCache>().AddLayout([layout]);
		var group = Group(layout, new Binding(0, View(written)));
		ComputeKey[] keys = [.. shaders.Select(shader => new ComputeKey(h.Shaders.Add(shader), 0, number))];
		h.Render.App.AddSystem((Res<PipelineCache> pipelines) =>
		{
			var pass = Device.BeginComputePass("test");
			foreach (var key in keys)
			{
				if (pipelines.Value.TryGet(key, out var pipeline))
					Dispatch(pass, pipeline, group);
			}
			pass.End();
		}).InStage(RenderSteps.Finish).InSet(FinishSets.Ui).Build();
		return (h, keys);
	}

	[GpuFact]
	public void WrongShader()
	{
		var written = Texture(2, 1);
		var (h, keys) = Dispatching(written, new Shader { ImportName = "test::wrong", Source = WritesOne(0, "nothing") }, new Shader { Source = WritesOne(1, "7") });
		h.Frame();
		h.Frame();
		var (source, error) = Assert.Single(h.Errors);
		Assert.Equal("shader test::wrong", source);
		Assert.Contains("nothing", error.Message);
		Assert.Equal([0, 7], Pixels<float>(written, 2, 1));

		h.Shaders.GetMut(keys[0].Shader).Source = WritesOne(0, "5");
		h.Frame();
		Assert.Single(h.Errors);
		Assert.Equal([5, 7], Pixels<float>(written, 2, 1));
	}

	// By itself, by what it imports, and when it is removed.
	[GpuFact]
	public void PipelineFollowsItsShader()
	{
		var written = Texture(1, 1);
		var (h, keys) = Dispatching(written, new Shader { Source = "#import test::value\n" + WritesOne(0, "value()") });
		var pipelines = h.Render.App.GetResource<PipelineCache>();
		var value = h.Shaders.Add(new() { ImportName = "test::value", Source = "fn value() -> f32 { return 3; }" });
		float Next()
		{
			h.Frame();
			Assert.Empty(h.Errors);
			return Pixels<float>(written, 1, 1)[0];
		}
		Assert.Equal(3, Next());
		var count = pipelines.Count;
		h.Shaders.GetMut(value).Source = "fn value() -> f32 { return 4; }";
		Assert.Equal(4, Next());
		h.Shaders.GetMut(keys[0].Shader).Source = WritesOne(0, "5");
		Assert.Equal(5, Next());
		Assert.Equal(count, pipelines.Count);
		h.Shaders.Remove(keys[0].Shader);
		Next();
		Assert.False(pipelines.TryGet(keys[0], out _));
	}

	[GpuFact]
	public void WrongDispatch()
	{
		wgpuDeviceGetLimits(RenderHarness.Device.Device, out WGPULimits limits);
		var most = limits.maxComputeWorkgroupsPerDimension;
		Assert.True(most < int.MaxValue); // with more the wrong one below would run

		var layout = Layout(Written());
		var written = Texture(1, 1);
		var group = Group(layout, new Binding(0, View(written)));
		var (three, five) = (Pipeline(WritesOne(0, "3"), layout), Pipeline(WritesOne(0, "5"), layout));
		void Three(int x, int y)
		{
			var pass = Device.BeginComputePass("three");
			Dispatch(pass, three, group, x, y);
			pass.End();
		}
		Frame(() =>
		{
			Three(0, 1);
			Three(1, 0);
		});
		Assert.Equal(0, Pixels<float>(written, 1, 1)[0]);

		var (source, _) = Assert.Single(WgpuDeviceTests.ErrorsOf(() =>
		{
			Device.BeginFrame();
			Three((int)most + 1, 1);
			var pass = Device.BeginComputePass("five");
			Dispatch(pass, five, group);
			pass.End();
			Assert.False(Device.SubmitFrame());
		}));
		Assert.Equal("three", source);
		Assert.Equal(0, Pixels<float>(written, 1, 1)[0]);

		Frame(() => Three(1, 1));
		Assert.Equal(3, Pixels<float>(written, 1, 1)[0]);
	}

	public static TheoryData<string?, Action<ComputeEncoder>> MistakesInAPass => new()
	{
		{ "it was given a pipeline that is none", pass => pass.SetPipeline(default) },
		{ "it was given a bind group that is none", pass => pass.SetBindGroup(0, default) },
		{ "it was given a dispatch with a negative number", pass => pass.Dispatch(1, -1) },
		{ "it was used after it ended", pass => pass.End() },
		{ "it was used after it ended", pass => { pass.End(); pass.Dispatch(1, 1); } },
		{ null, pass => pass.Dispatch(1, 1) }, // without a pipeline: wgpu says it in its own words
	};

	[GpuTheory]
	[MemberData(nameof(MistakesInAPass))]
	public void MistakeInAPassIsReportedOnce(string? message, Action<ComputeEncoder> mistake)
	{
		var (source, found) = Assert.Single(WgpuDeviceTests.ErrorsOf(() =>
		{
			Device.BeginFrame();
			var pass = Device.BeginComputePass("lacking");
			mistake(pass);
			mistake(pass);
			pass.End();
			Assert.False(Device.SubmitFrame());
		}));
		Assert.Equal("lacking", source);
		if (message is not null)
			Assert.Equal(message, found);
		Frame(() => Device.BeginComputePass("good").End());
	}

	[GpuFact]
	public void WarmDispatchesAllocateNothing()
	{
		var layout = Layout(Written());
		var group = Group(layout, new Binding(0, View(Texture(9, 5))));
		var pattern = Pipeline(Pattern, layout);
		void Run(int frames)
		{
			for (var i = 0; i < frames; i++)
			{
				Device.BeginFrame();
				foreach (var label in (ReadOnlySpan<string>)["first", "second", "second"])
				{
					var pass = Device.BeginComputePass(label);
					Dispatch(pass, pattern, group, 2);
					Dispatch(pass, pattern, group, 2);
					pass.End();
				}
				Assert.True(Device.SubmitFrame());
			}
		}
		Run(10);
		var before = GC.GetAllocatedBytesForCurrentThread();
		Run(50);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
