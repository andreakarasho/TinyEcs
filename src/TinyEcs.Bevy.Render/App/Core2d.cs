using System.Numerics;
using System.Runtime.InteropServices;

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

internal static class Core2d
{
	/// <summary>The last step of a camera, 3D ones included: its picture goes over its output.</summary>
	public static readonly SystemSet Composited = new("camera:composited");

	public static void Build(App render)
	{
		render.ConfigureSets(Core2dSets.MainPass, Core2dSets.PostProcess).Chain();
		render.ConfigureSets(FinishSets.Ui, FinishSets.Present).Chain();
		render.AddSystem((Res<ExtractedViews> views, Res<FinalPass> final) => final.Value.Prepare(views.Value.Views)).InStage(RenderSteps.Prepare).Build();
		AddPasses(render, RenderSteps.Core2d, Core2dSets.MainPass, Core2dSets.PostProcess);
	}

	/// <summary>What the schedules of 2D and 3D cameras share: the main pass, and <see cref="Composited"/> as the last step.</summary>
	public static void AddPasses(App render, Stage schedule, SystemSet mainPass, SystemSet postProcess)
	{
		render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<ViewUniforms> uniforms, Res<RenderPhases> phases,
				Res<CameraTextures> textures, Res<PassState> state, Res<RenderDevice> device)
				=> MainPass(current.Value.Index, views.Value, uniforms.Value, phases.Value, textures.Value, state.Value, device.Value))
			.InStage(schedule).InSet(mainPass).Build();

		render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<Outputs> outputs, Res<BloomRender> bloom, Res<AutoExposureRender> metering, Res<FinalPass> final)
				=> Composite(current.Value.Index, views.Value.Views[current.Value.Index], textures.Value, bloom.Value.GlowOf(current.Value.Index), metering.Value.ExposureOf(current.Value.Index), outputs.Value, final.Value))
			.InStage(schedule).InSet(Composited).After(mainPass).After(postProcess).Build();
	}

	private static void MainPass(int index, ExtractedViews views, ViewUniforms uniforms, RenderPhases phases, CameraTextures textures, PassState state, RenderDevice device)
	{
		ref readonly var view = ref CollectionsMarshal.AsSpan(views.Views)[index];
		var texture = textures.Get(view);
		if (!texture.IsUsable)
			return;

		var steps = Math.Min(view.TransmissionSteps, phases[index].Transmissive.Count);
		TextureId behind = default;
		if (steps > 0 && !texture.TryGetBehind(out behind, out _))
			steps = 0;
		for (var step = 0; step <= steps; step++)
		{
			if (step > 0)
				device.CopyTexture(texture.Texture, 0, 0, behind, texture.Width, texture.Height);
			var isLast = step == steps;
			var pass = device.BeginPass("camera pass", new(texture.Samples > 1 ? texture.Multisampled : texture.View, step == 0 ? LoadOp.Clear : LoadOp.Load, views.ClearOf(view),
				texture.Samples > 1 ? texture.View : default, texture.Depth, KeepDepth: view.HasPrepass || !isLast, LoadDepth: texture.HasDepth || step > 0, KeepSamples: !isLast));
			state.Begin(pass);
			uniforms.Bind(state, index);
			var renderPass = new RenderPass(state, texture.Format, texture.Samples);
			phases.Draw(ref renderPass, index, step, steps, device.Errors);
			pass.End();
		}
		texture.HasDepth = false;
	}

	private static void Composite(int index, in ExtractedView view, CameraTextures textures, in Glow glow, TextureViewId exposure, Outputs outputs, FinalPass final)
	{
		var texture = textures.Get(view);
		if (texture.IsUsable && outputs.TryGet(view.Target, out var output))
			final.Draw(index, view, texture, glow, exposure, output.Srgb, TextureFormat.Rgba8UnormSrgb, view.Viewport);
	}
}

/// <summary>Resource of the render app: draws a texture over a part of another, pixel for pixel.</summary>
internal sealed class Blitter : IDisposable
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
	private readonly int _layout;
	private BindGroupLayoutId _group;

	/// <summary>Its vertex shader covers the target, for other passes over a whole picture.</summary>
	public Handle<Shader> Shader { get; }

	public Blitter(RenderDevice device, PipelineCache pipelines, Handle<Shader> shader)
	{
		(_device, _pipelines, Shader) = (device, pipelines, shader);
		_group = device.CreateLayout("blit", [new(0, BindingKind.Texture, ShaderStages.Fragment)]);
		_layout = pipelines.AddLayout([_group]);
	}

	/// <summary>Records a pass that draws all of <paramref name="source"/> into the viewport, which has its size.</summary>
	/// <param name="blend">One for a pass without depth.</param>
	public void Draw(TextureViewId source, TextureViewId target, TextureFormat format, BlendMode blend, LoadOp load, in Viewport viewport)
	{
		if (!TryBind(source, format, blend, out var pipeline, out var group))
			return;
		Draw(pipeline, group, target, load, viewport);
		_device.Release(group);
	}

	/// <summary>All of <see cref="Draw(TextureViewId, TextureViewId, TextureFormat, BlendMode, LoadOp, in Viewport)"/> that the GPU may refuse. The caller releases the group.</summary>
	public bool TryBind(TextureViewId source, TextureFormat format, BlendMode blend, out PipelineId pipeline, out BindGroupId group)
	{
		group = default;
		if (!_pipelines.TryGet(new(Shader, Shader, 0, _layout, format, 1, blend), out pipeline))
			return false;

		// Made each time: it costs little, and nothing has to notice that a texture was replaced.
		group = _device.CreateBindGroup("blit", _group, [new(0, source)]);
		return group.IsNotNull;
	}

	public void Draw(PipelineId pipeline, BindGroupId group, TextureViewId target, LoadOp load, in Viewport viewport)
	{
		var pass = _device.BeginPass("blit pass", new(target, load));
		pass.SetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height);
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
	}

	public void Dispose()
	{
		_device.Release(_group);
		_group = default;
	}
}
