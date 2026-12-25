using System.Globalization;
using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>The arguments of the program.</summary>
readonly record struct Options(int Frames, int? Stress, string? Screenshot, float Scale, string? Model, Tonemapping? Tonemapping, string? Sky, Effects Effects, Vector2 Size, int Lights, float Range, bool Still, int Meshes, int Materials, int Characters, bool Faces, bool Gizmos, bool City, int Detail, float? Sun)
{
	// What the scene has on without --effects.
	private const Effects OfTheScene = Effects.Sky | Effects.Light | Effects.Fog | Effects.Bloom | Effects.Fxaa;

	public const string Usage = """
		Usage: TinyEcsRender3d [--frames N] [--stress N [--meshes N] [--materials N] [--detail N] [--characters N [--faces]] [--tonemapping NAME] [--lights N] [--range R] [--still] [--city] [--occlusion]] [--screenshot PATH [--scale S]] [--model PATH] [--sky PATH] [--effects LIST] [--size WxH] [--sun DEGREES] [--gizmos]
		  --frames N         stops after N frames; 120 with --screenshot unless given. Closed before that, it exits with 1
		  --stress N         N turning cubes in the light of a sun and 16 lamps instead of the scene, without vertical sync; prints how long the frames
		                     and their steps took, and with --screenshot how long the GPU was still busy after the CPU
		  --meshes N         how many different meshes the cubes of --stress have, shared among them in turn; 1 unless given
		  --materials N      how many materials they are painted with; 10 unless given
		  --detail N         each side of a cube has N times N squares instead of one, up to 100
		  --characters N     as many walking figures of 24 joints between the cubes of --stress; none unless given
		  --faces            with --characters: each has a face of 52 expressions, moved by a clip
		  --lights N         of the lamps of --stress; 16 unless given. More than 16 are each dimmer, to give as much light together
		  --range R          how far each of them reaches, in metres; 20 unless given
		  --still            the cubes do not turn, and the figures stand
		  --city             the cubes of --stress are houses along streets, and the camera stands in one of these
		  --occlusion        with --stress: the camera does not draw what is hidden, as with --effects occlusion
		  --tonemapping NAME the tone curve of the cubes, such as ReinhardLuminance, to compare what they cost
		  --screenshot PATH  draws into an image instead of the window, and writes its last frame as PNG: the same one each time
		  --scale S          the picture as a window has it on a display scaled by S, 0.25 to 4
		  --model PATH       shows a glTF model too, .gltf or .glb, scaled to 2 metres, and plays its first animation; the key N goes to the next
		  --sky PATH         a panorama for the sky and its light, twice as wide as high: best a .hdr file. With --stress it is shown too, without --effects
		  --effects LIST     what is on: some of sky,light,fog,bloom,fxaa,ssao,taa,motion-blur,dof,air,shafts,rect,probes,
		                     ssr,grading,auto-exposure,decals,oit,lens,smaa,sharp,occlusion,fade, or all, or none, as --stress has; the first five unless given. With fxaa, smaa, ssao, taa, ssr or oit
		                     there is no MSAA. A --sky needs sky or light. air is an atmosphere in place of the picture of the sky, shafts are of light through planks in haze, rect is a panel that
		                     shines on the figure, and probes give the metal balls and what is left of them a room of their own; --stress has nothing of the last three to show
		  --sun DEGREES      how high the sun stands, 0 to 90, behind the scene instead of beside it: 2 with air is a sunset. Not with --stress
		  --size WxH         of the window, 1280x720 unless given; times S, a side has 1 to 16384 pixels
		  --gizmos           the box of everything, and the axes of what turns, as with the key G
		Keys: W A S D to fly, Q and E down and up, the left Shift faster, the right mouse button or M to look around, the wheel for the speed, Up and Down to choose an effect and Enter to turn it on and off, 1 to 9, 0, T, R and P for the first 13 of them, G the gizmos, L the edges of all triangles, F11 full screen, F10 a second window
		""";

	/// <summary>Null when an argument is <paramref name="wrong"/>.</summary>
	public static Options? Parse(string[] args, out string wrong)
	{
		int? frames = null, stress = null, lights = null, meshes = null, materials = null, characters = null, detail = null;
		float? range = null, sun = null;
		var (still, faces, gizmos, city, occlusion) = (false, false, false, false, false);
		string? screenshot = null, model = null, sky = null;
		float? scale = null;
		Tonemapping? tonemapping = null;
		Effects? effects = null;
		Vector2? size = null;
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
				case "--meshes":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var shapes) && shapes > 0)
						meshes = shapes;
					else
						needs = "a whole number above 0";
					break;
				case "--materials":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var paints) && paints > 0)
						materials = paints;
					else
						needs = "a whole number above 0";
					break;
				case "--detail":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var squares) && squares is > 0 and <= 100)
						detail = squares;
					else
						needs = "a whole number from 1 to 100";
					break;
				case "--characters":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var figures) && figures > 0)
						characters = figures;
					else
						needs = "a whole number above 0";
					break;
				case "--lights":
					if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var lamps))
						lights = lamps;
					else
						needs = "a whole number";
					break;
				case "--range":
					if (float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var metres) && metres > 0 && float.IsFinite(metres))
						range = metres;
					else
						needs = "a number above 0";
					break;
				case "--sun":
					if (float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var degrees) && degrees is >= 0 and <= 90)
						sun = degrees;
					else
						needs = "a number from 0 to 90";
					break;
				case "--still":
					still = true;
					i--; // It takes no value.
					break;
				case "--faces":
					faces = true;
					i--;
					break;
				case "--city":
					city = true;
					i--;
					break;
				case "--occlusion":
					occlusion = true;
					i--;
					break;
				case "--gizmos":
					gizmos = true;
					i--;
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
				case "--sky":
					if (value is not "" && !value.StartsWith("--"))
						sky = value;
					else
						needs = "a path";
					break;
				case "--effects":
					// As numbers they would be taken too.
					if (!value.Any(char.IsAsciiDigit) && Enum.TryParse(value.Replace("-", ""), ignoreCase: true, out Effects some))
						effects = some;
					else
						needs = "some of sky,light,fog,bloom,fxaa,ssao,taa,motion-blur,dof,air,shafts,rect,probes,ssr,grading,auto-exposure,decals,oit,lens,smaa,sharp,occlusion,fade, or all or none";
					break;
				case "--size":
					if (value.Split('x') is [var w, var h] && int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out var width) && width > 0
						&& int.TryParse(h, NumberStyles.None, CultureInfo.InvariantCulture, out var height) && height > 0)
						size = new(width, height);
					else
						needs = "a size such as 1920x1080";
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

		var on = effects ?? (stress is null ? OfTheScene : sky is null ? Effects.None : Effects.Sky | Effects.Light);
		on |= occlusion ? Effects.Occlusion : 0;
		var picture = (size ??= new(1280, 720)) * (scale ?? 1);
		wrong = scale is not null && screenshot is null ? "--scale needs --screenshot" : stress is not null && model is not null ? "--stress shows no --model"
			: stress is not null && sun is not null ? "--stress has a --sun of its own"
			: tonemapping is not null && stress is null ? "--tonemapping needs --stress"
			: meshes is not null && stress is null ? "--meshes needs --stress" : materials is not null && stress is null ? "--materials needs --stress" : detail is not null && stress is null ? "--detail needs --stress"
			: characters is not null && stress is null ? "--characters needs --stress" : faces && characters is null ? "--faces needs --characters"
			: lights is not null && stress is null ? "--lights needs --stress" : range is not null && stress is null ? "--range needs --stress" : still && stress is null ? "--still needs --stress"
			: city && stress is null ? "--city needs --stress" : occlusion && stress is null ? "--occlusion needs --stress"
			: sky is not null && (on & (Effects.Sky | Effects.Light)) == 0 ? "--sky needs sky or light in --effects"
			: Math.Min(picture.X, picture.Y) < 1 || Math.Max(picture.X, picture.Y) > 16384
				? FormattableString.Invariant($"--size times --scale is {picture.X}x{picture.Y}: each side needs 1 to 16384 pixels") : "";
		return wrong is "" ? new(frames ?? (screenshot is null ? int.MaxValue : 120), stress, screenshot, scale ?? 1, model, tonemapping, sky, on, size.Value, lights ?? 16, range ?? 20, still, meshes ?? 1, materials ?? 10, characters ?? 0, faces, gizmos, city, detail ?? 1, sun) : null;
	}
}
