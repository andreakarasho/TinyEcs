using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What a point out of focus becomes with a <see cref="DepthOfField"/>.</summary>
public enum DepthOfFieldMode : byte
{
	/// <summary>A soft spot: the faster one.</summary>
	Gaussian,
	/// <summary>A hexagon with sharp edges, as the blades of a lens make it.</summary>
	Bokeh,
}

/// <summary>
/// Component of a <see cref="Camera3d"/> with a perspective: blurs what is nearer or farther away than <see cref="FocalDistance"/>, as a lens does. With a number that is not finite, or 0
/// or less, it does nothing; only <see cref="MaxDepth"/> may be infinite.
/// </summary>
public struct DepthOfField
{
	/// <summary>How the blur looks: <see cref="DepthOfFieldMode.Gaussian"/>.</summary>
	public DepthOfFieldMode Mode;
	/// <summary>How far away what is sharp is, in metres: 10.</summary>
	public float FocalDistance;
	/// <summary>Height of the film, in metres: 0.01866. With the field of view of the camera it says how long the lens is.</summary>
	public float SensorHeight;
	/// <summary>How far the lens is closed: 1. Less blurs more.</summary>
	public float ApertureFStops;
	/// <summary>The widest blur, in pixels: 64. A wider one takes longer, and more than 256 count as 256.</summary>
	public float MaxCircleOfConfusionDiameter;
	/// <summary>What is farther away, in metres, is blurred as if it were here: infinite. It keeps a sky from being blurred as much as it would be.</summary>
	public float MaxDepth;

	/// <summary>The values of Bevy.</summary>
	public DepthOfField() => (FocalDistance, SensorHeight, ApertureFStops, MaxCircleOfConfusionDiameter, MaxDepth) = (10, 0.01866f, 1, 64, float.PositiveInfinity);

	internal readonly bool IsOn => FocalDistance is > 0 and < float.PositiveInfinity && SensorHeight is > 0 and < float.PositiveInfinity
		&& ApertureFStops is > 0 and < float.PositiveInfinity && MaxCircleOfConfusionDiameter is > 0 and < float.PositiveInfinity && MaxDepth > 0;
}

/// <summary>The formulas of Bevy's depth of field, with one over the distance: 0 for a sky, where Bevy divides infinity by infinity.</summary>
internal static class DepthOfFieldMath
{
	// 258 reads for a pixel in each pass: a number without a limit would stop the driver.
	private const float MostPixels = 256;

	/// <summary>The widest blur, in pixels.</summary>
	public static float Largest(in DepthOfField lens) => MathF.Min(lens.MaxCircleOfConfusionDiameter, MostPixels);

	/// <summary>How many pixels wider a point is for each one over a metre that it is away from the focus. 0 when the lens is longer than what it would focus on, or the numbers make no sense.</summary>
	/// <param name="lens">The component.</param>
	/// <param name="focalLength">In metres.</param>
	/// <param name="height">Of the picture.</param>
	public static float Slope(in DepthOfField lens, float focalLength, int height)
	{
		var scale = focalLength * focalLength / (lens.SensorHeight * lens.ApertureFStops);
		var slope = scale * lens.FocalDistance / (lens.FocalDistance - focalLength) * height;
		return slope is > 0 and < float.PositiveInfinity ? slope : 0;
	}

	/// <summary>How many pixels wide a point becomes. The shader has the same formula.</summary>
	/// <param name="lens">The component.</param>
	/// <param name="focalLength">In metres.</param>
	/// <param name="inverseDistance">One over the metres that it is away.</param>
	/// <param name="height">Of the picture.</param>
	public static float Diameter(in DepthOfField lens, float focalLength, float inverseDistance, int height)
	{
		var slope = Slope(lens, focalLength, height);
		return slope > 0 ? MathF.Min(MathF.Abs(MathF.Max(inverseDistance, 1 / lens.MaxDepth) - 1 / lens.FocalDistance) * slope, Largest(lens)) : 0;
	}
}

