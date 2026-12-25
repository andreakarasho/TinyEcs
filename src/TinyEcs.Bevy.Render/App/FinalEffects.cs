using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>What the <see cref="FinalPass"/> of a camera does beside its <see cref="Bloom"/> and the first curves of <see cref="Tonemapping"/>.</summary>
[Flags]
internal enum FinalParts : ushort
{
	Bloom = 1,
	LaterCurve = 2,
	Graded = 4,
	Dither = 8,
	AutoExposure = 16,
	Aberration = 32,
	Vignette = 64,
	/// <summary>Settled by the pass itself, once the image is there.</summary>
	ColorLut = 128,
	Distortion = 256,
}

/// <summary>The components of a camera for its <see cref="FinalPass"/>.</summary>
internal struct FinalEffects
{
	/// <summary>Which of them do something.</summary>
	public FinalParts On;
	public ColorGrading Grading;
	public ChromaticAberration Aberration;
	public Vignette Vignette;
	public LensDistortion Distortion;
}

/// <summary><c>Effects</c> of <see cref="FinalEffectsShader"/>, as far apart as every GPU takes the offsets.</summary>
[StructLayout(LayoutKind.Sequential, Size = 256)]
internal struct FinalUniform
{
	/// <summary>Of <c>Effects</c> in the shader.</summary>
	public const int Size = 208;

	private Vector4 _balanceX, _balanceY, _balanceZ;
	private Vector3 _saturation;
	private float _exposure;
	private Vector3 _contrast;
	private float _hue;
	private Vector3 _gamma;
	private float _postSaturation;
	private Vector3 _gain;
	private float _aberration;
	private Vector3 _lift;
	private float _mostSamples;
	private Vector2 _midtones, _center;
	private Vector3 _color;
	private float _intensity, _radius, _smoothness, _roundness, _compensation;
	private Vector2 _fixed, _multiplier;
	private float _distortion, _zoom, _curvature;

	public static FinalUniform Of(in ExtractedView view)
	{
		// The values that change nothing, for a camera with something else.
		var grading = (view.Final.On & FinalParts.Graded) != 0 ? view.Final.Grading : new();
		var (balance, global) = (ColorBalance.Of(grading.Global.Temperature, grading.Global.Tint), grading.Global);
		var (dark, middle, bright) = (grading.Shadows, grading.Midtones, grading.Highlights);
		var (aberration, vignette, distortion) = (view.Final.Aberration, view.Final.Vignette, view.Final.Distortion);
		return new()
		{
			_balanceX = new(balance.X, 0), _balanceY = new(balance.Y, 0), _balanceZ = new(balance.Z, 0),
			_saturation = new(dark.Saturation, middle.Saturation, bright.Saturation),
			_contrast = new(dark.Contrast, middle.Contrast, bright.Contrast),
			_gamma = new(dark.Gamma, middle.Gamma, bright.Gamma),
			_gain = new(dark.Gain, middle.Gain, bright.Gain),
			_lift = new(dark.Lift, middle.Lift, bright.Lift),
			_exposure = global.Exposure, _hue = global.Hue / MathF.Tau, _postSaturation = global.PostSaturation, _midtones = global.MidtonesRange,
			_aberration = aberration.Intensity, _mostSamples = aberration.MaxSamples,
			_center = vignette.Center, _color = vignette.Color.ToLinear().AsVector3(), _intensity = MathF.Min(vignette.Intensity, 1), _radius = vignette.Radius, _smoothness = vignette.Smoothness,
			_roundness = vignette.Roundness, _compensation = vignette.EdgeCompensation,
			_fixed = distortion.Center, _multiplier = distortion.Multiplier, _distortion = distortion.Intensity, _zoom = distortion.Scale, _curvature = distortion.EdgeCurvature,
		};
	}
}

/// <summary>Another white, as Bevy has it: each of the three kinds of cones in the eye gets more light or less.</summary>
internal static class ColorBalance
{
	// The rows of matrices for column vectors: to CIE XYZ, and from there to the cones of CAM16.
	private static readonly Matrix4x4 s_xyzFromRgb = Rows(new(0.4123908f, 0.3575843f, 0.1804808f), new(0.212639f, 0.7151687f, 0.0721923f), new(0.0193308f, 0.1191948f, 0.9505322f));
	private static readonly Matrix4x4 s_conesFromXyz = Rows(new(0.401288f, 0.650173f, -0.051461f), new(-0.250268f, 1.204414f, 0.045854f), new(-0.002079f, 0.048952f, 0.953127f));
	private static readonly Matrix4x4 s_conesFromRgb = s_xyzFromRgb * s_conesFromXyz, s_rgbFromCones = Inverse(s_conesFromRgb);

