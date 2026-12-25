using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What <see cref="FpsOverlayPlugin"/> shows.</summary>
public sealed class FpsOverlayTests : UiScene
{
	private FpsOverlayConfig Config => _h.App.GetResource<FpsOverlayConfig>();

	private void Frame(float seconds, int count = 1)
	{
		var time = _h.App.GetResource<Time>();
		for (var i = 0; i < count; i++)
		{
			time.Frame = seconds;
			time.Total += seconds * 1000;
			_h.Frame();
		}
	}

	private (string Text, TextFont Font, UiColor Color, Display Display) Text()
	{
		foreach (var (_, node, text, font, color) in _h.App.GetWorld().Query<Data<UiNode, Text, TextFont, TextColor>>())
			return (text.Ref.Value, font.Ref, color.Ref.Value, node.Ref.Display);
		throw new InvalidOperationException("There is no text.");
	}

	[GpuFact]
	public void ShowsTheTimesOfTheLastFrames()
	{
		Start(camera: false, clear: Color.White);
		_h.App.AddPlugin(new FpsOverlayPlugin { Config = new() { Enabled = false, TextConfig = new() { Size = 16 } } });
		Box(0, 0, 100, 10, Blue); // it is over all others
		Frame(1 / 60f, 130); // as many as it remembers, and more
		Assert.Empty(_h.Errors);
		// 96 x 32: at 60 of 60 to 30 a bar is a fifth high, and half as red as it can be.
		var usual = new Vector4(127.5f, 127.5f, 0, 255);
		foreach (var x in (int[])[0, 50, 95])
		{
			Near(usual, At(x, 31));
			Near(usual, At(x, 26));
			Near(new(127.5f, 127.5f, 127.5f, 255), At(x, 24));
			Near(new(0, 0, 127.5f, 255), At(x, 5));
			Near(new(255, 255, 255, 255), At(x, 32));
		}
		Near(new(0, 0, 255, 255), At(96, 5));

		// One that took longer than it should: 0.1 s are 7.2 of the least, of 120.
		Frame(0.1f);
		Is(Red, (95, 0), (95, 31), (91, 0));
		Near(new(0, 0, 127.5f, 255), At(89, 5));
		Near(usual, At(89, 31));
	}

	[GpuFact]
	public void ShowsTheRate()
	{
		Start();
		_h.App.AddPlugin(new FpsOverlayPlugin { Config = new() { TextConfig = new() { Size = 16 }, FrameTimeGraphConfig = default } });
		Frame(1 / 50f, 20);
		Assert.Empty(_h.Errors);
		Assert.Equal("FPS: 50.00", Text().Text);
		Assert.Contains(Enumerable.Range(0, 100 * 20), i => At(i % 100, i / 100).X > 200);
		Assert.All(Enumerable.Range(0, 100 * 60), i => Assert.Equal(new Vector4(0, 0, 0, 255), At(i % 100, 40 + i / 100))); // no graph
	}

	[Fact]
	public void FollowsItsConfig()
	{
		_h = new(100, 100, device: new BlankDevice());
		Assert.Throws<InvalidOperationException>(() => _h.App.AddPlugin(new FpsOverlayPlugin()));
		_h.App.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto });
		_h.App.AddPlugin(new FpsOverlayPlugin());
		Assert.Equal((32, true, 100, 60f, 30f), (Config.TextConfig.Size, Config.Enabled, (int)Config.RefreshInterval.TotalMilliseconds, Config.FrameTimeGraphConfig.TargetFps, Config.FrameTimeGraphConfig.MinFps));
		_h.App.GetResource<Time.Virtual>().Pause(); // it goes on all the same
		Frame(0);
		Assert.Equal("FPS: ", Text().Text);
		Config.RefreshInterval = TimeSpan.FromSeconds(1);
		Frame(0.1f, 2);
		Assert.Equal("FPS: 10.00", Text().Text);
		Frame(0.05f, 10);
		Assert.Equal("FPS: 10.00", Text().Text);
		Frame(0.05f, 15);
		Assert.NotEqual("FPS: 10.00", Text().Text);

		(Config.TextConfig.Size, Config.TextColor) = (20, Red);
		Frame(0.05f);
		Assert.Equal((20, Red), (Text().Font.Size, Text().Color));
		(UiNode Text, UiNode Graph) Nodes()
		{
			UiNode text = default, graph = default;
			foreach (var (_, node) in _h.App.GetWorld().Query<Data<UiNode>, With<Text>>())
				text = node.Ref;
			foreach (var (_, node) in _h.App.GetWorld().Query<Data<UiNode>, With<UiCustom>>())
				graph = node.Ref;
			return (text, graph);
		}
		Assert.Equal((Val.Px(120), Val.Px(40)), (Nodes().Graph.Width, Nodes().Graph.Height));
		Config.Enabled = false;
		Frame(0.05f);
		Assert.Equal((Display.None, Display.Flex), (Nodes().Text.Display, Nodes().Graph.Display));
		(Config.Enabled, Config.FrameTimeGraphConfig.Enabled) = (true, false);
		Frame(0.05f);
		Assert.Equal((Display.Flex, Display.None), (Nodes().Text.Display, Nodes().Graph.Display));
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void AllocatesNothingUntilTheNextNumber()
	{
		Start();
		_h.App.AddPlugin(new FpsOverlayPlugin());
		Frame(1 / 60f, 200);
		Config.RefreshInterval = TimeSpan.FromHours(1);
		Frame(1 / 60f, 50);
		var before = GC.GetAllocatedBytesForCurrentThread();
		Frame(1 / 60f, 50);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void ReleasesAllAndIsNoTargetOfThePointer()
	{
		var device = new BlankDevice();
		_h = new(100, 100, device: device);
		_h.App.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = new() { Image = _h.Target } });
		_h.App.AddPlugin(new FpsOverlayPlugin());
		var entered = 0;
		var button = Box(0, 0, 100, 100, Red).Set(new Interaction());
		_h.App.AddObserver<On<UiOver>>(trigger => entered += trigger.EntityId == button ? 1 : 0);
		Frame(1 / 60f, 3);
		Assert.Contains("ui painter", device.Passes);
		_h.App.GetResource<Input.MouseInput>().SetSnapshot(new(50, 20), default);
		_h.App.GetResource<Input.MouseInput>().Update(0);
		Frame(1 / 60f, 2);
		Assert.Equal(Interaction.Hovered, button.Get<Interaction>());
		_h.Dispose();
		Assert.Empty(device.Mistakes);
		Assert.Empty(device.Live);
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(-1, -1)]
	[InlineData(float.NaN, float.NaN)]
	[InlineData(1000, 10)]
	public void NonsenseHarmsNothing(float min, float target)
	{
		Start();
		_h.App.AddPlugin(new FpsOverlayPlugin { Config = new() { FrameTimeGraphConfig = new() { Enabled = true, MinFps = min, TargetFps = target } } });
		Frame(1 / 60f, 5);
		Frame(1e-9f, 5);
		Frame(1000, 2);
		Assert.Empty(_h.Errors);
	}
}
