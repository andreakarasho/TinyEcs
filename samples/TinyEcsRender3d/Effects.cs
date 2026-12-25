using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>What can be turned on and off, by <c>--effects</c> with these names, and the first nine by the keys 1 to 9 in this order.</summary>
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
	Ssr = 512,
	Grading = 1024,
	AutoExposure = 2048,
	Decals = 4096,
	Oit = 8192,
	Lens = 16384,
	Smaa = 32768,
	Sharp = 65536,
	All = Sky | Light | Fog | Bloom | Fxaa | Ssao | Taa | MotionBlur | Dof | Ssr | Grading | AutoExposure | Decals | Oit | Lens | Smaa | Sharp,
}

/// <summary>What is polished while <see cref="Effects.Ssr"/> is on, so that there is something to mirror things.</summary>
struct Ground;

/// <summary>What is hidden without this effect.</summary>
struct ShownWith
{
	public Effects Effect;
}

/// <summary>Resource: the effects that are on.</summary>
sealed class ActiveEffects
{
	public Effects Value;
}

/// <summary>Gives every 3D camera the effects that are on, and takes those that are not.</summary>
sealed class EffectsPlugin : IPlugin
{
	public Effects On;
	/// <summary>A cube for the sky and its light. Null for one of three colours.</summary>
	public Image? Sky;
	/// <summary>How far one can see in the fog, in metres.</summary>
	public float Visibility;

	private const Effects NeedHdr = Effects.Bloom | Effects.Ssr | Effects.Grading | Effects.AutoExposure | Effects.Lens;

	public void Build(App app)
	{
		app.AddResource(new ActiveEffects { Value = On });
		var horizon = Color.FromHex(0x9DB6D2FF);
		var sky = app.GetResource<Assets<Image>>().Add(Sky ?? Image.HemisphericalGradient(Color.FromHex(0x1C4A94FF), horizon, Color.FromHex(0x2C2824FF)));
		var keepsDark = app.GetResource<Assets<AutoExposureCompensationCurve>>().Add(AutoExposureCompensationCurve.FromPoints(new(-8, -4), new(-2, -1), new(4, -1)));
		var ambient = app.GetResource<GlobalAmbientLight>().Brightness;
		app.AddSystem((Commands commands, Query<View<Camera3d>> cameras, Query<View<MeshMaterial3d<StandardMaterial>>, With<Ground>> grounds, Query<Data<Read<ShownWith>, Visibility>> examples, ResMut<Assets<StandardMaterial>> materials, Res<ActiveEffects> active, ResMut<GlobalAmbientLight> light, Local<Effects?> shown) =>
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
			foreach (var (_, with, visibility) in examples)
				visibility.Ref = on.HasFlag(with.Ref.Value.Effect) ? TinyEcs.Bevy.Render.Visibility.Inherited : TinyEcs.Bevy.Render.Visibility.Hidden; // not the field
			foreach (var (id, _) in cameras)
			{
				var camera = commands.Entity(id.Ref);
				Switch(camera, on.HasFlag(Effects.Sky), new Skybox { Image = sky });
				Switch(camera, on.HasFlag(Effects.Light), new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
				Switch(camera, on.HasFlag(Effects.Fog), new DistanceFog { Color = horizon, Falloff = FogFalloff.FromVisibilitySquared(Visibility) });
				Switch(camera, on.HasFlag(Effects.Bloom), new Bloom());
				Switch(camera, on.HasFlag(Effects.Ssr), new ScreenSpaceReflections());
				Switch(camera, on.HasFlag(Effects.Grading), new ColorGrading { Global = new() { Temperature = 0.01f, PostSaturation = 1.1f }, Shadows = new() { Saturation = 0.8f }, Highlights = new() { Contrast = 1.05f } });
				Switch(camera, on.HasFlag(Effects.Grading), DebandDither.Enabled);
				Switch(camera, on.HasFlag(Effects.AutoExposure), new AutoExposure { CompensationCurve = keepsDark });
				Switch(camera, on.HasFlag(Effects.Oit), new OrderIndependentTransparencySettings());
				Switch(camera, on.HasFlag(Effects.Lens), new ChromaticAberration());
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
				camera.Insert((on & (Effects.Fxaa | Effects.Smaa | Effects.Ssao | Effects.Taa | Effects.Ssr | Effects.Oit)) != 0 ? Msaa.Off : Msaa.Sample4); // one or the other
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

/// <summary>The keys 1 to 9 turn each effect on and off.</summary>
struct EffectKeysPlugin : IPlugin
{
	public readonly void Build(App app) => app.AddSystem((Res<KeyboardInput> keyboard, ResMut<ActiveEffects> active) =>
	{
		for (var i = 0; i < 9; i++)
			if (keyboard.Value.IsPressedOnce(KeyCode.D1 + i))
				active.Value.Value ^= (Effects)(1 << i);
	}).InStage(Stage.PreUpdate).Build();
}
