using System.Numerics;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using Xunit;
using BevyStage = TinyEcs.Bevy.Stage;
using UiNode = TinyEcs.Bevy.UI.Node;
using UiText = TinyEcs.Bevy.UI.Text;

namespace TinyEcs.Tests;

[Collection("ClayUi")]
public class InputFeedStageTests
{
	private static App MakeApp(int? seed = null)
		=> new(new World(), ThreadingMode.Single) { ShuffleSeed = seed };

	[Fact]
	public void FeedStageRunsBeforeFirst()
	{
		for (var seed = 0; seed <= 20; seed++)
		{
			var app = MakeApp(seed);
			app.AddPlugin(new UiFocusPlugin());
			var keys = new List<KeyCode>();
			app.AddSystem((Commands c, ResMut<InputFocus> focus) =>
				focus.Value.Entity = c.Spawn().Observe((On<FocusedKey> t) => keys.Add(t.Event.Key)).Id)
				.InStage(BevyStage.Startup).Build();
			app.AddSystem((ResMut<KeyboardInput> kb) => { kb.Value.SetSnapshot([KeyCode.Q]); kb.Value.Update(0f); })
				.InStage(InputPlugin.FeedStage).InSet(InputPlugin.FeedSet).Build();

			app.Update();

			Assert.Equal(new[] { KeyCode.Q }, keys);
		}
	}

	[Fact]
	public void CharInputReachesFirst()
	{
		for (var seed = 0; seed <= 20; seed++)
		{
			var app = MakeApp(seed);
			app.AddPlugin(new UiFocusPlugin());
			var chars = new List<char>();
			app.AddSystem((Commands c, ResMut<InputFocus> focus) =>
				focus.Value.Entity = c.Spawn().Observe((On<FocusedChar> t) => chars.Add(t.Event.Value)).Id)
				.InStage(BevyStage.Startup).Build();
			app.AddSystem((EventWriter<CharInput> writer) => writer.Send(new CharInput { Value = 'q' }))
				.InStage(InputPlugin.FeedStage).InSet(InputPlugin.FeedSet).Build();

			app.Update();

			Assert.Equal(new[] { 'q' }, chars);
		}
	}

	// These read input without the focus plugin.
	public static TheoryData<IPlugin> InputReaders => new()
	{
		new UiWheelRoutingPlugin(), new UiScrollbarPlugin(), new UiResizablePlugin(), new UiWindowPlugin(),
	};

	[Theory]
	[MemberData(nameof(InputReaders))]
	public void InputReadersPutTheFeedStageBeforeFirst(IPlugin reader)
	{
		var app = MakeApp();
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		app.AddPlugin(reader);
		var ran = new List<string>();
		app.AddSystem(() => ran.Add("first")).InStage(BevyStage.First).Build();
		app.AddSystem(() => ran.Add("feed")).InStage(InputPlugin.FeedStage).Build();

		app.Update();

		Assert.Equal(new[] { "feed", "first" }, ran);
	}

	[Fact]
	public void EmittedTextKeepsWrapMode()
	{
		var app = MakeApp();
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(800, 600) });
		app.AddSystem((Commands c) => c.Spawn().Insert(new UiNode()).Insert(new UiText("hello world"))
			.Insert(new TextFont { Size = 16 }).Insert(new TextWrap(TextWrapKind.None)))
			.InStage(BevyStage.Startup).Build();

		app.Update();

		var text = Assert.Single(app.GetResource<UiRenderCommands>().Span.ToArray(), c => c.CommandType == RenderCommandType.Text);
		Assert.Equal(TextWrapMode.None, text.Text.WrapMode);
	}
}
