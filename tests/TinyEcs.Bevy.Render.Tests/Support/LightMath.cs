using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The lighting of Bevy 0.20 once more, on the CPU: what the shader has to show, linear and before the tone curve.</summary>
internal static class LightMath
{
	/// <summary>Of a camera that says nothing of it.</summary>
	public static readonly float Exposure = MathF.Pow(2, -9.7f) / 1.2f;

	public static float Falloff(float distance, float range)
	{
		var squared = distance * distance;
		var factor = squared / (range * range);
		var smooth = Saturate(1 - factor * factor);
		return smooth * smooth / MathF.Max(squared, 0.0001f);
	}

	/// <param name="m">Its textures do not count.</param>
	/// <param name="n">The normal.</param>
	/// <param name="v">Towards the camera.</param>
	/// <param name="p">The point that is lit.</param>
	/// <param name="light">The light.</param>
	/// <param name="at">Where the light is.</param>
	/// <param name="coat">The normal of the clearcoat, when that is another.</param>
	public static Vector3 Radiance(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 p, in PointLight light, in Transform at, Vector3? coat = null)
	{
		var behind = at.Translation - p + n * m.Thickness;
		var through = Through(m, n, v, Vector3.Normalize(behind)) * BelowCoat(m, coat ?? n, v) * Falloff(behind.Length(), light.Range);
		return (Ball(m, n, v, at.Translation - p, light.Radius, light.Range, coat ?? n) + through) * Linear(light.Color) * light.Intensity / (4 * MathF.PI) * Exposure;
	}

	/// <inheritdoc cref="Radiance(in StandardMaterial, Vector3, Vector3, Vector3, in PointLight, in Transform, Vector3?)"/>
	public static Vector3 Radiance(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 p, in SpotLight light, in Transform at)
	{
		var outer = MathF.Cos(light.OuterAngle);
		var cone = Saturate((Vector3.Dot(at.Forward, Vector3.Normalize(p - at.Translation)) - outer) / MathF.Max(MathF.Cos(light.InnerAngle) - outer, 1e-4f));
		return Ball(m, n, v, at.Translation - p, light.Radius, light.Range, n) * Linear(light.Color) * light.Intensity / (4 * MathF.PI) * cone * cone * Exposure;
	}

	/// <inheritdoc cref="Radiance(in StandardMaterial, Vector3, Vector3, Vector3, in PointLight, in Transform, Vector3?)"/>
	public static Vector3 Radiance(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 p, in DirectionalLight light, in Transform at, Vector3? coat = null)
	{
		var (taken, shine) = Coat(m, coat ?? n, v, -at.Forward, Alpha(m.ClearcoatPerceptualRoughness), 1);
		return (Layers(Diffuse(m, n, v, -at.Forward), Specular(m, n, v, -at.Forward, Alpha(m), 1), taken, shine) + Through(m, n, v, -at.Forward) * BelowCoat(m, coat ?? n, v)) * Linear(light.Color) * light.Illuminance * Exposure;
	}

	public static Vector3 Ambient(in StandardMaterial m, Vector3 n, Vector3 v, Color color, float brightness, float occlusion = 1)
	{
		var toView = ToView(n, v);
		var (diffuse, specular) = (Fab(1, toView), Fab(m.PerceptualRoughness, toView));
		var f0 = F0(m);
		var light = DiffuseColor(m) * diffuse.X + new Vector3(diffuse.Y) + (f0 * specular.X + new Vector3(specular.Y)) * F90(f0);
		var back = Fab(1, 1);
		return (light * occlusion + ThroughColor(m) * BelowCoat(m, n, v) * (back.X + back.Y)) * Linear(color) * brightness * Exposure;
	}

