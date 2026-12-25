namespace TinyEcs.Bevy;

/// <summary>Where <see cref="EaseFunction.Steps"/> jumps, as CSS has it.</summary>
public enum JumpAt
{
	/// <summary>At the end of each step: it begins with 0 and is 1 only at the end.</summary>
	End,
	/// <summary>At the start of each step: it begins one step above 0.</summary>
	Start,
	/// <summary>At neither end: it stays at 0 and at 1 for as long as at the others.</summary>
	None,
	/// <summary>At both ends.</summary>
	Both,
}

/// <summary>
/// How something goes from 0 to 1 while the time does (bevy_math's <c>EaseFunction</c>, see also https://easings.net).
/// <c>In</c> begins slowly, <c>Out</c> ends slowly, <c>InOut</c> does both. The default is <see cref="Linear"/>.
/// <para>To go from one value to another, see <see cref="EasingCurve{T}"/>.</para>
/// </summary>
public readonly record struct EaseFunction
{
	private enum Kind : byte
	{
		Linear,
		QuadraticIn, QuadraticOut, QuadraticInOut,
		CubicIn, CubicOut, CubicInOut,
		QuarticIn, QuarticOut, QuarticInOut,
		QuinticIn, QuinticOut, QuinticInOut,
		SmoothStepIn, SmoothStepOut, SmoothStep,
		SmootherStepIn, SmootherStepOut, SmootherStep,
		SineIn, SineOut, SineInOut,
		CircularIn, CircularOut, CircularInOut,
		ExponentialIn, ExponentialOut, ExponentialInOut,
		ElasticIn, ElasticOut, ElasticInOut,
		BackIn, BackOut, BackInOut,
		BounceIn, BounceOut, BounceInOut,
		Steps, Elastic,
	}

	private readonly Kind _kind;
	private readonly JumpAt _jumpAt;
	private readonly float _parameter; // the number of steps, or omega

	private EaseFunction(Kind kind, float parameter = 0, JumpAt jumpAt = default) => (_kind, _parameter, _jumpAt) = (kind, parameter, jumpAt);

	/// <summary>Always at the same speed.</summary>
	public static EaseFunction Linear => new(Kind.Linear);

	/// <summary><c>t²</c>.</summary>
	public static EaseFunction QuadraticIn => new(Kind.QuadraticIn);
	/// <inheritdoc cref="QuadraticIn"/>
	public static EaseFunction QuadraticOut => new(Kind.QuadraticOut);
	/// <inheritdoc cref="QuadraticIn"/>
	public static EaseFunction QuadraticInOut => new(Kind.QuadraticInOut);

	/// <summary><c>t³</c>.</summary>
	public static EaseFunction CubicIn => new(Kind.CubicIn);
	/// <inheritdoc cref="CubicIn"/>
	public static EaseFunction CubicOut => new(Kind.CubicOut);
	/// <inheritdoc cref="CubicIn"/>
	public static EaseFunction CubicInOut => new(Kind.CubicInOut);

	/// <summary><c>t⁴</c>.</summary>
	public static EaseFunction QuarticIn => new(Kind.QuarticIn);
	/// <inheritdoc cref="QuarticIn"/>
	public static EaseFunction QuarticOut => new(Kind.QuarticOut);
	/// <inheritdoc cref="QuarticIn"/>
	public static EaseFunction QuarticInOut => new(Kind.QuarticInOut);

	/// <summary><c>t⁵</c>.</summary>
	public static EaseFunction QuinticIn => new(Kind.QuinticIn);
	/// <inheritdoc cref="QuinticIn"/>
	public static EaseFunction QuinticOut => new(Kind.QuinticOut);
	/// <inheritdoc cref="QuinticIn"/>
	public static EaseFunction QuinticInOut => new(Kind.QuinticInOut);

	/// <summary>The first half of <see cref="SmoothStep"/>.</summary>
	public static EaseFunction SmoothStepIn => new(Kind.SmoothStepIn);
	/// <summary>The second half of <see cref="SmoothStep"/>.</summary>
	public static EaseFunction SmoothStepOut => new(Kind.SmoothStepOut);
	/// <summary><c>3t² - 2t³</c>: its speed is 0 at both ends.</summary>
	public static EaseFunction SmoothStep => new(Kind.SmoothStep);

	/// <summary>The first half of <see cref="SmootherStep"/>.</summary>
	public static EaseFunction SmootherStepIn => new(Kind.SmootherStepIn);
	/// <summary>The second half of <see cref="SmootherStep"/>.</summary>
	public static EaseFunction SmootherStepOut => new(Kind.SmootherStepOut);
	/// <summary><c>6t⁵ - 15t⁴ + 10t³</c>: its speed and its acceleration are 0 at both ends.</summary>
	public static EaseFunction SmootherStep => new(Kind.SmootherStep);

	/// <summary>A quarter of a sine wave.</summary>
	public static EaseFunction SineIn => new(Kind.SineIn);
	/// <inheritdoc cref="SineIn"/>
	public static EaseFunction SineOut => new(Kind.SineOut);
	/// <summary>Half a sine wave.</summary>
	public static EaseFunction SineInOut => new(Kind.SineInOut);

	/// <summary>A quarter of a circle.</summary>
	public static EaseFunction CircularIn => new(Kind.CircularIn);
	/// <inheritdoc cref="CircularIn"/>
	public static EaseFunction CircularOut => new(Kind.CircularOut);
	/// <summary>Two quarters of a circle.</summary>
	public static EaseFunction CircularInOut => new(Kind.CircularInOut);

	/// <summary>About <c>2^(10t - 10)</c>, moved so that it begins at 0.</summary>
	public static EaseFunction ExponentialIn => new(Kind.ExponentialIn);
	/// <inheritdoc cref="ExponentialIn"/>
	public static EaseFunction ExponentialOut => new(Kind.ExponentialOut);
	/// <inheritdoc cref="ExponentialIn"/>
	public static EaseFunction ExponentialInOut => new(Kind.ExponentialInOut);

	/// <summary>Swings as a spring does, below 0 and above 1.</summary>
	public static EaseFunction ElasticIn => new(Kind.ElasticIn);
	/// <inheritdoc cref="ElasticIn"/>
	public static EaseFunction ElasticOut => new(Kind.ElasticOut);
	/// <inheritdoc cref="ElasticIn"/>
	public static EaseFunction ElasticInOut => new(Kind.ElasticInOut);

	/// <summary>Goes a little too far, below 0 at the start or above 1 at the end.</summary>
	public static EaseFunction BackIn => new(Kind.BackIn);
	/// <inheritdoc cref="BackIn"/>
	public static EaseFunction BackOut => new(Kind.BackOut);
	/// <inheritdoc cref="BackIn"/>
	public static EaseFunction BackInOut => new(Kind.BackInOut);

	/// <summary>Bounces as a ball does.</summary>
	public static EaseFunction BounceIn => new(Kind.BounceIn);
	/// <inheritdoc cref="BounceIn"/>
	public static EaseFunction BounceOut => new(Kind.BounceOut);
	/// <inheritdoc cref="BounceIn"/>
	public static EaseFunction BounceInOut => new(Kind.BounceInOut);

	/// <summary>In <paramref name="count"/> steps of the same length.</summary>
	public static EaseFunction Steps(int count, JumpAt jumpAt = JumpAt.End)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
		return new(Kind.Steps, count, jumpAt);
	}

	/// <summary>A spring that swings <paramref name="omega"/> radians, which is not 0.</summary>
	public static EaseFunction Elastic(float omega)
	{
		if (!float.IsFinite(omega) || omega == 0)
			throw new ArgumentOutOfRangeException(nameof(omega), omega, "It has to be finite, and not 0.");
		return new(Kind.Elastic, omega);
	}

	/// <summary>
	/// Its value at <paramref name="t"/>, which is limited to 0..1 (Bevy's <c>sample_clamped</c>). It is 0 at 0 and 1 at 1,
	/// but for <see cref="Steps"/> that jump there; <c>Elastic</c> and <c>Back</c> leave 0..1 in between.
	/// </summary>
	public float Sample(float t)
	{
		t = t > 0 ? MathF.Min(t, 1) : 0; // NaN too
		return _kind switch
		{
			Kind.QuadraticIn => t * t,
			Kind.QuadraticOut => 1 - Power(1 - t, 2),
			Kind.QuadraticInOut => PowerInOut(t, 2),
			Kind.CubicIn => t * t * t,
			Kind.CubicOut => 1 - Power(1 - t, 3),
			Kind.CubicInOut => PowerInOut(t, 3),
			Kind.QuarticIn => Power(t, 4),
			Kind.QuarticOut => 1 - Power(1 - t, 4),
			Kind.QuarticInOut => PowerInOut(t, 4),
			Kind.QuinticIn => Power(t, 5),
			Kind.QuinticOut => 1 - Power(1 - t, 5),
			Kind.QuinticInOut => PowerInOut(t, 5),
			Kind.SmoothStepIn => (1.5f - 0.5f * t) * t * t,
			Kind.SmoothStepOut => (1.5f - 0.5f * t * t) * t,
			Kind.SmoothStep => (3 - 2 * t) * t * t,
			Kind.SmootherStepIn => (2.5f + (-1.875f + 0.375f * t) * t) * t * t * t,
			Kind.SmootherStepOut => (1.875f + (-1.25f + 0.375f * t * t) * t * t) * t,
			Kind.SmootherStep => (10 + (-15 + 6 * t) * t) * t * t * t,
			Kind.SineIn => 1 - MathF.Cos(t * MathF.PI / 2),
			Kind.SineOut => MathF.Sin(t * MathF.PI / 2),
			Kind.SineInOut => (1 - MathF.Cos(t * MathF.PI)) / 2,
			Kind.CircularIn => CircularInAt(t),
			Kind.CircularOut => 1 - CircularInAt(1 - t),
			Kind.CircularInOut => t < 0.5f ? CircularInAt(2 * t) / 2 : 1 - CircularInAt(2 - 2 * t) / 2,
			Kind.ExponentialIn => ExponentialInAt(t),
			Kind.ExponentialOut => 1 - ExponentialInAt(1 - t),
			Kind.ExponentialInOut => t < 0.5f ? ExponentialInAt(2 * t) / 2 : 1 - ExponentialInAt(2 - 2 * t) / 2,
			Kind.ElasticIn => ElasticInAt(t),
			Kind.ElasticOut => 1 - ElasticInAt(1 - t),
			Kind.ElasticInOut => t < 0.5f ? ElasticHalf(t) : 1 - ElasticHalf(1 - t),
			Kind.BackIn => BackInAt(t, 1.70158f),
			Kind.BackOut => 1 - BackInAt(1 - t, 1.70158f),
			Kind.BackInOut => t < 0.5f ? BackInAt(2 * t, 1.70158f * 1.525f) / 2 : 1 - BackInAt(2 - 2 * t, 1.70158f * 1.525f) / 2,
			Kind.BounceIn => 1 - BounceOutAt(1 - t),
			Kind.BounceOut => BounceOutAt(t),
			Kind.BounceInOut => t < 0.5f ? (1 - BounceOutAt(1 - 2 * t)) / 2 : (1 + BounceOutAt(2 * t - 1)) / 2,
			Kind.Steps => StepsAt(t),
			Kind.Elastic => 1 - (1 - t) * (1 - t) * (2 * MathF.Sin(_parameter * t) / _parameter + MathF.Cos(_parameter * t)),
			_ => t,
		};
	}

	private static float Power(float t, int n)
	{
		var result = t;
		for (var i = 1; i < n; i++)
			result *= t;
		return result;
	}

	private static float PowerInOut(float t, int n) => t < 0.5f ? Power(2 * t, n) / 2 : 1 - Power(2 - 2 * t, n) / 2;

	private static float CircularInAt(float t) => 1 - MathF.Sqrt(1 - t * t);

	// 2^(10t) from 1 to 1024, moved and scaled to 0..1.
	private static float ExponentialInAt(float t) => (MathF.Pow(2, 10 * t) - 1) / 1023;

	// At the ends the formulas of the two miss by 1/2000: Bevy leaves it so, here it arrives.
	private static float ElasticInAt(float t)
		=> t is 0 or 1 ? t : -MathF.Pow(2, 10 * t - 10) * MathF.Sin((10 * t - 10.75f) * (2 * MathF.PI / 3));

	private static float ElasticHalf(float t)
		=> t is 0 ? 0 : -MathF.Pow(2, 20 * t - 10) * MathF.Sin((20 * t - 11.125f) * (2 * MathF.PI / 4.5f)) / 2;

	private static float BackInAt(float t, float over) => t * t * ((over + 1) * t - over);

	private static float BounceOutAt(float t) => t switch
	{
		< 4 / 11f => 121 / 16f * t * t,
		< 8 / 11f => 363 / 40f * t * t - 99 / 10f * t + 17 / 5f,
		< 9 / 10f => 4356 / 361f * t * t - 35442 / 1805f * t + 16061 / 1805f,
		_ => 54 / 5f * t * t - 513 / 25f * t + 268 / 25f,
	};

	private float StepsAt(float t)
	{
		var (above, more) = _jumpAt switch
		{
			JumpAt.Start => (1, 0),
			JumpAt.None => (0, -1),
			JumpAt.Both => (1, 1),
			_ => (0, 0),
		};
		return Math.Clamp((MathF.Floor(t * _parameter) + above) / MathF.Max(_parameter + more, 1), 0, 1);
	}
}
