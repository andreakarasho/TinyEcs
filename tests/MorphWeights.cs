using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public sealed class MorphWeightsTests
{
	private readonly App _app = new(ThreadingMode.Single);
	private readonly World _world;

	public MorphWeightsTests()
	{
		_app.AddPlugin(new MorphWeightsPlugin());
		_world = _app.GetWorld();
	}

	[Fact]
	public void CopiesWhatItGets()
	{
		float[] given = [1, 2, 3];
		var weights = new MorphWeights(given);
		given[1] = 9;

		Assert.Equal([1, 2, 3], weights.Weights.ToArray());
		weights[2] = 5;
		Assert.Equal([1, 2, 5], weights.Weights.ToArray());
		Assert.Throws<IndexOutOfRangeException>(() => weights[3]);
	}

	[Fact]
	public void DefaultHasNone()
	{
		Assert.True(default(MorphWeights).Weights.IsEmpty);
		Assert.True(new MorphWeights().Weights.IsEmpty);

		// Nor does it need an entity of its own.
		var entity = _world.Entity().Set(default(MorphWeights));
		_app.Update();
		Assert.True(entity.Get<MorphWeights>().Weights.IsEmpty);
	}

	[Fact]
	public void SameValueForManyIsOneEach()
	{
		var value = new MorphWeights(0, 0);
		List<ulong> faces = [];
		_app.AddSystem((Commands commands) =>
		{
			for (var i = 0; i < 100; i++)
				faces.Add(commands.Spawn().Insert(value).Id);
		}).InStage(Stage.Startup).Build();
		_app.Update();

		_world.Get<MorphWeights>(faces[40])[0] = 1;

		Assert.Equal(faces.Select(face => face == faces[40] ? 1f : 0), faces.Select(face => _world.Get<MorphWeights>(face)[0]));
	}

	[Fact]
	public void InPlaceCopiesAreSeparated()
	{
		var a = _world.Entity().Set(new MorphWeights(1, 1));
		var b = _world.Entity().Set(new MorphWeights(2, 2));
		_app.AddSystem((Query<Data<MorphWeights>> all) =>
		{
			var (_, from) = all.Get(b.ID);
			var (_, to) = all.Get(a.ID);
			to.Ref = from.Ref;
		}).InStage(Stage.Update).Build();
		_app.Update();
		Assert.Equal((2f, 2f), (a.Get<MorphWeights>()[0], b.Get<MorphWeights>()[0]));

		a.Get<MorphWeights>()[0] = 5;
		Assert.Equal((5f, 2f), (a.Get<MorphWeights>()[0], b.Get<MorphWeights>()[0]));
		b.Get<MorphWeights>()[1] = 7;
		Assert.Equal((2f, 7f), (a.Get<MorphWeights>()[1], b.Get<MorphWeights>()[1]));
	}

	[Fact]
	public void TakenOverWhenTheFirstIsGone()
	{
		var value = new MorphWeights(1);
		var first = _world.Entity().Set(value);
		_app.Update();
		first.Delete();

		var last = _world.Entity().Set(value);
		_app.Update();

		// No copy: what is written behind the value is seen.
		value[0] = 3;
		Assert.Equal(3, last.Get<MorphWeights>()[0]);
	}
}