	/// <summary>Light from a map of the surroundings, not times the exposure.</summary>
	/// <param name="m">Its textures do not count.</param>
	/// <param name="n">The normal.</param>
	/// <param name="v">Towards the camera.</param>
	/// <param name="irradiance">What the map has for diffuse light.</param>
	/// <param name="radiance">What it has for mirrored light.</param>
	/// <param name="occlusion">Of the diffuse part.</param>
	public static Vector3 Environment(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 irradiance, Vector3 radiance, float occlusion = 1)
	{
		var ab = Fab(m.PerceptualRoughness, ToView(n, v));
		var again = 1 - (ab.X + ab.Y);
		var occluded = F90(F0(m));
		var (once, more) = Scattered(F0(m with { Metallic = 0 }));
		var (onceByMetal, moreByMetal) = Scattered(F0(m with { Metallic = 1 }));
		var diffuse = DiffuseColor(m) * (Vector3.One - once - more);
		var taken = 1 - BelowCoat(m, n, v);
		return Layers((Vector3.Lerp(more, moreByMetal, m.Metallic) + diffuse) * irradiance * occlusion, Vector3.Lerp(once, onceByMetal, m.Metallic) * radiance, taken) + taken * radiance;

		(Vector3 Once, Vector3 More) Scattered(Vector3 f0)
		{
			var once = (f0 * ab.X + new Vector3(ab.Y)) * occluded;
			var mean = Vector3.Min(f0 + (Vector3.One - f0) / 21, Vector3.One);
			return (once, once * mean / (Vector3.One - again * mean) * again);
		}
	}

	/// <summary>The light of an irradiance volume that a surface gets.</summary>
	/// <param name="size">How many points its grid has.</param>
	/// <param name="voxel">What lights at a point from a side: 0 to 5 for +x, +y, +z, -x, -y and -z.</param>
	/// <param name="at">In its box, whose sides are at -0.5 and 0.5.</param>
	/// <param name="n">The normal, in the space of the box.</param>
	public static Vector3 Volume((int X, int Y, int Z) size, Func<int, int, int, int, Vector3> voxel, Vector3 at, Vector3 n)
	{
		// The points are in the middle of as many equal parts.
		var (x, dx) = Between(at.X, size.X);
		var (y, dy) = Between(at.Y, size.Y);
		var (z, dz) = Between(at.Z, size.Z);
		var sum = Vector3.Zero;
		for (var axis = 0; axis < 3; axis++)
		{
			var side = axis + (n[axis] < 0 ? 3 : 0);
			for (var i = 0; i < 8; i++)
			{
				var (right, up, back) = (i & 1, i >> 1 & 1, i >> 2);
				var share = (right == 1 ? dx : 1 - dx) * (up == 1 ? dy : 1 - dy) * (back == 1 ? dz : 1 - dz);
				if (share > 0)
					sum += n[axis] * n[axis] * share * voxel(x + right, y + up, z + back, side);
			}
		}
		return sum;

		static (int Index, float Share) Between(float at, int count)
		{
			var place = Math.Clamp((at + 0.5f) * count - 0.5f, 0, count - 1);
			var index = (int)place;
			return (index, place - index);
		}
	}

	/// <inheritdoc cref="Radiance(in StandardMaterial, Vector3, Vector3, Vector3, in PointLight, in Transform, Vector3?)"/>
	/// <remarks>The shader has an approximation: this adds up the light of many small parts.</remarks>
	public static Vector3 Radiance(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 p, in RectLight light, in Transform at)
	{
		var (right, up) = (Vector3.Transform(Vector3.UnitX, at.Rotation) * light.Width * at.Scale.X, Vector3.Transform(Vector3.UnitY, at.Rotation) * light.Height * at.Scale.Y);
		var area = right.Length() * up.Length();
		if (Vector3.Dot(at.Forward, p - at.Translation) <= 0)
			return Vector3.Zero;
		var bright = Linear(light.Color) * light.Intensity / (area * MathF.PI) * Exposure;
		// With n as z, and v in the plane of x and z.
		var x = Vector3.Normalize(Vector3.Cross(Vector3.Cross(n, v + new Vector3(1e-5f)), n));
		var y = Vector3.Cross(n, x);
		Vector3 To(Vector3 w) => new(Vector3.Dot(w, x), Vector3.Dot(w, y), Vector3.Dot(w, n));
		double alpha = Alpha(m), alphaOfCoat = Alpha(m.ClearcoatPerceptualRoughness);
		var (diffuse, mirrored, coat, toView) = (0.0, 0.0, 0.0, To(v));
		const int Count = 300;
		for (var i = 0; i < Count * Count; i++)
		{
			var part = at.Translation + right * ((i % Count + 0.5f) / Count - 0.5f) + up * ((i / Count + 0.5f) / Count - 0.5f) - p;
			var l = To(Vector3.Normalize(part));
			var size = area / (Count * Count) * Vector3.Dot(at.Forward, -Vector3.Normalize(part)) / part.LengthSquared();
			diffuse += Saturate(l.Z) / MathF.PI * size;
			mirrored += LtcFit.Ggx(alpha, toView, l) * size;
			coat += LtcFit.Ggx(alphaOfCoat, toView, l) * size;
		}
		var (f0, ab, abOfCoat) = (F0(m), Fab(m.PerceptualRoughness, ToView(n, v)), Fab(m.ClearcoatPerceptualRoughness, ToView(n, v)));
		var far = (at.Translation - p).LengthSquared() / (light.Range * light.Range);
		return bright * MathF.Pow(Saturate(1 - far * far), 2) * Layers(DiffuseColor(m) * (float)diffuse,
			(f0 * ab.X + new Vector3(ab.Y)) * F90(f0) * (float)(mirrored / LtcFit.MeanOf(alpha, toView).All), 1 - BelowCoat(m, n, v),
			m.Clearcoat * (0.04f * abOfCoat.X + abOfCoat.Y) * (float)(coat / LtcFit.MeanOf(alphaOfCoat, toView).All));
	}