	/// <summary>The columns of the matrix from linear colours to linear colours.</summary>
	public static (Vector3 X, Vector3 Y, Vector3 Z) Of(float temperature, float tint)
	{
		if (temperature == 0 && tint == 0)
			return (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
		var (white, wanted) = (ConesOf(0.31272f, 0.32903f), ConesOf(0.31272f - temperature, 0.32903f + tint));
		var m = s_conesFromRgb * Matrix4x4.CreateScale(white / wanted) * s_rgbFromCones;
		return (new(m.M11, m.M12, m.M13), new(m.M21, m.M22, m.M23), new(m.M31, m.M32, m.M33));
	}

	private static Vector3 ConesOf(float x, float y) => Vector3.Transform(new(x / y, 1, (1 - x - y) / y), s_conesFromXyz);

	// Row vectors multiply from the left here.
	private static Matrix4x4 Rows(Vector3 x, Vector3 y, Vector3 z) => new(x.X, y.X, z.X, 0, x.Y, y.Y, z.Y, 0, x.Z, y.Z, z.Z, 0, 0, 0, 0, 1);

	private static Matrix4x4 Inverse(Matrix4x4 m) => Matrix4x4.Invert(m, out var inverse) ? inverse : throw new InvalidOperationException();
}

/// <summary><c>tinyecs::final_effects</c>: the parts of the last pass that only some cameras have. The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org).</summary>
internal static class FinalEffectsShader
{
	/// <summary>The names for <c>#ifdef</c>.</summary>
	/// <param name="parts">At least one but <see cref="FinalParts.Bloom"/>.</param>
	/// <param name="curve">The number of the <see cref="Tonemapping"/>.</param>
	public static string[] DefinesOf(FinalParts parts, uint curve)
	{
		List<string> defines = ["EFFECTS"];
		if ((parts & FinalParts.LaterCurve) != 0)
			defines.Add("LATER_CURVE");
		defines.Add((Tonemapping)curve switch
		{
			Tonemapping.Reinhard => "REINHARD",
			Tonemapping.ReinhardLuminance => "REINHARD_LUMINANCE",
			Tonemapping.AcesFitted => "ACES_FITTED",
			Tonemapping.TonyMcMapface => "TONY_MC_MAPFACE",
			Tonemapping.AgX => "AGX",
			Tonemapping.SomewhatBoringDisplayTransform => "SOMEWHAT_BORING_DISPLAY_TRANSFORM",
			Tonemapping.KhronosPbrNeutral => "KHRONOS_PBR_NEUTRAL",
			_ => "NONE",
		});
		if ((parts & FinalParts.Bloom) != 0)
			defines.Add("BLOOM");
		if ((parts & (FinalParts.Graded | FinalParts.AutoExposure)) != 0)
			defines.Add("GRADED");
		if ((parts & FinalParts.Dither) != 0)
			defines.Add("DEBAND_DITHER");
		if ((parts & FinalParts.AutoExposure) != 0)
			defines.Add("AUTO_EXPOSURE");
		if ((parts & FinalParts.Aberration) != 0)
			defines.Add("CHROMATIC_ABERRATION");
		if ((parts & FinalParts.ColorLut) != 0)
			defines.Add("COLOR_LUT");
		if ((parts & FinalParts.Distortion) != 0)
			defines.Add("LENS_DISTORTION");
		if ((parts & (FinalParts.Aberration | FinalParts.Distortion)) != 0)
			defines.Add("OTHER_PLACES");
		if ((parts & FinalParts.Vignette) != 0)
			defines.Add("VIGNETTE");
		return [.. defines];
	}

