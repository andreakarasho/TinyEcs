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
}