	/// <summary>What goes straight through a surface, of light that comes from behind it.</summary>
	public static Vector3 Glass(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 behind)
	{
		var f0 = F0(m);
		var f = f0 + (new Vector3(F90(f0)) - f0) * MathF.Pow(1 - Saturate(Vector3.Dot(-n, Bent(m, n, v))), 5);
		return behind * (Vector3.One - f) * Linear(m.BaseColor) * m.SpecularTransmission * Left(m) * BelowCoat(m, n, v);
	}

	/// <summary>Where the ray to the camera comes from inside of a surface, by Snell.</summary>
	public static Vector3 Bent(in StandardMaterial m, Vector3 n, Vector3 v)
	{
		var across = (n * Vector3.Dot(n, v) - v) / m.Ior;
		return across - n * MathF.Sqrt(1 - across.LengthSquared());
	}

	/// <summary>What is left of light on its way through a fog, and what the fog adds.</summary>
	/// <param name="fog">The fog.</param>
	/// <param name="light">At the far end.</param>
	/// <param name="way">From the camera to there.</param>
	/// <param name="suns">The sum of <see cref="SunInFog"/>.</param>
	public static Vector3 Fog(in DistanceFog fog, Vector3 light, Vector3 way, Vector3 suns = default)
	{
		var (kind, a, b, distance) = (fog.Falloff.Kind, fog.Falloff.A, fog.Falloff.B, way.Length());
		var color = Linear(fog.Color) + suns;
		if (kind == FogFalloffKind.Atmospheric)
			return light * (Vector3.One - Share(a) * fog.Color.A) + color * Share(b) * fog.Color.A;
		var share = kind switch
		{
			FogFalloffKind.Linear => 1 - Saturate((a.Y - distance) / (a.Y - a.X)),
			FogFalloffKind.Exponential => 1 - MathF.Exp(-distance * a.X),
			_ => 1 - MathF.Exp(-MathF.Pow(distance * a.X, 2)),
		};
		return Vector3.Lerp(light, color, share * fog.Color.A);

		Vector3 Share(Vector3 density) => Vector3.One - Vector3.Exp(-distance * density);
	}

	/// <summary>What is seen through a <see cref="FogVolume"/> as thick everywhere, whose light is the same everywhere.</summary>
	/// <param name="fog">The volume.</param>
	/// <param name="camera">What shows it.</param>
	/// <param name="behind">The light behind it.</param>
	/// <param name="metres">How long the way through it is.</param>
	/// <param name="light">What lights it: of lamps times the falloff, and of suns times <see cref="Phase"/>.</param>
	public static Vector3 FogVolume(in FogVolume fog, in VolumetricFog camera, Vector3 behind, float metres, Vector3 light)
	{
		var extinction = fog.Absorption + fog.Scattering;
		var left = MathF.Exp(-metres * fog.DensityFactor * extinction);
		var shines = light * Exposure * Linear(fog.LightTint) * fog.LightIntensity * fog.Scattering / extinction + Linear(camera.AmbientColor) * camera.AmbientIntensity;
		return behind * left + shines * Linear(fog.FogColor) * (1 - left);
	}

	/// <summary>How much light of a sun a fog sends on, by the cosine of the angle that it turns.</summary>
	public static float Phase(float asymmetry, float cosine) => (1 - asymmetry * asymmetry) / (4 * MathF.PI * MathF.Pow(1 + asymmetry * asymmetry - 2 * asymmetry * cosine, 1.5f));

