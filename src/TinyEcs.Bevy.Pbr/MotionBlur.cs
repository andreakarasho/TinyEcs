using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Component of a <see cref="Camera3d"/>: smears what moves across the picture, as a film does. With a number that is not finite, or 0 or less, it does nothing.</summary>
public struct MotionBlur
{
	/// <summary>For how much of the time between two pictures the shutter is open: 0.5, as a film has it. 1 smears a thing over all of its way.</summary>
	public float ShutterAngle;
	/// <summary>Places that are read on each side of a pixel: 1. More make a long smear smoother. Of more than 64 only so many are read.</summary>
	public int Samples;

	/// <summary>The values of Bevy.</summary>
	public MotionBlur() => (ShutterAngle, Samples) = (0.5f, 1);

	internal readonly bool IsOn => ShutterAngle is > 0 and < float.PositiveInfinity && Samples > 0;
}

/// <summary>Resource of the render app: draws the picture of each camera with a <see cref="MotionBlur"/> once more, smeared.</summary>
internal sealed class MotionBlurRender : IDisposable
{
	/// <summary>Its vertex shader is that of the <see cref="Blitter"/>. The formula is that of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string ShaderSource = """
		#import tinyecs::bloom_light
		struct MotionBlur {
			shutter_angle: f32,
			samples: i32,
			// From 0 to 63: for the noise.
			frame: f32,
		}
		@group(0) @binding(0) var picture: texture_2d<f32>;
		// Clamps to the edge.
		@group(0) @binding(1) var bilinear: sampler;
		#ifdef MULTISAMPLED
		@group(0) @binding(2) var motions: texture_multisampled_2d<f32>;
		@group(0) @binding(3) var depths: texture_depth_multisampled_2d;
		#else
		@group(0) @binding(2) var motions: texture_2d<f32>;
		@group(0) @binding(3) var depths: texture_depth_2d;
		#endif
		@group(0) @binding(4) var<uniform> blur: MotionBlur;

		// Another for each pixel and frame, so that few samples look like grain and not like copies.
		fn noise_at(pixel: vec2f) -> f32 {
			let place = pixel + 5.588238 * blur.frame;
			return fract(52.9829189 * fract(dot(place, vec2f(0.06711056, 0.00583715))));
		}

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let size = vec2f(textureDimensions(picture));
			let pixel = vec2i(uv * size);
			let color = textureLoad(picture, pixel, 0);
			// The 0 is the level here, and the first sample where there are several.
			let motion = textureLoad(motions, pixel, 0).xy;
			// By their bits, as compilers take all to be numbers.
			let is_number = all((bitcast<vec2u>(motion) & vec2u(0x7fffffffu)) < vec2u(0x7f800000u));
			if (!is_number || length(motion * size) < 1) {
				return color;
			}

