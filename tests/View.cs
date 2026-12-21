using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ViewTests
	{
		private struct Pos { public int X; }
		private struct Vel { public int X; }

		[Fact]
		public void ReadsWhatDataReads()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var world = app.GetWorld();
			var moving = world.Entity().Set(new Pos { X = 1 }).Set(new Vel { X = 10 }).ID;
			var still = world.Entity().Set(new Pos { X = 2 }).ID;
			var seen = new List<(ulong, int, int)>();
			var single = 0;
			app.AddSystem((Query<View<Pos, Vel>, Filter<Optional<Vel>>> q, Query<View<Pos>, Without<Vel>> stillOnes) =>
			{
				foreach (var (e, pos, vel) in q)
					seen.Add((e.Ref, pos.Ref.X, vel.IsValid() ? vel.Ref.X : -1));
				Assert.False(stillOnes.Contains(moving));
				var (_, p) = stillOnes.Get(still);
				single = p.Ref.X;
			}).InStage(Stage.Update).Build();

			app.Update();
			Assert.Equal(new[] { (moving, 1, 10), (still, 2, -1) }, seen.OrderBy(s => s.Item2));
			Assert.Equal(2, single);
		}

		[Fact]
		public void TwoReadersOfAComponentRunAtTheSameTime()
		{
			var app = new App(new World(), ThreadingMode.Multi);
			using var both = new Barrier(2);
			var met = 0;
			void Reader(Query<View<Pos>> _)
			{
				if (both.SignalAndWait(TimeSpan.FromSeconds(5)))
					Interlocked.Increment(ref met);
			}
			app.AddSystem((Query<View<Pos>> q) => Reader(q)).InStage(Stage.Update).Build();
			app.AddSystem((Query<View<Pos>> q) => Reader(q)).InStage(Stage.Update).Build();

			app.Update();
			Assert.Equal(2, met);
		}

		[Fact]
		public void AReaderNeverOverlapsAWriter()
		{
			var app = new App(new World(), ThreadingMode.Multi);
			var running = 0;
			var overlaps = 0;
			void Body()
			{
				if (Interlocked.Increment(ref running) > 1)
					Interlocked.Increment(ref overlaps);
				Thread.Sleep(20);
				Interlocked.Decrement(ref running);
			}
			app.AddSystem((Query<View<Pos>> _) => Body()).InStage(Stage.Update).Build();
			app.AddSystem((Query<Data<Pos>> _) => Body()).InStage(Stage.Update).Build();

			for (var i = 0; i < 5; i++)
				app.Update();
			Assert.Equal(0, overlaps);
		}
	}
}
