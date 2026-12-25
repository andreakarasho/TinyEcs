using System.Numerics;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>What can be turned on and off, by <c>--effects</c> with these names, and by the keys of <see cref="EffectKeysPlugin"/>.</summary>
[Flags]
enum Effects
{
	None = 0,
	Sky = 1,
	Light = 2,
	Fog = 4,
	Bloom = 8,
	Fxaa = 16,
	Ssao = 32,
	Taa = 64,
	MotionBlur = 128,
	Dof = 256,
	Air = 512,
	Shafts = 1024,
	Rect = 2048,
	Probes = 4096,
	Ssr = 8192,
	Grading = 16384,
	AutoExposure = 32768,
	Decals = 65536,
	Oit = 131072,
	Lens = 262144,
	Smaa = 524288,
	Sharp = 1048576,
	Occlusion = 2097152,
	Fade = 4194304,
	All = Sky | Light | Fog | Bloom | Fxaa | Ssao | Taa | MotionBlur | Dof | Air | Shafts | Rect | Probes | Ssr | Grading | AutoExposure | Decals | Oit | Lens | Smaa | Sharp | Occlusion | Fade,
}

/// <summary>What is polished while <see cref="Effects.Ssr"/> is on, so that there is something to mirror things.</summary>
struct Ground;

/// <summary>Component: is seen while an effect is on. Spawn it hidden.</summary>
struct OfEffect
{
	public Effects Effect;
}

/// <summary>Resource: the effects that are on.</summary>
sealed class ActiveEffects
{
	public Effects Value;
	/// <summary>The one that the key Enter switches. The panel shows its group.</summary>
	public Effects Chosen = Effects.Sky;
}

/// <summary>The effects by what they are about, a page of the panel each.</summary>
static class EffectGroups
{
	public static readonly (string Name, (Effects Effect, string Name)[] Effects)[] All = [
		("Sky and light", [(Effects.Sky, "Sky"), (Effects.Light, "Light of the sky"), (Effects.Fog, "Fog"), (Effects.Air, "Atmosphere"), (Effects.Shafts, "Shafts of light"), (Effects.Rect, "Rectangle light"), (Effects.Probes, "Light probes")]),
		("Surfaces", [(Effects.Ssao, "Ambient occlusion"), (Effects.Ssr, "Reflections"), (Effects.Decals, "Decals"), (Effects.Oit, "Transparent in order"), (Effects.Fade, "Levels that fade"), (Effects.Occlusion, "Leave out what is hidden")]),
		("Edges", [(Effects.Fxaa, "FXAA"), (Effects.Smaa, "SMAA"), (Effects.Taa, "TAA"), (Effects.Sharp, "Sharpening")]),
		("Camera", [(Effects.Bloom, "Bloom"), (Effects.MotionBlur, "Motion blur"), (Effects.Dof, "Depth of field"), (Effects.AutoExposure, "Auto exposure"), (Effects.Grading, "Colour grading"), (Effects.Lens, "Faults of a lens")]),
	];

	/// <summary>One page after the other.</summary>
	public static readonly Effects[] InOrder = [.. All.SelectMany(group => group.Effects).Select(one => one.Effect)];
}

/// <summary>Gives every 3D camera the effects that are on, and takes those that are not. With <see cref="Effects.Air"/> the sky and its light are those of an <see cref="Atmosphere"/>, and the suns as bright as that needs.</summary>
sealed class EffectsPlugin : IPlugin
{
	public Effects On;
	/// <summary>A cube for the sky and its light. Null for one of three colours.</summary>
	public Image? Sky;
	/// <summary>How far one can see in the fog, in metres.</summary>
	public float Visibility;

	/// <summary>What there is no MSAA with.</summary>
	public const Effects WithoutMsaa = Effects.Fxaa | Effects.Smaa | Effects.Ssao | Effects.Taa | Effects.Ssr | Effects.Oit;
	private const Effects NeedHdr = Effects.Bloom | Effects.Ssr | Effects.Grading | Effects.AutoExposure | Effects.Lens;

