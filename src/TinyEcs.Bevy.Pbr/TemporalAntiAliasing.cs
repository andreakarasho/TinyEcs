using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: smooths edges, and what is fine and would flicker, by mixing each picture with those before it. It needs <see cref="Msaa.Off"/>, and is left
/// out otherwise, which is reported.
/// </summary>
public struct TemporalAntiAliasing
{
	/// <summary>Forgets the pictures before this one, and is false again after that. Set it when the camera jumps to another place, as at a cut. True.</summary>
	public bool Reset;

	/// <summary>One that begins anew.</summary>
	public TemporalAntiAliasing() => Reset = true;
}

/// <summary>
/// Resource of the render app: mixes the picture of each camera with a <see cref="TemporalAntiAliasing"/> with those before it. <see cref="Prepasses"/> settles which have it, and keeps the
/// histories.
/// </summary>
internal sealed class TemporalRender : IDisposable
{
	/// <summary>Of <see cref="CameraRecord.History"/>: light with <see cref="Hdr"/> and without, and in the alpha how sure it is of it.</summary>
	public const TextureFormat HistoryFormat = TextureFormat.Rgba16Float;

	/// <summary>
	/// Its vertex shader is that of the <see cref="Blitter"/>. The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org), which has the clipping of the history from Playdead's (MIT,
	/// github.com/playdeadgames/temporal).
	/// </summary>
	public const string ShaderSource = """
		#import tinyecs::color_at
		@group(0) @binding(0) var picture: texture_2d<f32>;
		// Light as in the picture; its alpha is how sure it is of it.
		@group(0) @binding(1) var history: texture_2d<f32>;
		// Clamps to the edge.
		@group(0) @binding(2) var bilinear: sampler;
		@group(0) @binding(3) var motions: texture_2d<f32>;
		@group(0) @binding(4) var depths: texture_depth_2d;

		// (own) Two rounds of the jitter. Bevy has 0.015, with which what changes without moving, as a shadow that goes by, stays at edges for seconds.
		const least_share = 1.0 / 16;
		const most_share = 0.1;

		fn largest(v: vec3f) -> f32 {
			return max(v.x, max(v.y, v.z));
		}

		// So that a single bright pixel does not outweigh all others: from 0 to 1.
		fn compressed(color: vec4f) -> vec3f {
		#ifdef HDR
			return color.rgb / (largest(color.rgb) + 1);
		#else
			return color.rgb;
		#endif
		}

		fn restored(color: vec3f) -> vec3f {
		#ifdef HDR
			return min(color / max(1 - largest(color), 1 / (tinyecs_most_light + 1)), vec3f(tinyecs_most_light));
		#else
			return color;
		#endif
		}

		fn to_ycocg(c: vec3f) -> vec3f {
			return vec3f(dot(c, vec3f(0.25, 0.5, 0.25)), dot(c, vec3f(0.5, 0, -0.5)), dot(c, vec3f(-0.25, 0.5, -0.25)));
		}

		fn from_ycocg(c: vec3f) -> vec3f {
			return saturate(vec3f(c.x + c.y - c.z, c.x + c.z, c.x - c.y - c.z));
		}

		// Of the pixel, or of what is nearest to the camera around it: so the edge of a thing moves with it.
		fn motion_at(pixel: vec2i, last: vec2i) -> vec2f {
			var corners = array(vec2i(-2, -2), vec2i(2, -2), vec2i(-2, 2), vec2i(2, 2));
			var place = pixel;
			var nearest = textureLoad(depths, pixel, 0);
			for (var i = 0; i < 4; i++) {
				let there = clamp(pixel + corners[i], vec2i(0), last);
				let depth = textureLoad(depths, there, 0);
				if (depth > nearest) {
					nearest = depth;
					place = there;
				}
			}
			return textureLoad(motions, place, 0).xy;
		}

		// Between the pixels by the curve of Catmull and Rom, without the four corners: a linear filter would blur it a little more in each frame.
		fn history_at(place: vec2f, size: vec2f) -> vec3f {
			let middle = floor(place - 0.5) + 0.5;
			let f = place - middle;
			let w0 = f * (-0.5 + f * (1 - 0.5 * f));
			let w1 = 1 + f * f * (-2.5 + 1.5 * f);
			let w2 = f * (0.5 + f * (2 - 1.5 * f));
			let w3 = f * f * (-0.5 + 0.5 * f);
			let w12 = w1 + w2;
			let before = (middle - 1) / size;
			let between = (middle + w2 / w12) / size;
			let after = (middle + 2) / size;
			let sum = vec4f(compressed(textureSampleLevel(history, bilinear, vec2f(between.x, before.y), 0)), 1) * w12.x * w0.y
				+ vec4f(compressed(textureSampleLevel(history, bilinear, vec2f(before.x, between.y), 0)), 1) * w0.x * w12.y
				+ vec4f(compressed(textureSampleLevel(history, bilinear, between, 0)), 1) * w12.x * w12.y
				+ vec4f(compressed(textureSampleLevel(history, bilinear, vec2f(after.x, between.y), 0)), 1) * w3.x * w12.y
				+ vec4f(compressed(textureSampleLevel(history, bilinear, vec2f(between.x, after.y), 0)), 1) * w12.x * w3.y;
			// (own) Bevy leaves the weight of the corners out, which darkens or brightens what moves.
			return sum.rgb / sum.a;
		}

		struct Output { @location(0) picture: vec4f, @location(1) history: vec4f }

		@fragment fn fragment(@location(0) uv: vec2f) -> Output {
			let size = vec2f(textureDimensions(picture));
			let pixel = vec2i(uv * size);
			// What is no number would stay in the history for ever.
			let now = finite(textureLoad(picture, pixel, 0));
		#ifdef RESET
			// (own) Bevy is as sure of it as it can be, and so its edges are not smooth for a second or two after a cut.
			return Output(now, vec4f(now.rgb, 1));
		#else
			let last = vec2i(size) - 1;
			let motion = motion_at(pixel, last);
			let way = motion * size;
			let place = vec2f(pixel) + 0.5 - way;
			// By their bits, as compilers take all to be numbers.
			let is_number = all((bitcast<vec2u>(motion) & vec2u(0x7fffffffu)) < vec2u(0x7f800000u));
			if (!is_number || any(place < vec2f(0)) || any(place > size)) {
				return Output(now, vec4f(now.rgb, 1));
			}

			// The history cannot be far from what is around the pixel now: that takes away what moved on.
			var sum = vec3f(0);
			var squares = vec3f(0);
			for (var y = -1; y <= 1; y++) {
				for (var x = -1; x <= 1; x++) {
					let there = to_ycocg(compressed(finite(textureLoad(picture, clamp(pixel + vec2i(x, y), vec2i(0), last), 0))));
					sum += there;
					squares += there * there;
				}
			}
			let mean = sum / 9;
			let deviation = sqrt(max(squares / 9 - mean * mean, vec3f(0)));
			let beyond = to_ycocg(history_at(place, size)) - mean;
			let before = from_ycocg(mean + beyond / max(largest(abs(beyond) / (deviation + 1e-8)), 1));

			// (own) In how many frames the pixel rested. The share is the most for ten of them, and then falls with each to the least. Bevy counts ten for each, and with that is at its least before
			// what went by is gone from the edges.
			let sureness = select(1, min(textureLoad(history, pixel, 0).a + 1, 1 / least_share), all(abs(way) < vec2f(0.01)));
			let mixed = restored(mix(before, compressed(now), clamp(1 / sureness, least_share, most_share)));
			return Output(vec4f(mixed, now.a), vec4f(mixed, sureness));
		#endif
		}
		""";

