using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>The sets of <see cref="RenderSteps.Core2d"/>, in this order. After them the camera's texture goes over its output.</summary>
public static class Core2dSets
{
	/// <summary>Draws the phases of the view.</summary>
	public static readonly SystemSet MainPass = new("core2d:main-pass");
	/// <summary>For what changes the picture of one camera.</summary>
	public static readonly SystemSet PostProcess = new("core2d:post-process");
}

/// <summary>The sets of <see cref="RenderSteps.Finish"/>, in this order.</summary>
public static class FinishSets
{
	/// <summary>For what is painted over all cameras of an output.</summary>
	public static readonly SystemSet Ui = new("finish:ui");
	/// <summary>Sends the frame to the GPU and shows it in the window.</summary>
	public static readonly SystemSet Present = new("finish:present");
}

internal static unsafe class Core2d
{
	/// <summary>The last step of a camera, 3D ones included: its picture goes over its output.</summary>
	public static readonly SystemSet Composited = new("camera:composited");

	public static void Build(App render)
	{
		render.ConfigureSets(Core2dSets.MainPass, Core2dSets.PostProcess).Chain();
		render.ConfigureSets(FinishSets.Ui, FinishSets.Present).Chain();
		AddPasses(render, RenderSteps.Core2d, Core2dSets.MainPass, Core2dSets.PostProcess);
	}

	/// <summary>What the schedules of 2D and 3D cameras share: the main pass, and <see cref="Composited"/> as the last step.</summary>
	public static void AddPasses(App render, Stage schedule, SystemSet mainPass, SystemSet postProcess)
	{
		render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<ViewUniforms> uniforms, Res<RenderPhases> phases,
				Res<CameraTextures> textures, Res<RenderFrame> frame, Res<RenderDevice> device)
				=> MainPass(current.Value.Index, views.Value, uniforms.Value, phases.Value, textures.Value, frame.Value, device.Value))
			.InStage(schedule).InSet(mainPass).Build();

		render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<Outputs> outputs, Res<Blitter> blitter, Res<RenderFrame> frame)
				=> Composite(views.Value.Views[current.Value.Index], textures.Value, outputs.Value, blitter.Value, frame.Value))
			.InStage(schedule).InSet(Composited).After(mainPass).After(postProcess).Build();
	}

	private static void MainPass(int index, ExtractedViews views, ViewUniforms uniforms, RenderPhases phases, CameraTextures textures, RenderFrame frame, RenderDevice device)
	{
		ref readonly var view = ref CollectionsMarshal.AsSpan(views.Views)[index];
		var texture = textures.Get(view);
		if (!texture.IsUsable)
			return;

		var pass = frame.BeginPass(texture.Samples > 1 ? texture.Multisampled : texture.View, WGPULoadOp.Clear, views.ClearOf(view),
			texture.Samples > 1 ? texture.View : default, texture.Depth, "camera pass");
		frame.Pass.Begin(pass);
		uniforms.Bind(frame.Pass, index);
		var renderPass = new RenderPass(frame.Pass, CameraTexture.Format, texture.Samples);
		phases.Draw(ref renderPass, index, device.Errors);
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
	}

	private static void Composite(in ExtractedView view, CameraTextures textures, Outputs outputs, Blitter blitter, RenderFrame frame)
	{
		var texture = textures.Get(view);
		if (texture.IsUsable && outputs.TryGet(view.Target, out var output))
			blitter.Draw(frame, texture.View, output.Srgb, CameraTexture.Format, PipelineCache.Blend, WGPULoadOp.Load, view.Viewport);
	}
}

/// <summary>Resource of the render app: draws a texture over a part of another, pixel for pixel.</summary>
internal sealed unsafe class Blitter : IDisposable
{
	public const string ShaderSource = """
		struct Varyings { @builtin(position) position: vec4f, @location(0) uv: vec2f }
		// One triangle, twice as wide and high as the viewport.
		@vertex fn vertex(@builtin(vertex_index) i: u32) -> Varyings {
			let uv = vec2f(f32((i << 1u) & 2u), f32(i & 2u));
			return Varyings(vec4f(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0), uv);
		}
		@group(0) @binding(0) var source: texture_2d<f32>;
		@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
			return textureLoad(source, vec2i(in.uv * vec2f(textureDimensions(source))), 0);
		}
		""";

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly Handle<Shader> _shader;
	private readonly int _layout;
	private WGPUBindGroupLayout _group;

	public Blitter(RenderDevice device, PipelineCache pipelines, Handle<Shader> shader)
	{
		(_device, _pipelines, _shader) = (device, pipelines, shader);
		_group = device.CreateLayout("blit",
		[
			new()
			{
				binding = 0,
				visibility = WGPUShaderStage.Fragment,
				texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D },
			},
		]);
		_layout = pipelines.AddLayout([_group]);
	}

	/// <summary>Records a pass that draws all of <paramref name="source"/> into the viewport, which has its size.</summary>
	/// <param name="blend">A constant of <see cref="PipelineCache"/> for a pass without depth.</param>
	public void Draw(RenderFrame frame, WGPUTextureView source, WGPUTextureView target, WGPUTextureFormat format, int blend, WGPULoadOp load, in Viewport viewport)
	{
		if (!TryBind(source, format, blend, out var pipeline, out var group))
			return;
		Draw(frame, pipeline, group, target, load, viewport);
		wgpuBindGroupRelease(group);
	}

	/// <summary>All of <see cref="Draw(RenderFrame, WGPUTextureView, WGPUTextureView, WGPUTextureFormat, int, WGPULoadOp, in Viewport)"/> that the GPU may refuse. The caller releases the group.</summary>
	public bool TryBind(WGPUTextureView source, WGPUTextureFormat format, int blend, out WGPURenderPipeline pipeline, out WGPUBindGroup group)
	{
		group = default;
		if (!_pipelines.TryGet(new(_shader, _shader, 0, _layout, format, 1, blend), out pipeline))
			return false;

		// Made each time: it costs little, and nothing has to notice that a texture was replaced.
		group = _device.CreateBindGroup("blit", _group, [new() { binding = 0, textureView = source }]);
		return group.IsNotNull;
	}

	public static void Draw(RenderFrame frame, WGPURenderPipeline pipeline, WGPUBindGroup group, WGPUTextureView target, WGPULoadOp load, in Viewport viewport)
	{
		var pass = frame.BeginPass(target, load, default, label: "blit pass");
		wgpuRenderPassEncoderSetViewport(pass, viewport.X, viewport.Y, viewport.Width, viewport.Height, 0, 1);
		wgpuRenderPassEncoderSetPipeline(pass, pipeline);
		wgpuRenderPassEncoderSetBindGroup(pass, 0, group, 0, null);
		wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
	}

	public void Dispose()
	{
		if (_group.IsNotNull)
			wgpuBindGroupLayoutRelease(_group);
		_group = default;
	}
}
