using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcsRender3d;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The arguments of the 3D sample, and the effects that it turns on and off.</summary>
public class Sample3dTests
{
	[Fact]
	public void EffectsOfTheArguments()
	{
		static Effects? Of(params string[] args) => Options.Parse(args, out _)?.Effects;
		const Effects Scene = Effects.Sky | Effects.Light | Effects.Fog | Effects.Bloom | Effects.Fxaa;
		Assert.Equal((Scene, Effects.None), (Of(), Of("--stress", "10")));
		Assert.Equal((Effects)511, Effects.All);
		Assert.Equal(Effects.Ssao | Effects.Taa | Effects.MotionBlur | Effects.Dof, Of("--effects", "ssao,taa,motion-blur,dof"));
		Assert.Equal(Effects.Sky | Effects.Fxaa, Of("--effects", "sky,fxaa"));
		Assert.Equal((Effects.All, Effects.None), (Of("--stress", "10", "--effects", "all"), Of("--effects", "none")));
		Assert.Equal((Scene, Effects.Sky | Effects.Light), (Of("--sky", "a.hdr"), Of("--stress", "10", "--sky", "a.hdr")));
		Assert.Equal(Effects.Light | Effects.Bloom, Of("--sky", "a.hdr", "--effects", "light,bloom"));
		foreach (var hidden in new[] { "none", "fog,bloom,fxaa" })
		{
			Assert.Null(Options.Parse(["--effects", hidden, "--sky", "a.hdr"], out var message));
			Assert.Equal("--sky needs sky or light in --effects", message);
		}
		foreach (var wrong in new[] { "", "sun", "sky,sun", "3", "sky,4", "-1", "-", "motion blur" })
		{
			Assert.Null(Options.Parse(["--effects", wrong], out var message));
			Assert.Contains("bloom", message);
		}
	}

	[Fact]
	public void SizeAndSkyOfTheArguments()
	{
		var options = Options.Parse(["--size", "1920x1080", "--sky", "a.hdr"], out _)!.Value;
		Assert.Equal((new(1920, 1080), "a.hdr"), (options.Size, options.Sky));
		Assert.Equal(new(1280, 720), Options.Parse([], out _)!.Value.Size);
		foreach (var wrong in new[] { "", "1920", "0x5", "5x-1", "5x5x5", "x" })
			Assert.Null(Options.Parse(["--size", wrong], out _));
		Assert.Null(Options.Parse(["--sky"], out _));
	}

	[Theory]
	[InlineData("1x1", "0.25", "0.25x0.25")]
	[InlineData("100x3", "0.25", "25x0.75")]
	[InlineData("10000x100", "4", "40000x400")]
	[InlineData("100x4097", "4", "400x16388")]
	[InlineData("16385x100", null, "16385x100")]
	[InlineData("4x4", "0.25", null)]
	[InlineData("4096x4096", "4", null)]
	[InlineData("16384x1", null, null)]
	public void SizeTheGpuTakes(string size, string? scale, string? wrong)
	{
		var options = Options.Parse(["--size", size, "--screenshot", "a.png", .. scale is null ? (string[])[] : ["--scale", scale]], out var message);
		Assert.Equal(wrong is null, options is not null);
		Assert.Equal(wrong is null ? "" : $"--size times --scale is {wrong}: each side needs 1 to 16384 pixels", message);
	}

