using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class EventsTests
	{
		private struct Body { public int X; }

		// Every frame sends its number in Update; a reader in "stage" that runs when "gate" says so
		// logs "frame:event".
		private static List<string> Read(Stage stage, int frames, System.Func<int, bool>? gate = null)
		{
			var app = new App(new World(), ThreadingMode.Single);
			var frame = 0;
			var log = new List<string>();
			app.AddSystem((EventWriter<int> w) => w.Send(frame)).InStage(Stage.Update).Build();
			app.AddSystem((EventReader<int> r) => { foreach (var e in r) log.Add($"{frame}:{e}"); })
				.InStage(stage).RunIf(_ => gate?.Invoke(frame) ?? true).Build();
			for (; frame < frames; frame++)
				app.Update();
			return log;
		}

		[Fact]
		public void ALaterStageReadsAnEventInTheSameFrameAndOnce()
			=> Assert.Equal(new[] { "0:0", "1:1", "2:2" }, Read(Stage.PostUpdate, 3));

		[Fact]
		public void AnEarlierSystemReadsItInTheNextFrameAndOnce()
			=> Assert.Equal(new[] { "1:0", "2:1" }, Read(Stage.PreUpdate, 3));

		// Its commands are not applied either: the event waits for the entity it is about.
		[Fact]
		public void AnEventIsReadableOnceTheCommandsOfItsStageAreApplied()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var seen = new List<bool>();
			app.AddSystem((Commands c, EventWriter<ulong> w, Local<bool> done) =>
			{
				if (!done.Value) w.Send(c.Spawn().Insert(new Body()).Id);
				done.Value = true;
			}).InStage(Stage.Update).Build();
			app.AddSystem((EventReader<ulong> r, Query<View<Body>> q) => { foreach (var e in r) seen.Add(q.Contains(e)); })
				.InStage(Stage.Update).Chain().Build();
			app.Update();
			Assert.Empty(seen);
			app.Update();
			Assert.Equal(new[] { true }, seen);
		}

		[Fact]
		public void AReaderGatedForOneFrameLosesNothing()
			=> Assert.Equal(new[] { "1:0", "1:1", "3:2", "3:3" }, Read(Stage.PostUpdate, 4, f => f % 2 == 1));

		[Fact]
		public void AnEventIsGoneAfterTheFrameThatFollowsIt()
			=> Assert.Equal(new[] { "3:2", "3:3", "7:6", "7:7" }, Read(Stage.PostUpdate, 8, f => f % 4 == 3));

		private struct Sound { public int Id; }

		// Arrays from the shared pool are not free: the runtime empties it when memory is scarce, and then a frame without events allocated.
		[Fact]
		public void AFrameWithoutEventsRentsNoArray()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddSystem((EventReader<Sound> r) => { foreach (var _ in r) { } }).InStage(Stage.Update).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			long Allocated<T>()
			{
				var before = System.GC.GetAllocatedBytesForCurrentThread();
				System.Buffers.ArrayPool<T>.Shared.Rent(16);
				return System.GC.GetAllocatedBytesForCurrentThread() - before;
			}
			// One that was rented before would come back from the pool.
			Assert.True(Allocated<Sound>() > 0);
			Assert.True(Allocated<System.Action<Sound>>() > 0);
		}

		[Fact]
		public void ObserversAndEveryReaderGetEachEventOnce()
		{
			var app = new App(new World(), ThreadingMode.Single);
			List<int> first = new(), second = new(), observed = new();
			app.RegisterGlobalObserver<int>(observed.Add);
			app.AddSystem((EventReader<int> r) => first.AddRange(r.Read())).InStage(Stage.First).Build();
			app.AddSystem((EventReader<int> r) => second.AddRange(r.Read())).InStage(Stage.Last).Build();
			for (var i = 0; i < 5; i++)
			{
				app.SendEvent(i);
				app.Update();
			}
			var all = Enumerable.Range(0, 5).ToArray();
			Assert.Equal(all, first);
			Assert.Equal(all, second);
			Assert.Equal(all, observed);
		}
	}
}
