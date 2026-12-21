using System.Collections.Generic;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class OnReplaceTests
	{
		private struct Serial { public int Value; }

		private static (App App, List<string> Log) Watched()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var log = new List<string>();
			app.AddObserver<OnReplace<Serial>>(t => log.Add($"replace {t.Component.Value}"));
			app.AddObserver<OnInsert<Serial>>(t => log.Add($"insert {t.Component.Value}"));
			app.AddObserver<OnRemove<Serial>>(t => log.Add($"remove {t.Component.Value}"));
			return (app, log);
		}

		private static void Frames(App app, params System.Action<Commands>[] frames)
		{
			var frame = 0;
			app.AddSystem((Commands c) => frames[frame++](c)).InStage(Stage.Update).Build();
			foreach (var _ in frames)
				app.Update();
		}

		[Fact]
		public void AnOverwrittenValueIsReportedBeforeTheNewOne()
		{
			var (app, log) = Watched();
			ulong id = 0;
			Frames(app,
				c => id = c.Spawn().Insert(new Serial { Value = 1 }).Id,
				c => c.Entity(id).Insert(new Serial { Value = 2 }));
			Assert.Equal(new[] { "insert 1", "replace 1", "insert 2" }, log);
		}

		[Fact]
		public void ARemovedValueIsReportedBeforeOnRemove()
		{
			var (app, log) = Watched();
			var id = app.GetWorld().Entity().Set(new Serial { Value = 1 }).ID;
			Frames(app, c => c.Entity(id).Remove<Serial>());
			Assert.Equal(new[] { "replace 1", "remove 1" }, log.GetRange(log.Count - 2, 2));
		}

		[Fact]
		public void AnIndexKeptByInsertAndReplaceNeverHoldsAStaleKey()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var index = new Dictionary<int, ulong>();
			app.AddObserver<OnInsert<Serial>>(t => index[t.Component.Value] = t.EntityId);
			app.AddObserver<OnReplace<Serial>>(t => index.Remove(t.Component.Value));
			ulong a = 0, b = 0;
			Frames(app,
				c => a = c.Spawn().Insert(new Serial { Value = 1 }).Id,
				// b takes the key a just gave up, in the same frame
				c => { c.Entity(a).Insert(new Serial { Value = 2 }); b = c.Spawn().Insert(new Serial { Value = 1 }).Id; },
				c => { c.Entity(b).Insert(new Serial { Value = 3 }); c.Entity(b).Despawn(); });
			Assert.Equal(new Dictionary<int, ulong> { [2] = a }, index);
		}
	}
}