/// <summary>Resource of the render app: draws the picture of each camera with a <see cref="DepthOfField"/> twice more, blurred along other directions each time.</summary>
internal sealed class DepthOfFieldRender : IDisposable
{
	/// <summary>Its vertex shader is that of the <see cref="Blitter"/>. The filters are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
	public const string ShaderSource = """
		#import tinyecs::bloom_light
		// Distances are as the depth buffer has them: the near plane's divided by them.
		struct DepthOfField {
			focus: f32,
			// That of the largest distance.
			least: f32,
			// Pixels for each step away from the focus.
			slope: f32,
			largest: f32,
		}
		@group(0) @binding(0) var picture: texture_2d<f32>;
		// Clamps to the edge.
		@group(0) @binding(1) var bilinear: sampler;
		#ifdef MULTISAMPLED
		@group(0) @binding(2) var depths: texture_depth_multisampled_2d;
		#else
		@group(0) @binding(2) var depths: texture_depth_2d;
		#endif
		@group(0) @binding(3) var<uniform> lens: DepthOfField;
		// The other picture of the first pass, in the second one of a hexagon.
		@group(0) @binding(4) var mixed: texture_2d<f32>;

		// Of the pixel that is drawn, not of what is read: so what is sharp bleeds into the blur beside it.
		fn diameter_at(pixel: vec2i) -> f32 {
			// The first sample where there are several.
			let depth = max(textureLoad(depths, pixel, 0), lens.least);
			return min(abs(depth - lens.focus) * lens.slope, lens.largest);
		}

		#ifdef BOKEH
		// Three directions with the same angle between them: down, and up to each side. Each two make a rhombus with a corner at the pixel, and the three of them a hexagon around it.
		const down = vec2f(0, 1);
		const up_right = vec2f(0.8660254, -0.5);
		const up_left = vec2f(-0.8660254, -0.5);

		fn mean_along(source: texture_2d<f32>, pixel: vec2i, diameter: f32, direction: vec2f) -> vec4f {
			if (diameter < 1) {
				return textureLoad(source, pixel, 0);
			}
			let size = vec2f(textureDimensions(source));
			let steps = i32(round(diameter / 2));
			var sum = vec4f(0);
			for (var i = 0; i <= steps; i++) {
				sum += color_at(source, bilinear, (vec2f(pixel) + 0.5 + direction * f32(i)) / size);
			}
			return sum / f32(steps + 1);
		}

		#ifdef SECOND
		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let pixel = vec2i(uv * vec2f(textureDimensions(picture)));
			let diameter = diameter_at(pixel);
			// As in Bevy: the rhombus of down and up_right gets half of the light, and each of the other two a quarter.
			return mix(mean_along(picture, pixel, diameter, up_right), mean_along(mixed, pixel, diameter, up_left), 0.5);
		}
		#else
		struct Output { @location(0) first: vec4f, @location(1) mixed: vec4f }

		@fragment fn fragment(@location(0) uv: vec2f) -> Output {
			let pixel = vec2i(uv * vec2f(textureDimensions(picture)));
			let diameter = diameter_at(pixel);
			let first = mean_along(picture, pixel, diameter, down);
			return Output(first, mix(first, mean_along(picture, pixel, diameter, up_right), 0.5));
		}
		#endif
		#else
		#ifdef SECOND
		const direction = vec2f(0, 1);
		#else
		const direction = vec2f(1, 0);
		#endif

		@fragment fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
			let size = vec2f(textureDimensions(picture));
			let pixel = vec2i(uv * size);
			let diameter = diameter_at(pixel);
			if (diameter < 1) {
				return textureLoad(picture, pixel, 0);
			}
			let sigma = diameter / 4;
			let steps = i32(ceil(sigma * 1.5));
			let place = vec2f(pixel) + 0.5;
			var sum = color_at(picture, bilinear, place / size);
			var weights = 1.0;
			// Two pixels with each read, between them.
			for (var i = 1; i <= steps; i += 2) {
				let near = exp(-0.5 * f32(i * i) / (sigma * sigma));
				let far = exp(-0.5 * f32((i + 1) * (i + 1)) / (sigma * sigma));
				let weight = near + far;
				let step = direction * (f32(i) + far / weight);
				sum += (color_at(picture, bilinear, (place + step) / size) + color_at(picture, bilinear, (place - step) / size)) * weight;
				weights += 2 * weight;
			}
			return sum / weights;
		}
		#endif
		""";

	// DepthOfField in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Uniform
	{
		public float Focus, Least, Slope, Largest;
	}

	private const int UniformSize = 16;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly SamplerId _bilinear;
	// By their defines: the first pass and the second, of Gaussian and Bokeh, with one sample and with several.
	private readonly PipelineKey[] _keys = new PipelineKey[8];
	private readonly GpuBuffer<Uniform> _uniforms = new("depth of field uniforms", BufferUsage.Uniform);
	private BindGroupLayoutId _layout, _layoutMultisampled;

	private DepthOfFieldRender(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_bilinear = render.App.GetResource<ToneTable>().Sampler;
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has the effect.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		_layout = MakeLayout(BindingKind.DepthTexture);
		_layoutMultisampled = MakeLayout(BindingKind.MultisampledDepthTexture);
		var (vertex, one, several) = (render.App.GetResource<Blitter>().Shader, _pipelines.AddLayout([_layout]), _pipelines.AddLayout([_layoutMultisampled]));
		for (var i = 0; i < _keys.Length; i++)
		{
			var defines = new[] { "SECOND", "BOKEH", "MULTISAMPLED" }.Where((_, bit) => (i >> bit & 1) > 0);
			_keys[i] = new(vertex, shader, _pipelines.AddDefines([.. defines]), (i & 4) > 0 ? several : one, TextureFormat.None, 1, BlendMode.Replace);
		}
	}

