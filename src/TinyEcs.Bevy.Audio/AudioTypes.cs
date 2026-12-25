using System.Text.Json.Serialization;
using TinyEcs.Bevy.Scene;

namespace TinyEcs.Bevy.Audio;

/// <summary>Lets a <see cref="DynamicWorld"/> have the components of sounds.</summary>
public static class AudioTypes
{
	/// <summary>
	/// Registers <see cref="AudioPlayer"/>, <see cref="PlaybackSettings"/> and <see cref="SpatialListener"/>, with their own names, and the resources <see cref="GlobalVolume"/> and
	/// <see cref="DefaultSpatialScale"/>. A sound that is spawned begins anew. It needs no <see cref="AudioPlugin"/>.
	/// </summary>
	public static App RegisterAudioTypes(this App app)
	{
		var json = AudioJson.Default;
		app.RegisterAssetType<AudioSource>();
		app.RegisterConverter(json.VolumeData, (Volume v) => new(v._value, v._decibels), v => v.IsDecibels ? Volume.Decibels(v.Value) : Volume.Linear(v.Value));
		return app
			.RegisterType(nameof(AudioPlayer), json.AudioPlayer)
			.RegisterType(nameof(PlaybackSettings), json.PlaybackSettings)
			.RegisterType(nameof(SpatialListener), json.SpatialListener)
			.RegisterResourceType(nameof(GlobalVolume), json.GlobalVolume)
			.RegisterResourceType(nameof(DefaultSpatialScale), json.DefaultSpatialScale);
	}
}

/// <summary>What a <see cref="Volume"/> is written as.</summary>
internal record struct VolumeData(float Value, bool IsDecibels);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(VolumeData))]
[JsonSerializable(typeof(AudioPlayer))]
[JsonSerializable(typeof(PlaybackSettings))]
[JsonSerializable(typeof(SpatialListener))]
[JsonSerializable(typeof(GlobalVolume))]
[JsonSerializable(typeof(DefaultSpatialScale))]
internal sealed partial class AudioJson : JsonSerializerContext;