	[Theory]
	[InlineData(Effects.Ssao, Msaa.Off)]
	[InlineData(Effects.Taa, Msaa.Off)]
	[InlineData(Effects.Fxaa, Msaa.Off)]
	[InlineData(Effects.MotionBlur, Msaa.Sample4)]
	[InlineData(Effects.Dof, Msaa.Sample4)]
	[InlineData(Effects.All, Msaa.Off)]
	public void EffectsWithAPrepass(object on, Msaa msaa)
	{
		var effects = (Effects)on;
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new EffectsPlugin { On = effects, Visibility = 80 });
		var camera = h.App.GetWorld().Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		h.Frame();
		Assert.Equal((effects.HasFlag(Effects.Ssao), effects.HasFlag(Effects.Taa), effects.HasFlag(Effects.MotionBlur), effects.HasFlag(Effects.Dof), msaa),
			(camera.Has<ScreenSpaceAmbientOcclusion>(), camera.Has<TemporalAntiAliasing>(), camera.Has<MotionBlur>(), camera.Has<DepthOfField>(), camera.Get<Msaa>()));
		Assert.Equal(effects != Effects.Fxaa, h.Render.App.GetResource<Prepasses>().IsWanted);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void KeysTurnEffectsOnAndOff()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var world = h.App.GetWorld();
		var keyboard = new KeyboardInput();
		h.App.AddResource(keyboard);
		var sky = Image.HemisphericalGradient(Color.Red, Color.Green, Color.Blue);
		h.App.AddPlugin(new EffectsPlugin { On = Effects.Sky | Effects.Bloom, Sky = sky, Visibility = 80 }).AddPlugin(new EffectKeysPlugin());
		var camera = world.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });

		void Has(Effects on)
		{
			Assert.Equal((on.HasFlag(Effects.Sky), on.HasFlag(Effects.Light), on.HasFlag(Effects.Fog)),
				(camera.Has<Skybox>(), camera.Has<GeneratedEnvironmentMapLight>(), camera.Has<DistanceFog>()));
			Assert.Equal((on.HasFlag(Effects.Bloom), on.HasFlag(Effects.Bloom), on.HasFlag(Effects.Fxaa)), (camera.Has<Bloom>(), camera.Has<Hdr>(), camera.Has<Fxaa>()));
			Assert.Equal((on.HasFlag(Effects.Ssao), on.HasFlag(Effects.Taa), on.HasFlag(Effects.MotionBlur), on.HasFlag(Effects.Dof)),
				(camera.Has<ScreenSpaceAmbientOcclusion>(), camera.Has<TemporalAntiAliasing>(), camera.Has<MotionBlur>(), camera.Has<DepthOfField>()));
			Assert.Equal((on & (Effects.Fxaa | Effects.Ssao | Effects.Taa)) != 0 ? Msaa.Off : Msaa.Sample4, camera.Get<Msaa>());
			Assert.Equal(on.HasFlag(Effects.Light) ? 0 : 80, h.App.GetResource<GlobalAmbientLight>().Brightness);
			Assert.Empty(h.Errors);
		}
		void Press(params KeyCode[] keys)
		{
			keyboard.SetSnapshot(keys);
			keyboard.Update(0);
			h.Frame();
			keyboard.SetSnapshot([]);
			keyboard.Update(0);
		}
		h.Frame();
		Has(Effects.Sky | Effects.Bloom);
		Assert.True(h.Images.TryGet(camera.Get<Skybox>().Image, out var shown) && shown == sky);
		Press(KeyCode.D1, KeyCode.D2, KeyCode.D3, KeyCode.D4, KeyCode.D5);
		Has(Effects.Light | Effects.Fog | Effects.Fxaa);
		Press(KeyCode.D4);
		Has(Effects.Light | Effects.Fog | Effects.Bloom | Effects.Fxaa);
		Press(KeyCode.D5, KeyCode.D8, KeyCode.D9);
		Has(Effects.Light | Effects.Fog | Effects.Bloom | Effects.MotionBlur | Effects.Dof);
		foreach (var (key, effect) in new[] { (KeyCode.D6, Effects.Ssao), (KeyCode.D7, Effects.Taa), (KeyCode.D8, Effects.MotionBlur), (KeyCode.D9, Effects.Dof) })
		{
			h.App.GetResource<ActiveEffects>().Value = Effects.None;
			Press(key);
			Has(effect);
			Press(key);
			Has(Effects.None);
		}
	}
}