	private BindGroupLayoutId MakeLayout(BindingKind depths) => _device.CreateLayout("depth of field", [
		new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment), new(2, depths, ShaderStages.Fragment), new(3, BindingKind.Uniform, ShaderStages.Fragment, UniformSize),
		new(4, BindingKind.Texture, ShaderStages.Fragment)]);

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.Own(new DepthOfFieldRender(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::depth_of_field", Source = ShaderSource })));
		render.App.AddSystem((Res<DepthOfFieldRender> depthOfField, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> depthOfField.Value.Prepare(views.Value.Views, prepasses.Value, textures.Value))
			.InStage(RenderSteps.Prepare).Build();
		render.App.AddSystem((Res<DepthOfFieldRender> depthOfField, Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> depthOfField.Value.Draw(current.Value.Index, views.Value.Views, prepasses.Value, textures.Value))
			.InStage(RenderSteps.Core3d).InSet(EffectSets.DepthOfField).Build();
	}

	private void Prepare(List<ExtractedView> views, Prepasses prepasses, CameraTextures textures)
	{
		_uniforms.Clear();
		if (!prepasses.IsWanted)
			return;
		for (var i = 0; i < views.Count; i++)
		{
			var uniform = prepasses[i].DepthOfField is { } lens ? UniformOf(lens, views[i]) : default;
			// One for each view, so that its place is that of the view.
			_uniforms.Add(uniform);
			if (uniform.Slope == 0)
				continue;
			var picture = textures.Get(views[i]);
			picture.TryGetOther(out _);
			if (prepasses[i].DepthOfField is { Mode: DepthOfFieldMode.Bokeh })
				picture.TryGetThird(out _);
		}
		_uniforms.Upload(_device);
	}

	private static Uniform UniformOf(in DepthOfField lens, in ExtractedView view)
	{
		var near = view.ClipFromView.M43;
		// M22 is one over the tangent of half the field of view.
		var slope = DepthOfFieldMath.Slope(lens, 0.5f * lens.SensorHeight * view.ClipFromView.M22, view.Viewport.Height) / near;
		return slope is > 0 and < float.PositiveInfinity
			? new() { Focus = near / lens.FocalDistance, Least = near / lens.MaxDepth, Slope = slope, Largest = DepthOfFieldMath.Largest(lens) } : default;
	}

	private unsafe void Draw(int index, List<ExtractedView> views, Prepasses prepasses, CameraTextures textures)
	{
		ref readonly var prepass = ref prepasses[index];
		if (prepass.DepthOfField is not { } lens || _uniforms.Buffer.IsNull || UniformOf(lens, views[index]).Slope == 0)
			return;
		var picture = textures.Get(views[index]);
		var (isBokeh, isMultisampled) = (lens.Mode == DepthOfFieldMode.Bokeh, prepass.Samples > 1);
		var third = default(TextureViewId);
		if (!picture.TryGetOther(out var other) || isBokeh && !picture.TryGetThird(out third))
			return;
		var key = (isBokeh ? 2 : 0) + (isMultisampled ? 4 : 0);
		if (!_pipelines.TryGet(_keys[key] with { Format = prepass.Format, Second = isBokeh ? prepass.Format : TextureFormat.None }, out var first)
			|| !_pipelines.TryGet(_keys[key + 1] with { Format = prepass.Format }, out var second))
			return;
		// Made each time, as the picture is another one each time. Both before the first pass: one alone would be half of the effect.
		var layout = isMultisampled ? _layoutMultisampled : _layout;
		var ofPicture = Bind(layout, picture.View, picture.View, prepass.Depth, index);
		var ofOther = ofPicture.IsNull ? default : Bind(layout, other, isBokeh ? third : other, prepass.Depth, index);
		if (ofOther.IsNotNull)
		{
			Pass(new(other, LoadOp.Clear, Second: third), first, ofPicture);
			// Back into the picture, so there is nothing to swap.
			Pass(new(picture.View, LoadOp.Clear), second, ofOther);
		}
		_device.Release(ofPicture);
		_device.Release(ofOther);
	}

	private unsafe BindGroupId Bind(BindGroupLayoutId layout, TextureViewId source, TextureViewId mixed, TextureViewId depth, int index) => _device.CreateBindGroup("depth of field", layout,
		[new(0, source), new(1, _bilinear), new(2, depth), new(3, _uniforms.Buffer, (ulong)(index * sizeof(Uniform)), UniformSize), new(4, mixed)]);

	private void Pass(in PassDescriptor target, PipelineId pipeline, BindGroupId group)
	{
		var pass = _device.BeginPass("depth of field", target);
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
	}

	public void Dispose()
	{
		_uniforms.Dispose();
		_device.Release(_layout);
		_device.Release(_layoutMultisampled);
		(_layout, _layoutMultisampled) = (default, default);
	}
}
