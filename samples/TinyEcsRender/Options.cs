using System.Globalization;

namespace TinyEcsRender;

/// <summary>The arguments of the program.</summary>
readonly record struct Options(int Frames, int? Stress, string? Screenshot, float Scale)
{
	public const string Usage = """
		Usage: TinyEcsRender [--frames N] [--stress N] [--screenshot PATH [--scale S]]
		  --frames N         stops after N frames; 120 with --screenshot unless given. Closed before that, it exits with 1
		  --stress N         N moving sprites instead of the scene, without vertical sync; prints how long the frames took
		  --screenshot PATH  draws into an image instead of the window, and writes its last frame as PNG
		  --scale S          the picture as a window has it on a display scaled by S, 0.25 to 4
		""";

	/// <summary>Null when an argument is <paramref name="wrong"/>.</summary>
	public static Options? Parse(string[] args, out string wrong)
	{
		int? frames = null, stress = null;
		string? screenshot = null;
		float? scale = null;
		for (var i = 0; i < args.Length; i += 2)
		{
			var name = args[i];
			if (name is not ("--frames" or "--stress" or "--screenshot" or "--scale"))
			{
				wrong = $"Unknown option: {name}";
				return null;
			}

			var value = args.ElementAtOrDefault(i + 1) ?? "";
			var isCount = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0;
			var good = name switch
			{
				"--frames" => isCount && (frames = count) is not null,
				"--stress" => isCount && (stress = count) is not null,
				"--screenshot" => value is not "" && !value.StartsWith("--") && (screenshot = value) is not null,
				_ => float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s) && s is >= 0.25f and <= 4 && (scale = s) is not null,
			};
			if (!good)
			{
				wrong = $"{name} needs {(name switch { "--screenshot" => "a path", "--scale" => "a number from 0.25 to 4", _ => "a whole number above 0" })}, not '{value}'";
				return null;
			}
		}

		wrong = scale is not null && screenshot is null ? "--scale needs --screenshot" : "";
		return wrong is "" ? new(frames ?? (screenshot is null ? int.MaxValue : 120), stress, screenshot, scale ?? 1) : null;
	}
}