	public void Build(App app)
	{
		app.AddResource(new ActiveEffects { Value = On });
		var horizon = Color.FromHex(0x9DB6D2FF);
		var sky = app.GetResource<Assets<Image>>().Add(Sky ?? Image.HemisphericalGradient(Color.FromHex(0x1C4A94FF), horizon, Color.FromHex(0x2C2824FF)));
		var keepsDark = app.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-8, -4), new(-2, -1), new(4, -1)));
		var ambient = app.GetResource<GlobalAmbientLight>().Brightness;
		// A unit is 50 metres of its air, so that there is haze before the floor ends.
		const float Scale = 0.02f;
		app.AddSystem((Commands commands) => commands.Spawn().Insert(new Atmosphere()).Insert(new Transform { Translation = new(0, -new Atmosphere().InnerRadius * Scale, 0), Scale = new(Scale) })).InStage(Stage.Startup).Build();
		app.AddSystem((Query<Data<DirectionalLight, Read<Transform>>> suns, Query<Data<Visibility, Read<OfEffect>>> things, Res<ActiveEffects> active, Local<Effects> shown) =>
		{
			var (on, changed) = (active.Value.Value, active.Value.Value ^ shown.Value);
			shown.Value = on;
			if (changed.HasFlag(Effects.Air))
			{
				foreach (var (_, sun, at) in suns)
				{
					// Of a day that a camera with this exposure shows well. The lower the sun, the longer one would expose.
					var height = Vector3.Transform(Vector3.UnitZ, at.Ref.Value.Rotation).Y;
					var brighter = 4 * MathF.Pow(2, 3 * (1 - Math.Clamp(2 * height, 0, 1)));
					sun.Ref.Illuminance *= on.HasFlag(Effects.Air) ? brighter : 1 / brighter;
				}
			}
			foreach (var (thing, visibility, of) in things)
			{
				if (!changed.HasFlag(of.Ref.Value.Effect))
					continue;
				visibility.Ref = on.HasFlag(of.Ref.Value.Effect) ? TinyEcs.Bevy.Visibility.Inherited : TinyEcs.Bevy.Visibility.Hidden;
				things.SetChanged<Visibility>(thing.Ref);
			}
		}).InStage(Stage.Update).Build();
		app.AddSystem((Commands commands, Query<View<Camera3d>> cameras, Query<View<MeshMaterial3d<StandardMaterial>>, With<Ground>> grounds, ResMut<Assets<StandardMaterial>> materials, Res<ActiveEffects> active, ResMut<GlobalAmbientLight> light, Local<Effects?> shown) =>
		{
			var on = active.Value.Value;
			if (shown.Value == on)
				return;
			shown.Value = on;
			// The light of the sky comes in its place.
			light.Value.Brightness = on.HasFlag(Effects.Light) ? 0 : ambient;
			foreach (var (_, ground) in grounds)
			{
				ref var material = ref materials.Value.GetMut(ground.Ref.Material);
				(material.PerceptualRoughness, material.Metallic) = on.HasFlag(Effects.Ssr) ? (0.15f, 0.7f) : (0.5f, 0);
			}
			foreach (var (id, _) in cameras)
			{
				var camera = commands.Entity(id.Ref);
				var hasAir = on.HasFlag(Effects.Air);
				Switch(camera, on.HasFlag(Effects.Sky) && !hasAir, new Skybox { Image = sky });
				Switch(camera, on.HasFlag(Effects.Light) && !hasAir, new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
				Switch(camera, hasAir, new AtmosphereSettings());
				Switch(camera, on.HasFlag(Effects.Light) && hasAir, new AtmosphereEnvironmentMapLight());
				Switch(camera, on.HasFlag(Effects.Shafts), new VolumetricFog { AmbientIntensity = 0.02f, StepCount = 128 });
				Switch(camera, on.HasFlag(Effects.Fog), new DistanceFog { Color = horizon, Falloff = FogFalloff.FromVisibilitySquared(Visibility) });
				Switch(camera, on.HasFlag(Effects.Bloom), new Bloom());
				Switch(camera, on.HasFlag(Effects.Ssr), new ScreenSpaceReflections());
				Switch(camera, on.HasFlag(Effects.Grading), new ColorGrading { Global = new() { Temperature = 0.01f, PostSaturation = 1.1f }, Shadows = new() { Saturation = 0.8f }, Highlights = new() { Contrast = 1.05f } });
				Switch(camera, on.HasFlag(Effects.Grading), DebandDither.Enabled);
				Switch(camera, on.HasFlag(Effects.AutoExposure), new AutoExposure { CompensationCurve = keepsDark });
				Switch(camera, on.HasFlag(Effects.Oit), new OrderIndependentTransparencySettings());
				Switch(camera, on.HasFlag(Effects.Lens), new ChromaticAberration());
				Switch(camera, on.HasFlag(Effects.Lens), new LensDistortion { Intensity = 0.3f, Scale = 1.1f });
				Switch(camera, on.HasFlag(Effects.Lens), new Vignette { Radius = 1 });
				if ((on & NeedHdr) == 0)
					camera.Remove<Hdr>(); // which one of them brought
				Switch(camera, on.HasFlag(Effects.Fxaa), new Fxaa());
				Switch(camera, on.HasFlag(Effects.Smaa), new Smaa());
				Switch(camera, on.HasFlag(Effects.Sharp), new ContrastAdaptiveSharpening());
				Switch(camera, on.HasFlag(Effects.Ssao), new ScreenSpaceAmbientOcclusion());
				Switch(camera, on.HasFlag(Effects.Taa), new TemporalAntiAliasing());
				Switch(camera, on.HasFlag(Effects.MotionBlur), new MotionBlur());
				Switch(camera, on.HasFlag(Effects.Dof), new DepthOfField());
				Switch(camera, on.HasFlag(Effects.Occlusion), new OcclusionCulling());
				camera.Insert((on & WithoutMsaa) != 0 ? Msaa.Off : Msaa.Sample4); // one or the other
			}
		}).InStage(Stage.Update).Build();
	}

	private static void Switch<T>(EntityCommands camera, bool isOn, T component) where T : struct
	{
		if (isOn)
			camera.Insert(component);
		else
			camera.Remove<T>();
	}
}