	// In pixels to the right and down: Halton's points of the bases 2 and 3, around the middle of the pixel. The first is the middle, so a picture after a Reset is where it is without the effect.
	private static readonly Vector2[] s_jitter = [new(0, 0), new(0, -0.16666666f), new(-0.25f, 0.16666669f), new(0.25f, -0.3888889f), new(-0.375f, -0.055555552f), new(0.125f, 0.2777778f),
		new(-0.125f, -0.2777778f), new(0.375f, 0.055555582f)];

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly SamplerId _bilinear;
	private readonly PipelineKey _pipeline;
	private readonly int _reset, _hdr, _hdrReset;
	private BindGroupLayoutId _layout;

	private TemporalRender(RenderApp render, Handle<Shader> shader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_bilinear = render.App.GetResource<ToneTable>().Sampler;
		// Nothing is made with the device of a disposed one, and nothing drawn. Without CanPrepass no camera has the effect.
		if (render.IsDisposed || !_device.CanPrepass)
			return;
		_layout = _device.CreateLayout("taa", [
			new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Texture, ShaderStages.Fragment), new(2, BindingKind.Sampler, ShaderStages.Fragment),
			new(3, BindingKind.Texture, ShaderStages.Fragment), new(4, BindingKind.DepthTexture, ShaderStages.Fragment)]);
		(_reset, _hdr, _hdrReset) = (_pipelines.AddDefines("RESET"), _pipelines.AddDefines("HDR"), _pipelines.AddDefines("HDR", "RESET"));
		_pipeline = new(render.App.GetResource<Blitter>().Shader, shader, 0, _pipelines.AddLayout([_layout]), TextureFormat.None, 1, BlendMode.Replace, Second: HistoryFormat);
	}

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.Own(new TemporalRender(render, app.GetResource<Assets<Shader>>().Add(new() { ImportName = "tinyecs::taa", Source = ShaderSource })));
		render.App.AddSystem((Res<TemporalRender> temporal, Res<CurrentView> current, Res<ExtractedViews> views, Res<Prepasses> prepasses, Res<CameraTextures> textures)
				=> temporal.Value.Draw(prepasses.Value[current.Value.Index], textures.Value.Get(views.Value.Views[current.Value.Index])))
			.InStage(RenderSteps.Core3d).InSet(EffectSets.Temporal).Build();
	}

	/// <summary>
	/// Makes all that the picture of a camera needs. False when the GPU refused something, which was reported. It is asked before anything is drawn: a picture that is moved in each frame, and
	/// not mixed, would shake.
	/// </summary>
	public bool CanDraw(CameraTexture picture, CameraRecord record)
	{
		if (!TryGetPipeline(picture.Format, isReset: true, out _) || !TryGetPipeline(picture.Format, isReset: false, out _) || !record.TryMakeHistory(_device))
			return false;
		if (picture.TryGetOther(out _))
			return true;
		record.RefuseHistory(_device);
		return false;
	}

	/// <summary>How far the picture is moved, in clip space.</summary>
	public static Vector2 JitterOf(CameraRecord record) => s_jitter[record.Mixed % s_jitter.Length] * new Vector2(2, -2) / new Vector2(record.Size.Width, record.Size.Height);

	private bool TryGetPipeline(TextureFormat format, bool isReset, out PipelineId pipeline)
	{
		var defines = format == TextureFormat.Rgba16Float ? isReset ? _hdrReset : _hdr : isReset ? _reset : 0;
		return _pipelines.TryGet(_pipeline with { Format = format, Defines = defines }, out pipeline);
	}

	private void Draw(in PrepassView prepass, CameraTexture picture)
	{
		if (!prepass.HasTaa || !picture.TryGetOther(out var other) || !TryGetPipeline(picture.Format, prepass.Record.Mixed == 0, out var pipeline))
			return;
		// Made each time, as the picture is another one each time.
		var group = _device.CreateBindGroup("taa", _layout, [new(0, picture.View), new(1, prepass.Record.History), new(2, _bilinear), new(3, prepass.Motion), new(4, prepass.Depth)]);
		if (group.IsNull)
		{
			// So that the next pictures are not moved.
			prepass.Record.RefuseHistory(_device);
			return;
		}
		var pass = _device.BeginPass("taa", new(other, LoadOp.Clear, Second: prepass.Record.NextHistory));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		_device.Release(group);
		picture.Swap();
		prepass.Record.SwapHistory();
	}

	public void Dispose()
	{
		_device.Release(_layout);
		_layout = default;
	}
}