	public const string Source = """
		struct Effects {
			balance: mat3x3f,
			// Each for what is dark, between and bright.
			saturation: vec3f,
			exposure: f32,
			contrast: vec3f,
			// As a share of the circle.
			hue: f32,
			gamma: vec3f,
			post_saturation: f32,
			gain: vec3f,
			// How far of the way to the middle the colours are apart, and at how many places at most they are looked at.
			aberration: f32,
			lift: vec3f,
			most_samples: f32,
			midtones: vec2f,
			// Of the vignette.
			center: vec2f,
			color: vec3f,
			intensity: f32,
			radius: f32,
			smoothness: f32,
			roundness: f32,
			edge_compensation: f32,
			// Of the distortion.
			still: vec2f,
			multiplier: vec2f,
			distortion: f32,
			zoom: f32,
			edge_curvature: f32,
		}
		@group(0) @binding(5) var<uniform> effects: Effects;

		#ifdef OTHER_PLACES
		fn picture_at(uv: vec2f) -> vec3f {
			let light = min(textureSampleLevel(picture, tone_sampler, uv, 0).rgb, vec3f(tinyecs_most_light));
		#ifdef BLOOM
			return min(enlarged(glow, tone_sampler, uv, bloom.scale) * bloom.share + light * (1 - bloom.cover), vec3f(tinyecs_most_light));
		#else
			return light;
		#endif
		}
		#endif

		#ifdef LENS_DISTORTION
		// What is seen at a place. Beyond the border is what is at it.
		fn distorted(uv: vec2f) -> vec2f {
			let offset = uv - effects.still;
			let far = max(length(offset), 1e-6);
			let strength = effects.distortion * dot(abs(offset) / far, effects.multiplier);
			let squared = far * far;
			let farther = 1 + (strength + strength * effects.distortion * effects.edge_curvature * squared) * squared;
			return saturate(offset * farther / effects.zoom + effects.still);
		}
		#endif

		#ifdef CHROMATIC_ABERRATION
		#ifdef COLOR_LUT
		@group(0) @binding(7) var color_lut: texture_2d<f32>;
		// From the middle of the first pixel to that of the last.
		fn color_of_shift(shift: f32) -> vec3f {
			let width = f32(textureDimensions(color_lut).x);
			return textureSampleLevel(color_lut, tone_sampler, vec2f((shift * (width - 1) + 0.5) / width, 0.5), 0).rgb;
		}
		#else
		fn color_of_shift(shift: f32) -> vec3f {
			return saturate(vec3f(1 - 2 * shift, 1 - abs(2 * shift - 1), 2 * shift - 1));
		}
		#endif

		fn pulled_apart(uv: vec2f) -> vec3f {
			let way = (vec2f(0.5) - uv) * effects.aberration;
			let count = min(ceil(length(way * vec2f(textureDimensions(picture)))), effects.most_samples);
			if (count <= 1) {
				return picture_at(uv);
			}
			var sum = vec3f(0);
			var weight = vec3f(0);
			for (var i = 0.5; i < count; i += 1) {
				let color = color_of_shift(i / count);
				sum += picture_at(uv + way * i / count) * color;
				weight += color;
			}
			return sum / max(weight, vec3f(1e-5));
		}
		#endif

		#ifdef OTHER_PLACES
		fn seen_at(uv: vec2f, alpha: f32) -> vec4f {
		#ifdef LENS_DISTORTION
			let place = distorted(uv);
			let cover = textureSampleLevel(picture, tone_sampler, place, 0).a;
		#else
			let place = uv;
			let cover = alpha;
		#endif
		#ifdef CHROMATIC_ABERRATION
			return vec4f(pulled_apart(place), cover);
		#else
			return vec4f(picture_at(place), cover);
		#endif
		}
		#endif

		#ifdef VIGNETTE
		// The corners cover only what is there, so that what is below the camera is seen as before.
		fn vignetted(color: vec4f, uv: vec2f) -> vec4f {
			let size = vec2f(textureDimensions(picture));
			let offset = (effects.center - 0.5) * vec2f(1, size.y / size.x);
			var scale = size / min(size.x, size.y) * vec2f(1, 1 / effects.roundness);
			if (size.x >= size.y) {
				scale.x *= mix(1.0, size.y / size.x, effects.edge_compensation);
			} else {
				scale.y *= mix(1.0, size.x / size.y, effects.edge_compensation);
			}
			let distance = length((uv - 0.5 - offset) * scale) / effects.radius;
			let kept = pow(saturate(1 - distance * distance), effects.smoothness);
			return vec4f(mix(color.rgb, effects.color * color.a, (1 - kept) * effects.intensity), color.a);
		}
		#endif

		#ifdef AUTO_EXPOSURE
		@group(0) @binding(6) var metered: texture_2d<f32>;
		fn exposure_of() -> f32 {
			return effects.exposure + textureLoad(metered, vec2i(0), 0).r;
		}
		#else
		fn exposure_of() -> f32 {
			return effects.exposure;
		}
		#endif

		fn brightness_of(color: vec3f) -> f32 {
			return dot(color, vec3f(0.2126, 0.7152, 0.0722));
		}

		// What is below 0 stays there.
		fn signed_pow(color: vec3f, power: f32) -> vec3f {
			return sign(color) * pow(abs(color), vec3f(power));
		}

		#ifdef GRADED
		fn hue_turned(color: vec3f) -> vec3f {
			let most = max(color.r, max(color.g, color.b));
			let chroma = most - min(color.r, min(color.g, color.b));
			if (chroma <= 0 || effects.hue == 0) {
				return color;
			}
			var sixth = (color.r - color.g) / chroma + 4;
			if (most == color.r) {
				sixth = (color.g - color.b) / chroma;
			} else if (most == color.g) {
				sixth = (color.b - color.r) / chroma + 2;
			}
			let hue = fract(sixth / 6 + effects.hue) * 6;
			return most - chroma + chroma * saturate(abs((hue + vec3f(0, 4, 2)) % 6 - 3) - 1);
		}

		// How much a colour is dark, between and bright: 1 in all.
		fn levels_of(color: vec3f) -> vec3f {
			let level = (color.r + color.g + color.b) / 3;
			let above = saturate((level - effects.midtones) * 5 + 0.5);
			return vec3f(1 - above.x, max(above.x - above.y, 0), min(above.x, above.y));
		}

		fn graded(light: vec3f, exposure: f32) -> vec3f {
			var color = max(effects.balance * hue_turned(max(light, vec3f(0))), vec3f(0));
			let levels = levels_of(color);
			color = mix(vec3f(brightness_of(color)), color, dot(levels, effects.saturation));
			color = (color - 0.5) * dot(levels, effects.contrast) + 0.5;
			color = signed_pow(color * dot(levels, effects.gain) + dot(levels, effects.lift), 1 / dot(levels, effects.gamma));
			return min(max(color * exp2(exposure), vec3f(0)), vec3f(tinyecs_most_light));
		}
		#endif

		#ifdef AGX
		// Towards 0.5, which is middle grey, with the slope 2, and past it in ever smaller steps to 0 or 1: the curve of github.com/sobotka/AgX as a formula. The table is not here.
		fn agx_side(distance: vec3f, scale: f32, power: f32) -> vec3f {
			let at = 2 * distance / scale;
			return scale * at / pow(1 + pow(at, vec3f(power)), vec3f(1 / power));
		}

		fn later_curve(light: vec3f) -> vec3f {
			let inset = light * mat3x3f(0.84247906, 0.0784336, 0.07922375, 0.04232824, 0.87846864, 0.07916613, 0.04237565, 0.0784336, 0.87914297);
			// Ten stops below middle grey, and six and a half above.
			let at = saturate((log2(max(inset, vec3f(1e-10)) / 0.18) + 10) / 16.5);
			let toe = 0.5 - agx_side(max(10 / 16.5 - at, vec3f(0)), 0.5122774, 3);
			let shoulder = 0.5 + agx_side(max(at - 10 / 16.5, vec3f(0)), 0.5414642, 3.25);
			// What comes out is for a screen.
			return pow(saturate(select(shoulder, toe, at < vec3f(10 / 16.5))), vec3f(2.2));
		}
		#endif
		#ifdef SOMEWHAT_BORING_DISPLAY_TRANSFORM
		fn boring_curve(v: vec3f) -> vec3f {
			return 1 - exp(-v);
		}

		fn later_curve(light: vec3f) -> vec3f {
			let brightness = brightness_of(light);
			let chroma = vec2f(dot(light, vec3f(-0.1146, -0.3854, 0.5)), dot(light, vec3f(0.5, -0.4542, -0.0458)));
			let strength = boring_curve(vec3f(length(chroma) * 2.4)).x;
			let faded = max((strength - 0.7) * 0.8, 0);
			let by_brightness = light * boring_curve(vec3f(brightness)).x / max(1e-5, brightness);
			let by_channel = boring_curve(mix(light, vec3f(brightness), faded * faded));
			return mix(by_brightness, by_channel, strength * strength) * 0.97;
		}
		#endif
		#ifdef KHRONOS_PBR_NEUTRAL
		fn later_curve(light: vec3f) -> vec3f {
			let least = min(light.r, min(light.g, light.b));
			let color = light - select(0.04, least - 6.25 * least * least, least < 0.08);
			let peak = max(color.r, max(color.g, color.b));
			if (peak < 0.76) {
				return color;
			}
			let lowered = 1 - 0.24 * 0.24 / (peak + 0.24 - 0.76);
			return mix(vec3f(lowered), color * lowered / peak, 1 / (0.15 * (peak - lowered) + 1));
		}
		#endif

		fn after_curve(shown: vec3f, uv: vec2f) -> vec3f {
			var color = shown;
		#ifdef GRADED
			color = mix(vec3f(brightness_of(color)), color, effects.post_saturation);
		#endif
		#ifdef DEBAND_DITHER
			let place = floor(uv * vec2f(textureDimensions(picture))) + 0.5;
			let noise = fract(dot(vec2f(171, 231), place) / vec3f(103, 71, 97)) - 0.5;
			color = signed_pow(max(signed_pow(color, 1 / 2.2) + noise / 255, vec3f(0)), 2.2);
		#endif
			return color;
		}
		""";
}