	/// <summary>The light of a sun in a fog that nothing shadows.</summary>
	public static Vector3 SunInFog(in DistanceFog fog, Vector3 way, in DirectionalLight light, in Transform at)
		=> MathF.Pow(MathF.Max(Vector3.Dot(Vector3.Normalize(way), -at.Forward), 0), fog.DirectionalLightExponent) * light.Illuminance * Exposure
			* Linear(light.Color) * Linear(fog.DirectionalLightColor) * fog.DirectionalLightColor.A;

	private static readonly Lazy<Vector3[]> s_table = new(() => ToneTable.Decode(ToneTable.Open()));

	// The mean of the eight pixels of the table around a colour, by how near they are.
	private static Vector3 OfTable(Vector3 c)
	{
		var at = c / (Vector3.One + c) * 47;
		var sum = Vector3.Zero;
		for (var i = 0; i < 8; i++)
		{
			var (share, index, stride) = (1f, 0, 1);
			for (var axis = 0; axis < 3; axis++, stride *= 48)
			{
				var low = Math.Min((int)at[axis], 46);
				var isHigh = (i >> axis & 1) == 1;
				share *= isHigh ? at[axis] - low : 1 - (at[axis] - low);
				index += (isHigh ? low + 1 : low) * stride;
			}
			sum += s_table.Value[index] * share;
		}
		return sum;
	}

	public static Vector3 Tone(Tonemapping curve, Vector3 c)
	{
		switch (curve)
		{
			case Tonemapping.Reinhard:
				return c / (Vector3.One + c);
			case Tonemapping.ReinhardLuminance:
				var l = Vector3.Dot(c, new(0.2126f, 0.7152f, 0.0722f));
				return c * (l / (1 + l) / l);
			case Tonemapping.AcesFitted:
				c = new(Vector3.Dot(c, new(0.59719f, 0.35458f, 0.04823f)), Vector3.Dot(c, new(0.07600f, 0.90834f, 0.01566f)), Vector3.Dot(c, new(0.02840f, 0.13383f, 0.83777f)));
				c = (c * (c + new Vector3(0.0245786f)) - new Vector3(0.000090537f)) / (c * (0.983729f * c + new Vector3(0.4329510f)) + new Vector3(0.238081f));
				return new(Vector3.Dot(c, new(1.60475f, -0.53108f, -0.07367f)), Vector3.Dot(c, new(-0.10208f, 1.10813f, -0.00605f)), Vector3.Dot(c, new(-0.00327f, -0.07276f, 1.07602f)));
			case Tonemapping.TonyMcMapface:
				return OfTable(c);
			case Tonemapping.AgX:
				static float AgX(float light)
				{
					// How far from middle grey, in stops, and what that is between the darkest and the brightest.
					var at = Math.Clamp((MathF.Log2(Math.Max(light, 1e-10f) / 0.18f) + 10) / 16.5f, 0, 1);
					var (pivot, isDark) = (10 / 16.5f, at < 10 / 16.5f);
					var (room, power) = isDark ? (pivot, 3f) : (1 - pivot, 3.25f);
					var scale = MathF.Pow(MathF.Pow(2 * room, -power) * (MathF.Pow(2 * room / 0.5f, power) - 1), -1 / power);
					var bent = 2 * MathF.Abs(at - pivot) / scale;
					bent = scale * bent / MathF.Pow(1 + MathF.Pow(bent, power), 1 / power);
					return MathF.Pow(Math.Clamp(isDark ? 0.5f - bent : 0.5f + bent, 0, 1), 2.2f);
				}
				return new(AgX(Vector3.Dot(c, new(0.84247906f, 0.0784336f, 0.07922375f))), AgX(Vector3.Dot(c, new(0.04232824f, 0.87846864f, 0.07916613f))), AgX(Vector3.Dot(c, new(0.04237565f, 0.0784336f, 0.87914297f))));
			case Tonemapping.SomewhatBoringDisplayTransform:
				static float Bent(float v) => 1 - MathF.Exp(-v);
				var luma = Vector3.Dot(c, new(0.2126f, 0.7152f, 0.0722f));
				var strong = Bent(new Vector2(Vector3.Dot(c, new(-0.1146f, -0.3854f, 0.5f)), Vector3.Dot(c, new(0.5f, -0.4542f, -0.0458f))).Length() * 2.4f);
				var pale = Vector3.Lerp(c, new(luma), MathF.Pow(Math.Max((strong - 0.7f) * 0.8f, 0), 2));
				return Vector3.Lerp(c * Bent(luma) / Math.Max(luma, 1e-5f), new(Bent(pale.X), Bent(pale.Y), Bent(pale.Z)), strong * strong) * 0.97f;
			case Tonemapping.KhronosPbrNeutral:
				var least = Math.Min(c.X, Math.Min(c.Y, c.Z));
				c -= new Vector3(least < 0.08f ? least - 6.25f * least * least : 0.04f);
				var peak = Math.Max(c.X, Math.Max(c.Y, c.Z));
				if (peak < 0.76f)
					return c;
				var lowered = 1 - 0.24f * 0.24f / (peak + 0.24f - 0.76f);
				return Vector3.Lerp(c * lowered / peak, new(lowered), 1 - 1 / (0.15f * (peak - lowered) + 1));
			default:
				return c;
		}
	}

