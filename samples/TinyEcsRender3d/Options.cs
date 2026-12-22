using System.Globalization;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>The arguments of the program.</summary>
readonly record struct Options(int Frames, int? Stress, string? Screenshot, float Scale, string? Model, Tonemapping? Tonemapping)
{
	public const string Usage = """
		Usage: TinyEcsRender3d [--frames N] [--stress N [--tonemapping NAME]] [--screenshot PATH [--scale S]] [--model PATH]
		  --frames N         stops after N frames; 120 with --screenshot unless given. Closed before that, it exits with 1
		  --stress N         N turning cubes in the light of a sun and 16 lamps instead of the scene, without vertical sync; prints how long the frames took
		  --tonemapping NAME the tone curve of the cubes, such as ReinhardLuminance, to compare what they cost
		  --screenshot PATH  draws into an image instead of the window, and writes its last frame as PNG: the same one each time
		  --scale S          the picture as a window has it on a display scaled by S, 0.25 to 4
		  --model PATH       shows a glTF model too, .gltf or .glb, scaled to 2 metres
		Keys: W A S D to fly, Q and E down and up, Shift faster, the right mouse button to look around
		""";

	/// <summary>Null when an argument is <paramref name="wrong"/>.</summary>
	public static Options? Parse(string[] args, out string wrong)
	{
		int? frames = null, stress = null;
		string? screenshot = null, model = null;
		float? scale = null;
		Tonemapping? tonemapping = null;
		for (var i = 0; i < args.Length; i += 2)
		{
			var value = args.ElementAtOrDefault(i + 1) ?? "";
			string? needs = null;
			switch (args[i])
			{
				case "--frames":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0)
						frames = count;
					else
						needs = "a whole number above 0";
					break;
				case "--stress":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var cubes) && cubes > 0)
						stress = cubes;
					else
						needs = "a whole number above 0";
					break;
				case "--screenshot":
					if (value is not "" && !value.StartsWith("--"))
						screenshot = value;
					else
						needs = "a path";
					break;
				case "--model":
					if (value is not "" && !value.StartsWith("--"))
						model = value;
					else
						needs = "a path";
					break;
				case "--tonemapping":
					if (Enum.TryParse(value, out Tonemapping curve) && Enum.IsDefined(curve))
						tonemapping = curve;
					else
						needs = $"one of {string.Join(", ", Enum.GetNames<Tonemapping>())}";
					break;
				case "--scale":
					if (float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) && s is >= 0.25f and <= 4)
						scale = s;
					else
						needs = "a number from 0.25 to 4";
					break;
				default:
					wrong = $"Unknown option: {args[i]}";
					return null;
			}
			if (needs is not null)
			{
				wrong = $"{args[i]} needs {needs}, not '{value}'";
				return null;
			}
		}

		wrong = scale is not null && screenshot is null ? "--scale needs --screenshot" : stress is not null && model is not null ? "--stress shows no --model"
			: tonemapping is not null && stress is null ? "--tonemapping needs --stress" : "";
		return wrong is "" ? new(frames ?? (screenshot is null ? int.MaxValue : 120), stress, screenshot, scale ?? 1, model, tonemapping) : null;
	}
}
