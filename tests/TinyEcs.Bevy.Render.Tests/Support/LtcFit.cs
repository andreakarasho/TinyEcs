using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// Finds what <c>RectLights.Fit</c> has: the linear transform of a cosine that is nearest to what GGX mirrors, as "Real-Time Polygonal-Light Shading with Linearly Transformed Cosines" by Heitz, Dupuy, Hill and Neubelt says.
/// All around a normal of +Z, and with V in the plane of X and Z.
/// </summary>
internal static class LtcFit
{
	private const int Samples = 32;

	/// <summary>What a surface with a roughness of <paramref name="a"/>, the square of the perceptual one, mirrors of L to V, times the cosine and without Fresnel.</summary>
	public static double Ggx(double a, Vector3 v, Vector3 l)
	{
		if (l.Z <= 0)
			return 0;
		var h = Vector3.Normalize(v + l);
		double a2 = a * a, d = (double)h.Z * h.Z * (a2 - 1) + 1, nv = v.Z, nl = l.Z;
		var seen = 0.5 / (nl * Math.Sqrt(nv * nv * (1 - a2) + a2) + nv * Math.Sqrt(nl * nl * (1 - a2) + a2));
		return a2 / (Math.PI * d * d) * seen * nl;
	}

	/// <summary>All that is mirrored, and its mean direction.</summary>
	public static (double All, Vector3 Mean) MeanOf(double a, Vector3 v)
	{
		const int Count = 64;
		var (all, mean) = (0.0, Vector3.Zero);
		for (var i = 0; i < Count * Count; i++)
		{
			var l = Mirrored(a, v, (i / Count + 0.5) / Count, (i % Count + 0.5) / Count);
			if (l.Z <= 0)
				continue;
			var weight = Ggx(a, v, l) / Chance(a, v, l);
			all += weight;
			mean += (float)weight * l;
		}
		return (all / (Count * Count), Vector3.Normalize(mean with { Y = 0 }));
	}

	/// <param name="roughness">The perceptual one.</param>
	/// <param name="cosine">Of the angle between V and the normal.</param>
	/// <param name="start">The result for a neighbour.</param>
	/// <returns>How wide it is along X and Y over the roughness, how much it leans, and the angle of its middle.</returns>
	public static Vector4 Fit(double roughness, double cosine, Vector4 start)
	{
		var a = roughness * roughness;
		var v = new Vector3((float)Math.Sqrt(1 - cosine * cosine), 0, (float)cosine);
		var (all, z) = MeanOf(a, v);
		var isRound = cosine > 0.9999;
		if (isRound)
			z = Vector3.UnitZ;
		var angle = Math.Atan2(z.X, z.Z);
		var best = Minimize(p => p[0] < 0.01 || p[1] < 0.01 ? 1e30 : Error(a, v, new(angle, p[0] * a, (isRound ? p[0] : p[1]) * a, isRound ? 0 : p[2]), all), [start.X, start.Y, start.Z]);
		return isRound ? new((float)best[0], (float)best[0], 0, 0) : new((float)best[0], (float)best[1], (float)best[2], (float)angle);
	}

	// Turned by the angle in the plane of X and Z, times (m11 0 m13; 0 m22 0; 0 0 1).
	private readonly struct Bent(double angle, double m11, double m22, double m13)
	{
		private readonly double _sin = Math.Sin(angle), _cos = Math.Cos(angle);

		public Vector3 Bend(double x, double y, double z)
		{
			var (u, w) = (m11 * x + m13 * z, z);
			return Vector3.Normalize(new((float)(_cos * u + _sin * w), (float)(m22 * y), (float)(_cos * w - _sin * u)));
		}

		/// <summary>The bent cosine.</summary>
		public double At(Vector3 l)
		{
			var w = _sin * l.X + _cos * l.Z;
			var (x, y) = ((_cos * l.X - _sin * l.Z - m13 * w) / m11, l.Y / m22);
			var length = Math.Sqrt(x * x + y * y + w * w);
			return Math.Max(w / length, 0) / Math.PI / (m11 * m22 * length * length * length);
		}
	}

	private static double Error(double a, Vector3 v, Bent bent, double all)
	{
		var sum = 0.0;
		for (var i = 0; i < Samples * Samples; i++)
		{
			double u1 = (i / Samples + 0.5) / Samples, u2 = (i % Samples + 0.5) / Samples, r = Math.Sqrt(u2);
			sum += Of(bent.Bend(r * Math.Cos(Math.Tau * u1), r * Math.Sin(Math.Tau * u1), Math.Sqrt(1 - u2))) + Of(Mirrored(a, v, u1, u2));
		}
		return sum / (Samples * Samples);

		double Of(Vector3 l)
		{
			var (it, chance) = (bent.At(l), Chance(a, v, l));
			var off = Math.Abs(Ggx(a, v, l) / all - it);
			return it + chance > 0 ? off * off * off / (it + chance) : 0;
		}
	}

	// A direction as GGX has them, and how likely it is.
	private static Vector3 Mirrored(double a, Vector3 v, double u1, double u2)
	{
		var r = a * Math.Sqrt(u2 / (1 - u2));
		var h = Vector3.Normalize(new((float)(r * Math.Cos(Math.Tau * u1)), (float)(r * Math.Sin(Math.Tau * u1)), 1));
		return 2 * Vector3.Dot(v, h) * h - v;
	}

	private static double Chance(double a, Vector3 v, Vector3 l)
	{
		var h = Vector3.Normalize(v + l);
		double a2 = a * a, d = (double)h.Z * h.Z * (a2 - 1) + 1;
		return a2 / (Math.PI * d * d) * h.Z / (4 * Vector3.Dot(v, h));
	}

	// Nelder and Mead.
	private static double[] Minimize(Func<double[], double> f, double[] start)
	{
		List<(double F, double[] P)> points = [(f(start), start)];
		for (var i = 0; i < 3; i++)
		{
			double[] p = [.. start];
			p[i] += i < 2 ? 0.1 * p[i] : 0.05;
			points.Add((f(p), p));
		}
		for (var n = 0; n < 200; n++)
		{
			points.Sort((a, b) => a.F.CompareTo(b.F));
			if (points[3].F - points[0].F <= 1e-7 * points[0].F)
				break;
			var middle = Enumerable.Range(0, 3).Select(i => (points[0].P[i] + points[1].P[i] + points[2].P[i]) / 3).ToArray();
			(double F, double[] P) Towards(double t)
			{
				double[] p = [.. middle.Zip(points[3].P, (m, w) => m + t * (w - m))];
				return (f(p), p);
			}
			var across = Towards(-1);
			if (across.F < points[0].F)
			{
				var farther = Towards(-2);
				points[3] = farther.F < across.F ? farther : across;
			}
			else if (across.F < points[2].F)
			{
				points[3] = across;
			}
			else
			{
				var nearer = Towards(across.F < points[3].F ? -0.5 : 0.5);
				if (nearer.F < Math.Min(across.F, points[3].F))
				{
					points[3] = nearer;
					continue;
				}
				for (var k = 1; k < 4; k++)
				{
					double[] p = [.. points[k].P.Zip(points[0].P, (a, b) => (a + b) / 2)];
					points[k] = (f(p), p);
				}
			}
		}
		return points.MinBy(point => point.F).P;
	}
}
