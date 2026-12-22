namespace TinyEcs.Bevy.Render.Tests;

public class PhaseTests
{
	private sealed class Recorder : IDrawer
	{
		public readonly List<string> Calls = [];
		public string? FailPrepare;
		private int _next;

		public void Prepare(int view, Span<PhaseItem> run)
		{
			Calls.Add($"prepare {view}: {Join(run)}");
			if (FailPrepare is not null)
				throw new InvalidOperationException(FailPrepare);
			foreach (ref var item in run)
				item.Instance = 100 + _next++;
		}

		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => Calls.Add($"draw {view}: {Join(batch)}");

		private static string Join(ReadOnlySpan<PhaseItem> items)
		{
			var text = new List<string>();
			foreach (var item in items)
				text.Add($"{item.Instance}");
			return string.Join(",", text);
		}
	}

	private static PhaseItem Item(float z, int instance, ulong group = 0, int drawer = 0) => new() { Z = z, Instance = instance, Group = group, Drawer = drawer };

	private static RenderPhases Phases(params IDrawer[] drawers)
	{
		var phases = new RenderPhases();
		for (var i = 0; i < drawers.Length; i++)
			Assert.Equal(i, phases.AddDrawer(drawers[i]));
		phases.Begin(1);
		return phases;
	}

	private static IEnumerable<int> Instances(List<PhaseItem> items) => items.Select(i => i.Instance);

	[Fact]
	public void TransparentSortsByZ()
	{
		var phases = Phases();
		foreach (var (z, i) in new[] { 3f, -1, 0, -200.5f, 1e6f, 0.25f }.Select((z, i) => (z, i)))
			phases[0].Transparent.Add(Item(z, i));
		phases.Sort();
		Assert.Equal([3, 1, 2, 5, 0, 4], Instances(phases[0].Transparent));
	}

	[Fact]
	public void TransparentEqualZKeepsExtractionOrder()
	{
		var phases = Phases();
		var random = new Random(1);
		var expected = new List<(float Z, int Instance)>();
		for (var i = 0; i < 5000; i++)
		{
			// Zero of either sign is the same depth.
			var z = random.Next(-3, 4) * (random.Next(2) == 0 ? 1f : -1f);
			expected.Add((z, i));
			phases[0].Transparent.Add(Item(z, i, (ulong)random.Next(5), random.Next(3)));
		}
		phases.Sort();
		Assert.Equal(expected.OrderBy(e => e.Z + 0f).Select(e => e.Instance), Instances(phases[0].Transparent));
	}

	[Fact]
	public void OpaqueGroupsByDrawerAndGroup()
	{
		var phases = Phases();
		foreach (var list in new[] { phases[0].Opaque, phases[0].AlphaMask })
			list.AddRange([Item(9, 0, 1UL << 40, 1), Item(1, 1, 7, 1), Item(5, 2, 1UL << 40, 0), Item(0, 3, 1UL << 40, 1), Item(2, 4, 7, 1)]);
		phases.Sort();
		Assert.Equal([2, 1, 4, 0, 3], Instances(phases[0].Opaque));
		Assert.Equal([2, 1, 4, 0, 3], Instances(phases[0].AlphaMask));
	}

	[Fact]
	public void PrepareGetsSortedRunsAndBatchesSplitWhereDrawerOrGroupChanges()
	{
		Recorder a = new(), b = new();
		var phases = Phases(a, b);
		phases[0].Transparent.AddRange([Item(6, 0, 1, 0), Item(2, 1, 1, 0), Item(1, 2, 1, 0), Item(3, 3, 2, 0), Item(4, 4, 2, 1), Item(5, 5, 2, 1)]);
		phases.Sort();
		phases.Prepare(new RenderErrors());
		RenderPass pass = default;
		phases.Draw(ref pass, 0, new RenderErrors());

		Assert.Equal(["prepare 0: 2,1,3", "prepare 0: 0", "draw 0: 100,101", "draw 0: 102", "draw 0: 103"], a.Calls);
		Assert.Equal(["prepare 0: 4,5", "draw 0: 100,101"], b.Calls);
		Assert.Equal(4, phases.Batches);
	}

	[Fact]
	public void PhasesDrawOpaqueThenMaskThenTransparent()
	{
		var drawer = new Recorder();
		var phases = Phases(drawer);
		phases[0].Transparent.Add(Item(0, 1));
		phases[0].AlphaMask.Add(Item(0, 2));
		phases[0].Opaque.Add(Item(0, 3));
		RenderPass pass = default;
		phases.Draw(ref pass, 0, new RenderErrors());
		Assert.Equal(["draw 0: 3", "draw 0: 2", "draw 0: 1"], drawer.Calls);
	}

	[Fact]
	public void DrawerThatThrowsInPrepareIsReportedAndNotDrawn()
	{
		Recorder bad = new() { FailPrepare = "no" }, good = new();
		var phases = Phases(bad, good);
		phases[0].Transparent.AddRange([Item(0, 0), Item(1, 1, 0, 1)]);
		var errors = new RenderErrors();
		phases.Prepare(errors);
		RenderPass pass = default;
		phases.Draw(ref pass, 0, errors);
		Assert.Equal(1, errors.Count);
		Assert.Single(bad.Calls);
		Assert.Equal(["prepare 0: 1", "draw 0: 100"], good.Calls);
	}

	[Fact]
	public void BeginEmptiesThePhasesOfEveryView()
	{
		var phases = Phases();
		phases[0].Transparent.Add(Item(0, 0));
		phases.Begin(2);
		phases[1].Opaque.Add(Item(0, 0));
		Assert.Empty(phases[0].Transparent);
		phases.Begin(1);
		phases.Begin(2);
		Assert.Empty(phases[1].Opaque);
	}

	[Fact]
	public void SortingAWarmPhaseAllocatesNothing()
	{
		var phases = Phases();
		var random = new Random(2);
		long allocated = 0;
		for (var frame = 0; frame < 5; frame++)
		{
			phases.Begin(1);
			for (var i = 0; i < 100_000; i++)
			{
				phases[0].Transparent.Add(Item(random.NextSingle(), i));
				phases[0].Opaque.Add(Item(0, i, (ulong)random.Next()));
			}
			var before = GC.GetAllocatedBytesForCurrentThread();
			phases.Sort();
			allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		}
		Assert.Equal(0, allocated);
	}
}
