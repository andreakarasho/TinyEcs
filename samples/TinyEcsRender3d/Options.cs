using System.Globalization;

namespace TinyEcsRender3d;

/// <summary>The arguments of the program.</summary>
readonly record struct Options(int Frames, string? Screenshot, float Scale, string? Model)
{
	public const string Usage = """
		Usage: TinyEcsRender3d [--frames N] [--screenshot PATH [--scale S]] [--model PATH]
		  --frames N         stops after N frames; 120 with --screenshot unless given. Closed before that, it exits with 1
		  --screenshot PATH  draws into an image instead of the window, and writes its last frame as PNG
		  --scale S          the picture as a window has it on a display scaled by S, 0.25 to 4
		  --model PATH       shows a glTF model too, .gltf or .glb, scaled to 2 metres
		Keys: W A S D to fly, Q and E down and up, Shift faster, the right mouse button to look around
		""";

	/// <summary>Null when an argument is <paramref name="wrong"/>.</summary>
	public static Options? Parse(string[] args, out string wrong)
	{
		int? frames = null;
		string? screenshot = null, model = null;
		float? scale = null;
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

		wrong = scale is not null && screenshot is null ? "--scale needs --screenshot" : "";
		return wrong is "" ? new(frames ?? (screenshot is null ? int.MaxValue : 120), screenshot, scale ?? 1, model) : null;
	}
}