/// <summary>Up and Down choose an effect, and Enter turns it on and off. The first ones also have a key each.</summary>
struct EffectKeysPlugin : IPlugin
{
	/// <summary>In the order of <see cref="Effects"/>, whose last ones have none.</summary>
	public static readonly (KeyCode Code, char Name)[] Keys = [
		(KeyCode.D1, '1'), (KeyCode.D2, '2'), (KeyCode.D3, '3'), (KeyCode.D4, '4'), (KeyCode.D5, '5'), (KeyCode.D6, '6'), (KeyCode.D7, '7'), (KeyCode.D8, '8'), (KeyCode.D9, '9'), (KeyCode.D0, '0'),
		(KeyCode.T, 'T'), (KeyCode.R, 'R'), (KeyCode.P, 'P')];

	public readonly void Build(App app) => app.AddSystem((Res<KeyboardInput> keyboard, ResMut<ActiveEffects> active) =>
	{
		for (var i = 0; i < Keys.Length; i++)
			if (keyboard.Value.IsPressedOnce(Keys[i].Code))
				active.Value.Value ^= active.Value.Chosen = (Effects)(1 << i);
		var order = EffectGroups.InOrder;
		var step = (keyboard.Value.IsPressedOnce(KeyCode.Down) ? 1 : 0) - (keyboard.Value.IsPressedOnce(KeyCode.Up) ? 1 : 0);
		active.Value.Chosen = order[(Array.IndexOf(order, active.Value.Chosen) + step + order.Length) % order.Length];
		if (keyboard.Value.IsPressedOnce(KeyCode.Enter))
			active.Value.Value ^= active.Value.Chosen;
	}).InStage(Stage.PreUpdate).Build();
}
