using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>What can be turned on and off, by <c>--effects</c> with these names, and the first five by the keys 1 to 5 in this order.</summary>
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
	All = Sky | Light | Fog | Bloom | Fxaa | Ssao | Taa | MotionBlur | Dof,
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

	public void Build(App app)
	{
		app.AddResource(new ActiveEffects { Value = On });
		var horizon = Color.FromHex(0x9DB6D2FF);
		var sky = app.GetResource<Assets<Image>>().Add(Sky ?? Image.HemisphericalGradient(Color.FromHex(0x1C4A94FF), horizon, Color.FromHex(0x2C2824FF)));
		var ambient = app.GetResource<GlobalAmbientLight>().Brightness;
		app.AddSystem((Commands commands, Query<View<Camera3d>> cameras, Res<ActiveEffects> active, ResMut<GlobalAmbientLight> light, Local<Effects?> shown) =>
		{
			var on = active.Value.Value;
			if (shown.Value == on)
				return;
			shown.Value = on;
			// The light of the sky comes in its place.
			light.Value.Brightness = on.HasFlag(Effects.Light) ? 0 : ambient;
			foreach (var (id, _) in cameras)
			{
				var camera = commands.Entity(id.Ref);
				Switch(camera, on.HasFlag(Effects.Sky), new Skybox { Image = sky });
				Switch(camera, on.HasFlag(Effects.Light), new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
				Switch(camera, on.HasFlag(Effects.Fog), new DistanceFog { Color = horizon, Falloff = FogFalloff.FromVisibilitySquared(Visibility) });
				Switch(camera, on.HasFlag(Effects.Bloom), new Bloom());
				if (!on.HasFlag(Effects.Bloom))
					camera.Remove<Hdr>(); // which the bloom brought
				Switch(camera, on.HasFlag(Effects.Fxaa), new Fxaa());
				Switch(camera, on.HasFlag(Effects.Ssao), new ScreenSpaceAmbientOcclusion());
				Switch(camera, on.HasFlag(Effects.Taa), new TemporalAntiAliasing());
				Switch(camera, on.HasFlag(Effects.MotionBlur), new MotionBlur());
				Switch(camera, on.HasFlag(Effects.Dof), new DepthOfField());
				camera.Insert((on & (Effects.Fxaa | Effects.Ssao | Effects.Taa)) != 0 ? Msaa.Off : Msaa.Sample4); // one or the other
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

/// <summary>The keys 1 to 5 turn each effect on and off.</summary>
struct EffectKeysPlugin : IPlugin
{
	public readonly void Build(App app) => app.AddSystem((Res<KeyboardInput> keyboard, ResMut<ActiveEffects> active) =>
	{
		for (var i = 0; i < 5; i++)
			if (keyboard.Value.IsPressedOnce(KeyCode.D1 + i))
				active.Value.Value ^= (Effects)(1 << i);
	}).InStage(Stage.PreUpdate).Build();
}