			let depth = textureLoad(depths, pixel, 0);
			let noise = noise_at(vec2f(pixel));
			// Half of the way before the pixel, and half behind it.
			let way = 0.5 * blur.shutter_angle * motion;
			var sum = vec4f(0);
			var count = 0.0;
			for (var i = -blur.samples; i < blur.samples; i++) {
				let step = way * ((f32(i) + noise) / f32(blur.samples));
				let place = vec2f(pixel) + 0.5 + step * size;
				if (any(place < vec2f(0)) || any(place >= size)) {
					continue;
				}
				let there = vec2i(place);
				let depth_there = textureLoad(depths, there, 0);
				// Something in front of the pixel, or the same thing, counts only if its half of the way, in this direction, is as long as the step. Multiplied out, as either may be 0.
				if (depth_there > 0 && depth_there >= depth && abs(dot(step, textureLoad(motions, there, 0).xy)) < 2 * dot(step, step)) {
					continue;
				}
				// With the alpha: a thing that fades lets through what is below the camera.
				sum += color_at(picture, bilinear, place / size);
				count += 1;
			}
			if (count == 0) {
				return color;
			}
			return sum / count;
		}
		""";

	// 128 reads for a pixel are more than anyone sees, and a number without a limit would stop the driver.
	private const int MostSamples = 64;

	// MotionBlur in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public float ShutterAngle;
		public int Samples;
		public float Frame;
	}

	private const int UniformSize = 16;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly SamplerId _bilinear;
	private readonly PipelineKey _single, _multisampled;
	private readonly GpuBuffer<Uniform> _uniforms = new("motion blur uniforms", BufferUsage.Uniform);
	private BindGroupLayoutId _layout, _layoutMultisampled;

	private MotionBlurRender(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_bilinear = render.App.GetResource<ToneTable>().Sampler;
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has the effect.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		_layout = MakeLayout(BindingKind.Texture, BindingKind.DepthTexture);
		_layoutMultisampled = MakeLayout(BindingKind.MultisampledTexture, BindingKind.MultisampledDepthTexture);
		_single = new(render.App.GetResource<Blitter>().Shader, shader, 0, _pipelines.AddLayout([_layout]), TextureFormat.None, 1, BlendMode.Replace);
		_multisampled = _single with { Defines = _pipelines.AddDefines("MULTISAMPLED"), VertexLayout = _pipelines.AddLayout([_layoutMultisampled]) };
	}

	private BindGroupLayoutId MakeLayout(BindingKind motions, BindingKind depths) => _device.CreateLayout("motion blur", [
		new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment), new(2, motions, ShaderStages.Fragment), new(3, depths, ShaderStages.Fragment),
		new(4, BindingKind.Uniform, ShaderStages.Fragment, UniformSize)]);

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.Own(new MotionBlurRender(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::motion_blur", Source = ShaderSource })));
		render.App.AddSystem((Res<MotionBlurRender> blur, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> blur.Value.Prepare(views.Value.Views, prepasses.Value, textures.Value))
			.InStage(RenderSteps.Prepare).Build();
		render.App.AddSystem((Res<MotionBlurRender> blur, Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> blur.Value.Draw(current.Value.Index, views.Value.Views, prepasses.Value, textures.Value))
			.InStage(RenderSteps.Core3d).InSet(EffectSets.MotionBlur).Build();
	}

	private void Prepare(List<ExtractedView> views, Prepasses prepasses, CameraTextures textures)
	{
		_uniforms.Clear();
		if (!prepasses.IsWanted)
			return;
		for (var i = 0; i < views.Count; i++)
		{
			ref readonly var prepass = ref prepasses[i];
			// One for each view, so that its place is that of the view.
			if (prepass.MotionBlur is not { } blur)
			{
				_uniforms.Add(default);
				continue;
			}
			_uniforms.Add(new() { ShutterAngle = blur.ShutterAngle, Samples = Math.Min(blur.Samples, MostSamples), Frame = prepass.Record.Frame % 64 });
			textures.Get(views[i]).TryGetOther(out _);
		}
		_uniforms.Upload(_device);
	}

	private unsafe void Draw(int index, List<ExtractedView> views, Prepasses prepasses, CameraTextures textures)
	{
		ref readonly var prepass = ref prepasses[index];
		if (prepass.MotionBlur is null || _uniforms.Buffer.IsNull)
			return;
		var picture = textures.Get(views[index]);
		var isMultisampled = prepass.Samples > 1;
		if (!picture.TryGetOther(out var other) || !_pipelines.TryGet((isMultisampled ? _multisampled : _single) with { Format = prepass.Format }, out var pipeline))
			return;
		// Made each time, as the picture is another one each time.
		var group = _device.CreateBindGroup("motion blur", isMultisampled ? _layoutMultisampled : _layout,
			[new(0, picture.View), new(1, _bilinear), new(2, prepass.Motion), new(3, prepass.Depth), new(4, _uniforms.Buffer, (ulong)(index * sizeof(Uniform)), UniformSize)]);
		if (group.IsNull)
			return;
		var pass = _device.BeginPass("motion blur", new(other, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		_device.Release(group);
		picture.Swap();
	}

	public void Dispose()
	{
		_uniforms.Dispose();
		_device.Release(_layout);
		_device.Release(_layoutMultisampled);
		(_layout, _layoutMultisampled) = (default, default);
	}
}
