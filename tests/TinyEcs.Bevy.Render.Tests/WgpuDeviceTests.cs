using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.UI;
using WebGPU;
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
	[InlineData("ui glyphs view")]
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
		var isText = label == "ui glyphs view";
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

		h.Render.App.AddSystem((Res<Outputs> outputs, Res<RenderFrame> frame) =>
		{
			Assert.True(outputs.Value.TryGet(new() { Image = h.Target }, out var output));
			var pass = frame.Value.BeginPass(output.Unorm, WGPULoadOp.Load, default, label: "kept");
			unsafe
			{
				wgpuRenderPassEncoderSetPipeline(pass, WgpuDevice.Native(pipeline));
				wgpuRenderPassEncoderSetBindGroup(pass, 0, WgpuDevice.Native(group), 0, null);
			}
			wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
			wgpuRenderPassEncoderEnd(pass);
			wgpuRenderPassEncoderRelease(pass);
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

	private static (string Source, string Message)[] ErrorsOf(Action action)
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
