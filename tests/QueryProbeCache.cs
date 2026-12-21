using TinyEcs.Bevy;

namespace TinyEcs.Tests;

// A by-id lookup reuses the last archetype's match: it must still follow entities that move to
// another archetype and archetypes made after the last lookup.
public class QueryProbeCacheTest
{
    private struct Position { public float X; }
    private struct Velocity { public float V; }

    [Fact]
    public void ByIdLookups_FollowArchetypeMovesAndNewArchetypes()
    {
        var app = new App();
        var world = app.GetWorld();
        var a = world.Entity().Set(new Position { X = 1 });
        var b = world.Entity().Set(new Position { X = 2 });

        var query = new Query<Data<Position>, Filter<With<Velocity>>>();
        query.Initialize(app);
        query.Fetch(app);

        Assert.False(query.TryGet(a.ID, out _));
        Assert.False(query.TryGet(b.ID, out _));

        a.Set(new Velocity { V = 3 });
        Assert.True(query.TryGet(a.ID, out _));
        Assert.False(query.TryGet(b.ID, out _));
        Assert.True(query.TryGet(a.ID, out _));

        b.Set(new Velocity { V = 4 });
        Assert.True(query.TryGet(b.ID, out _));

        a.Delete();
        Assert.False(query.TryGet(a.ID, out _));
        Assert.True(query.TryGet(b.ID, out _));
    }

    [Fact]
    public void Contains_FollowsArchetypeMovesAndDeadEntities()
    {
        var app = new App();
        var world = app.GetWorld();
        var a = world.Entity().Set(new Position { X = 1 });
        var b = world.Entity().Set(new Velocity { V = 2 });

        var query = new Query<Data<Position>>();
        query.Initialize(app);
        query.Fetch(app);

        Assert.True(query.Contains(a.ID));
        Assert.False(query.Contains(b.ID));
        Assert.False(query.Contains(0));

        b.Set(new Position { X = 3 });
        a.Unset<Position>();
        Assert.True(query.Contains(b.ID));
        Assert.False(query.Contains(a.ID));

        b.Delete();
        Assert.False(query.Contains(b.ID));

        // A row filter still has its say.
        var changed = new Query<Data<Velocity>, Filter<Without<Position>, Changed<Velocity>>>();
        changed.Initialize(app);
        changed.Fetch(app);
        a.Set(new Velocity { V = 4 });
        Assert.Equal(changed.TryGet(a.ID, out _), changed.Contains(a.ID));
    }

    // The bit test and the matched set must agree, for a query with a predicate too.
    [Fact]
    public void Matches_AgreesWithTheMatchedArchetypes()
    {
        using var world = new World();
        var pos = world.Entity().Set(new Position { X = 1 }).ID;
        var vel = world.Entity().Set(new Velocity { V = 1 }).ID;
        var both = world.Entity().Set(new Position { X = 1 }).Set(new Velocity { V = 1 }).ID;

        var without = world.QueryBuilder().With<Position>().Without<Velocity>().Build();
        Assert.Equal((true, false, false), (without.Matches(pos), without.Matches(vel), without.Matches(both)));

        var never = world.QueryBuilder().With<Position>().Where(_ => false, world.QueryBuilder()).Build();
        Assert.Equal((false, false), (never.Matches(pos), never.Matches(both)));
    }

    // Rebuilding every query's list on each move was a 5 ms spike in the client.
    [Fact]
    public void Entities_moving_between_known_archetypes_are_seen_without_a_rebuild()
    {
        using var world = new World();
        var e = world.Entity().Set(new Position { X = 1 });
        e.Set(new Velocity { V = 1 });
        e.Unset<Velocity>(); // Position + Velocity exists, empty

        var both = world.QueryBuilder().With<Position>().With<Velocity>().Build();
        var still = world.QueryBuilder().With<Position>().Without<Velocity>().Build();
        Assert.Equal((0, 1), (both.Count(), still.Count()));

        var version = world.StructuralChangeVersion;
        e.Set(new Velocity { V = 2 });
        Assert.Equal((1, 0), (both.Count(), still.Count()));
        e.Unset<Velocity>();
        Assert.Equal((0, 1), (both.Count(), still.Count()));
        Assert.Equal(version, world.StructuralChangeVersion);

        // Archetypes removed do change it.
        Assert.True(world.RemoveEmptyArchetypes() > 0);
        e.Set(new Velocity { V = 3 });
        Assert.Equal((1, 0), (both.Count(), still.Count()));
    }
}
