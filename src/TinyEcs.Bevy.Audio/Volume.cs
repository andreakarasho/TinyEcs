namespace TinyEcs.Bevy.Audio;

/// <summary>How loud a sound is, as a factor or in decibels. The default value is silent.</summary>
public readonly struct Volume : IEquatable<Volume>, IComparable<Volume>
{
	internal readonly float _value;
	internal readonly bool _decibels;

	private Volume(float value, bool decibels) => (_value, _decibels) = (value, decibels);

	/// <summary>A factor: 1 leaves the sound as it is, 0 is silence. The sign does not count.</summary>
	public static Volume Linear(float value) => new(value, false);

	/// <summary>Decibels: 0 leaves the sound as it is, -6 is about half, and 6 about twice the factor.</summary>
	public static Volume Decibels(float value) => new(value, true);

	/// <summary>No sound.</summary>
	public static Volume Silent => default;

	/// <summary>The factor, never negative.</summary>
	public float ToLinear() => _decibels ? DecibelsToLinear(_value) : MathF.Abs(_value);

	/// <summary>The decibels; negative infinity when silent.</summary>
	public float ToDecibels() => _decibels ? _value : LinearToDecibels(_value);

	/// <summary>Louder by a part of itself: 100 doubles the factor.</summary>
	public Volume IncreaseByPercentage(float percentage) => ScaleToFactor(1 + percentage / 100);

	/// <summary>Quieter by a part of itself: 100, and more, is silent.</summary>
	public Volume DecreaseByPercentage(float percentage) => ScaleToFactor(1 - Math.Clamp(percentage / 100, 0, 1));

	/// <summary>The factor times another one.</summary>
	public Volume ScaleToFactor(float factor) => Linear(ToLinear() * factor);

	/// <summary>Between this, at 0, and <paramref name="target"/>, at 1, in even steps of the factor.</summary>
	public Volume FadeTowards(Volume target, float factor)
	{
		var from = ToLinear();
		return Linear(from + (target.ToLinear() - from) * Math.Clamp(factor, 0, 1));
	}

	/// <summary>One volume on top of another: factors are multiplied, decibels added. The result is of the kind of <paramref name="a"/>.</summary>
	public static Volume operator *(Volume a, Volume b)
		=> a._decibels ? Decibels(a._value + b.ToDecibels()) : Linear(a._value * (b._decibels ? b.ToLinear() : b._value));

	/// <summary>Takes one volume off another. The result is of the kind of <paramref name="a"/>.</summary>
	public static Volume operator /(Volume a, Volume b)
		=> a._decibels ? Decibels(a._value - b.ToDecibels()) : Linear(a._value / (b._decibels ? b.ToLinear() : b._value));

	/// <summary>Whether both are as loud.</summary>
	public static bool operator ==(Volume a, Volume b) => a.Equals(b);
	/// <summary>Whether one is louder.</summary>
	public static bool operator !=(Volume a, Volume b) => !a.Equals(b);
	/// <summary>Whether the first is quieter.</summary>
	public static bool operator <(Volume a, Volume b) => a.CompareTo(b) < 0;
	/// <summary>Whether the first is louder.</summary>
	public static bool operator >(Volume a, Volume b) => a.CompareTo(b) > 0;
	/// <summary>Whether the first is no louder.</summary>
	public static bool operator <=(Volume a, Volume b) => a.CompareTo(b) <= 0;
	/// <summary>Whether the first is no quieter.</summary>
	public static bool operator >=(Volume a, Volume b) => a.CompareTo(b) >= 0;

	/// <inheritdoc/>
	public int CompareTo(Volume other)
		=> _decibels || other._decibels ? ToDecibels().CompareTo(other.ToDecibels()) : ToLinear().CompareTo(other.ToLinear());

	/// <inheritdoc/>
	public bool Equals(Volume other) => CompareTo(other) == 0;

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is Volume other && Equals(other);

	/// <inheritdoc/>
	public override int GetHashCode() => ToDecibels().GetHashCode();

	/// <inheritdoc/>
	public override string ToString() => _decibels ? $"{_value} dB" : $"{_value}";

	private static float DecibelsToLinear(float decibels) => MathF.Pow(10, decibels / 20);

	private static float LinearToDecibels(float linear) => 20 * MathF.Log10(MathF.Abs(linear));
}

/// <summary>Resource: what the volume of every sound is multiplied by when it starts. Sounds that play already keep theirs.</summary>
public struct GlobalVolume
{
	/// <summary>1 by default.</summary>
	public Volume Volume;

	/// <summary>Full volume.</summary>
	public GlobalVolume() => Volume = Volume.Linear(1);

	/// <summary>A volume of your own.</summary>
	public GlobalVolume(Volume volume) => Volume = volume;
}