	/// <summary>What a <see cref="ColorGrading"/> makes of light, before and after the curve. Written from the words of its documentation, not from the shader.</summary>
	public static Vector3 Graded(in ColorGrading grading, Tonemapping curve, Vector3 c)
	{
		var global = grading.Global;
		if (global.Hue != 0)
			c = Turned(c, global.Hue);
		var (x, y, z) = ColorBalance.Of(global.Temperature, global.Tint);
		c = Vector3.Max(x * c.X + y * c.Y + z * c.Z, Vector3.Zero);
		var mean = (c.X + c.Y + c.Z) / 3;
		static ColorGradingSection Mix(in ColorGradingSection a, in ColorGradingSection b, float t) => new()
		{
			Saturation = float.Lerp(a.Saturation, b.Saturation, t), Contrast = float.Lerp(a.Contrast, b.Contrast, t), Gamma = float.Lerp(a.Gamma, b.Gamma, t),
			Gain = float.Lerp(a.Gain, b.Gain, t), Lift = float.Lerp(a.Lift, b.Lift, t),
		};
		static float Into(float at, float edge) => Math.Clamp((at - edge + 0.1f) / 0.2f, 0, 1);
		var part = Mix(Mix(grading.Shadows, grading.Midtones, Into(mean, global.MidtonesRange.X)), grading.Highlights, Into(mean, global.MidtonesRange.Y));
		static Vector3 Saturated(Vector3 c, float by) => Vector3.Lerp(new(Vector3.Dot(c, new(0.2126f, 0.7152f, 0.0722f))), c, by);
		static float Pow(float v, float power) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), power);
		c = (Saturated(c, part.Saturation) - new Vector3(0.5f)) * part.Contrast + new Vector3(0.5f);
		c = c * part.Gain + new Vector3(part.Lift);
		c = Vector3.Max(new Vector3(Pow(c.X, 1 / part.Gamma), Pow(c.Y, 1 / part.Gamma), Pow(c.Z, 1 / part.Gamma)) * MathF.Pow(2, global.Exposure), Vector3.Zero);
		return Saturated(Tone(curve, c), global.PostSaturation);
	}

	// Around the circle of hues, by its six corners.
	private static Vector3 Turned(Vector3 c, float angle)
	{
		var (most, least) = (Math.Max(c.X, Math.Max(c.Y, c.Z)), Math.Min(c.X, Math.Min(c.Y, c.Z)));
		if (most == least)
			return c;
		var corner = most == c.X ? (c.Y - c.Z) / (most - least) : most == c.Y ? (c.Z - c.X) / (most - least) + 2 : (c.X - c.Y) / (most - least) + 4;
		corner = (corner + angle / MathF.Tau * 6) % 6;
		corner = corner < 0 ? corner + 6 : corner;
		var between = least + (most - least) * (1 - MathF.Abs(corner % 2 - 1));
		return (int)corner switch
		{
			0 => new(most, between, least), 1 => new(between, most, least), 2 => new(least, most, between),
			3 => new(least, between, most), 4 => new(between, least, most), _ => new(most, least, between),
		};
	}

	/// <summary>What a clearcoat leaves of what comes from below it, as KHR_materials_clearcoat has it.</summary>
	public static float BelowCoat(in StandardMaterial m, Vector3 n, Vector3 v) => 1 - Schlick(0.04f, 1, ToView(n, v)) * m.Clearcoat;

	// What gets through a clearcoat that takes a share: what is mirrored goes through it twice. And what it mirrors itself.
	private static Vector3 Layers(Vector3 diffuse, Vector3 specular, float taken, float shine = 0) => (diffuse + specular * (1 - taken)) * (1 - taken) + new Vector3(shine);

	private static Vector3 Ball(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 toLight, float radius, float range, Vector3 coat)
	{
		var distance = toLight.Length();
		var (l, alpha, intensity, share) = Highlight(n, v, Alpha(m), toLight, radius);
		var specular = Specular(m, n, v, l, alpha, intensity) * share;
		(l, alpha, intensity, share) = Highlight(coat, v, Alpha(m.ClearcoatPerceptualRoughness), toLight, radius);
		var (taken, shine) = Coat(m, coat, v, l, alpha, intensity);
		return Layers(Diffuse(m, n, v, toLight / distance), specular, taken, shine * share) * Falloff(distance, range);
	}

	private static (Vector3 L, float Alpha, float Intensity, float Share) Highlight(Vector3 n, Vector3 v, float alpha, Vector3 toLight, float radius)
	{
		var (distance, share, mirrored) = (toLight.Length(), 1f, Vector3.Reflect(-v, n));
		// The point of the ball that is nearest to the reflected ray.
		var beside = mirrored * MathF.Max(Vector3.Dot(toLight, mirrored), 0.0001f) - toLight;
		var l = Vector3.Normalize(toLight + beside * Saturate(radius / MathF.Max(beside.Length(), 1e-6f)));
		var wide = Saturate(alpha + radius / (2 * distance));
		var sharp = MathF.Pow(1 - alpha, 4);
		if (radius > 0)
		{
			var toL = Saturate(Vector3.Dot(n, l));
			share = Saturate(toL / MathF.Max(toL + radius * radius / (distance * distance), 1e-4f));
		}
		return (l, float.Lerp(alpha, wide, 1 - sharp), alpha / wide * (alpha / wide), share);
	}

	// What it takes from what is below it, and what it mirrors, times the cosine.
	private static (float Taken, float Shine) Coat(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 l, float alpha, float intensity)
	{
		var h = Vector3.Normalize(l + v);
		float toH = Saturate(Vector3.Dot(n, h)), a2 = alpha * alpha, lh = Saturate(Vector3.Dot(l, h));
		var d = a2 / (MathF.PI * MathF.Pow(1 - toH * toH + toH * toH * a2, 2));
		var taken = Schlick(0.04f, 1, lh) * m.Clearcoat;
		return (taken, d / (4 * lh * lh) * taken * intensity * Saturate(Vector3.Dot(n, l)));
	}

	/// <summary>To where the highlights of a wall that faces +Z are drawn out, with tangents along +X.</summary>
	public static Vector3 Along(in StandardMaterial m) => new(MathF.Cos(m.AnisotropyRotation), MathF.Sin(m.AnisotropyRotation), 0);

	// The distribution and the visibility of KHR_materials_anisotropy, as they are written there.
	private static (float D, float V) Drawn(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 l, Vector3 h, float alpha)
	{
		var t = Along(m);
		var b = Vector3.Cross(n, t);
		float at = float.Lerp(alpha, 1, m.AnisotropyStrength * m.AnisotropyStrength), toL = Saturate(Vector3.Dot(n, l)), toV = ToView(n, v);
		var stretched = MathF.Pow(Vector3.Dot(t, h) / at, 2) + MathF.Pow(Vector3.Dot(b, h) / alpha, 2) + MathF.Pow(Vector3.Dot(n, h), 2);
		float Length(Vector3 w, float up) => MathF.Sqrt(MathF.Pow(at * Vector3.Dot(t, w), 2) + MathF.Pow(alpha * Vector3.Dot(b, w), 2) + up * up);
		return (1 / (MathF.PI * at * alpha * stretched * stretched), Saturate(0.5f / (toL * Length(v, toV) + toV * Length(l, toL))));
	}

	// What is spread by the back and comes out in front.
	private static Vector3 Through(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 l)
	{
		var toL = Saturate(Vector3.Dot(-n, l));
		// From the front nothing comes through. Where the eye is too, there would be no direction between them.
		if (toL == 0)
			return Vector3.Zero;
		var f90 = 0.5f + 2 * MathF.Pow(Saturate(Vector3.Dot(l, Vector3.Normalize(l - v))), 2);
		return ThroughColor(m) * (Schlick(1, f90, toL) / MathF.PI * toL);
	}

	private static Vector3 ThroughColor(in StandardMaterial m) => Linear(m.BaseColor) * ((1 - m.Metallic) * (1 - m.SpecularTransmission) * m.DiffuseTransmission) * Left(m);

	private static Vector3 Left(in StandardMaterial m)
	{
		var (color, power) = (Linear(m.AttenuationColor), m.Thickness / m.AttenuationDistance);
		return new(MathF.Pow(color.X, power), MathF.Pow(color.Y, power), MathF.Pow(color.Z, power));
	}

	// Both times the cosine.
	private static Vector3 Diffuse(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 l)
	{
		var h = Vector3.Normalize(l + v);
		var f90 = 0.5f + 2 * Alpha(m) * MathF.Pow(Saturate(Vector3.Dot(l, h)), 2);
		var toL = Saturate(Vector3.Dot(n, l));
		return DiffuseColor(m) * (Schlick(1, f90, toL) * Schlick(1, f90, ToView(n, v)) / MathF.PI * toL);
	}

	private static Vector3 Specular(in StandardMaterial m, Vector3 n, Vector3 v, Vector3 l, float alpha, float intensity)
	{
		var h = Vector3.Normalize(l + v);
		float toL = Saturate(Vector3.Dot(n, l)), toV = ToView(n, v), toH = Saturate(Vector3.Dot(n, h)), a2 = alpha * alpha;
		var d = a2 / (MathF.PI * MathF.Pow(1 - toH * toH + toH * toH * a2, 2));
		var g = 0.5f / (toL * MathF.Sqrt(toV * toV * (1 - a2) + a2) + toV * MathF.Sqrt(toL * toL * (1 - a2) + a2));
		if (m.AnisotropyStrength > 0)
			(d, g) = Drawn(m, n, v, l, h, alpha);
		var f0 = F0(m);
		var power = MathF.Pow(1 - Saturate(Vector3.Dot(l, h)), 5);
		var f = f0 + (new Vector3(F90(f0)) - f0) * power;
		var ab = Fab(m.PerceptualRoughness, toV);
		return f * (Vector3.One + f0 * (1 / (ab.X + ab.Y) - 1)) * (d * g * intensity * toL);
	}

	private static Vector2 Fab(float roughness, float toView)
	{
		var r = roughness * new Vector4(-1, -0.0275f, -0.572f, 0.022f) + new Vector4(1, 0.0425f, 1.04f, -0.04f);
		var a = MathF.Min(r.X * r.X, MathF.Pow(2, -9.28f * toView)) * r.X + r.Y;
		return new(MathF.Max(-1.04f * a + r.Z, 0.00005f), MathF.Max(1.04f * a + r.W, 0.00005f));
	}

	private static float Alpha(in StandardMaterial m) => Alpha(m.PerceptualRoughness);
	private static float Alpha(float perceptualRoughness) => MathF.Pow(Math.Clamp(perceptualRoughness, 0.089f, 1), 2);
	private static Vector3 DiffuseColor(in StandardMaterial m) => Linear(m.BaseColor) * ((1 - m.Metallic) * (1 - m.SpecularTransmission) * (1 - m.DiffuseTransmission));
	private static Vector3 F0(in StandardMaterial m)
	{
		var reflectance = Linear(m.SpecularTint) * m.Reflectance;
		return Vector3.Lerp(0.16f * reflectance * reflectance, Linear(m.BaseColor), m.Metallic);
	}
	private static float F90(Vector3 f0) => Saturate(Vector3.Dot(f0, new(50 * 0.33f)));
	private static float ToView(Vector3 n, Vector3 v) => Math.Clamp(Vector3.Dot(n, v), 0.0001f, 1);
	private static float Schlick(float f0, float f90, float cos) => f0 + (f90 - f0) * MathF.Pow(1 - cos, 5);
	private static float Saturate(float x) => Math.Clamp(x, 0, 1);
	private static Vector3 Linear(Color color) => color.ToLinear().AsVector3();
}
