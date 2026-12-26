using System.Buffers;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Modding;
using Wasmtime;
using Xunit;

namespace TinyEcs.Bevy.Modding.Tests;

public struct PkPoint { public int X, Y, Z; }

// Columns as one list of 64-bit words (ComponentModQuery.PackedColumn / SetPackedColumn).
// fixtures/packed_guest.wasm adds test/vel to test/pos and 1 to the Z of test/point.
public sealed unsafe class PackedColumnTests : IDisposable
{
    private readonly string _modFolder = Path.Combine(Path.GetTempPath(), "tinyecs-pk-" + Guid.NewGuid().ToString("N"));

    // Called with the query of `drift` before the mod gets its first column.
    private Action<ComponentModQuery>? _during;

    public void Dispose()
    {
        try { Directory.Delete(_modFolder, recursive: true); } catch (IOException) { }
    }

    private App NewApp(ModBinaryWrite<PkPoint>? writePoint = null, ModBinaryRead<PkPoint>? readPoint = null)
    {
        var dir = Path.Combine(_modFolder, "packed");
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "fixtures", "packed_guest.wasm"), Path.Combine(dir, "mod.wasm"));
        File.WriteAllText(Path.Combine(dir, "mod.json"), """{ "name": "packed", "version": "0.1.0", "wasm": "mod.wasm" }""");

        var config = new ModdingConfig { ModFolder = _modFolder };
        config.Registry
            .Component("test/pos", new ModComponent<CmPos>(), CmCodecs.WriteXY, CmCodecs.ReadXY)
            .Component("test/vel", new ModComponent<CmVel>(), CmCodecs.WriteVel, CmCodecs.ReadVel)
            .Component("test/point", new ModComponent<PkPoint>(), writePoint ?? WritePoint, readPoint ?? ReadPoint);
        config.ComponentImports.Add(imports =>
        {
            using var i = imports.DefineInstance("test:packed/columns@0.1.0");
            i.DefineFunction("read", (_, args, results, cx) =>
            {
                var q = imports.Query(args[0].ToResourceRep(cx));
                var path = args[2].ToStringValue();
                if (path == "test/pos")
                    _during?.Invoke(q);
                results[0] = q.PackedColumn(args[1].ToByte(), path);
            });
            i.DefineFunction("write", (_, args, _, cx) =>
                imports.Query(args[0].ToResourceRep(cx)).SetPackedColumn(args[1].ToByte(), args[2].ToStringValue(), args[3]));
        });
        var app = new App(ThreadingMode.Single);
        app.AddResource(config);
        app.AddPlugin<ModdingPlugin>();
        return app;
    }

    private static void WritePoint(in PkPoint v, IBufferWriter<byte> w) { ModBinary.S32(w, v.X); ModBinary.S32(w, v.Y); ModBinary.S32(w, v.Z); }
    private static PkPoint ReadPoint(ref ModBinaryReader r, ModEntityResolver? _) => new() { X = r.S32(), Y = r.S32(), Z = r.S32() };

    private static ulong Mover(World world, int x, int y, int dx, int dy)
        => world.Entity().Set(new CmPos { X = x, Y = y }).Set(new CmVel { X = dx, Y = dy }).ID;

    private static ComponentValue Words(params ulong[] words)
    {
        var list = new ListBuilder(words.Length);
        for (var i = 0; i < words.Length; i++)
            list[i] = ComponentValue.CreateUInt64(words[i]);
        return new ComponentValue(list, externallyOwned: true);
    }

    private static ulong Word(int x, int y) => (uint)x | (ulong)(uint)y << 32;

    private static void NothingFailed(App app)
    {
        var info = Assert.Single(app.GetResource<ModControl>().Mods);
        Assert.True(info.Enabled, info.LastError);
        Assert.Equal("", info.LastError);
    }

    [Fact]
    public void A_mod_reads_and_writes_whole_columns()
    {
        var app = NewApp();
        var world = app.GetWorld();
        var a = Mover(world, 1, -2, 3, -4);
        var b = Mover(world, int.MaxValue, 5, 0, -6);
        world.Entity(b).Set(new CmFrozen()); // another archetype
        app.RunStartup();

        app.Update();
        app.Update();

        Assert.Equal(new CmPos { X = 7, Y = -10 }, world.Get<CmPos>(a));
        Assert.Equal(new CmPos { X = int.MaxValue, Y = -7 }, world.Get<CmPos>(b));
        NothingFailed(app);
    }

    [Fact]
    public void A_value_that_does_not_fill_its_words_is_padded()
    {
        var app = NewApp();
        var world = app.GetWorld();
        var a = world.Entity().Set(new PkPoint { X = 1, Y = 2, Z = -3 }).ID;
        var b = world.Entity().Set(new PkPoint { X = -4, Y = 5, Z = 6 }).ID;
        app.RunStartup();

        app.Update();
        app.Update();

        Assert.Equal(new PkPoint { X = 1, Y = 2, Z = -1 }, world.Get<PkPoint>(a));
        Assert.Equal(new PkPoint { X = -4, Y = 5, Z = 8 }, world.Get<PkPoint>(b));
        NothingFailed(app);
    }

    // The mod writes the whole column back: who watches for changes sees only the real ones.
    [Fact]
    public void Only_a_row_that_differs_is_written()
    {
        var app = NewApp();
        var world = app.GetWorld();
        var moves = Mover(world, 0, 0, 1, 0);
        Mover(world, 9, 9, 0, 0);
        var written = new List<ulong>();
        app.AddObserver<OnInsert<CmPos>>(t => written.Add(t.EntityId));
        app.RunStartup();
        app.Update();
        written.Clear();

        app.Update();

        Assert.Equal([moves], written);
        Assert.Equal(2, world.Get<CmPos>(moves).X);
    }

    // A row is compared when the write is applied, not when it is queued: an earlier write of
    // the same call has changed it by then.
    [Fact]
    public void Writes_of_a_call_are_applied_in_their_order()
    {
        var app = NewApp();
        var world = app.GetWorld();
        var e = Mover(world, 4, 4, 0, 0);
        _during = q => q.SetBytes(e, 0, "test/pos", Bin.Encode(CmCodecs.WriteXY, new CmPos { X = 50 }));
        app.RunStartup();

        app.Update();

        Assert.Equal(new CmPos { X = 4, Y = 4 }, world.Get<CmPos>(e));
        NothingFailed(app);
    }

    [Fact]
    public void A_row_that_cannot_be_written_does_not_stop_the_others()
    {
        var app = NewApp(readPoint: static (ref ModBinaryReader r, ModEntityResolver? _) =>
            ReadPoint(ref r, null) is { X: not 13 } v ? v : throw new InvalidOperationException("unlucky"));
        var world = app.GetWorld();
        var all = new[] { 1, 13, 2 }.Select(x => world.Entity().Set(new PkPoint { X = x }).ID).ToArray();
        app.RunStartup();

        app.Update();

        Assert.Equal([1, 0, 1], all.Select(e => world.Get<PkPoint>(e).Z));
        NothingFailed(app);
    }

    [Fact]
    public void Values_of_different_sizes_are_refused()
    {
        var app = NewApp(writePoint: static (in PkPoint v, IBufferWriter<byte> w) => ModBinary.String(w, new string('x', v.X)));
        var world = app.GetWorld();
        world.Entity().Set(new PkPoint { X = 1 });
        world.Entity().Set(new PkPoint { X = 2 });
        app.RunStartup();

        app.Update();

        Assert.Contains("packed column: the values of 'test/point' differ in size (5 and 6 bytes)", Assert.Single(app.GetResource<ModControl>().Mods).LastError);
    }

    [Fact]
    public void A_wrong_write_is_refused_and_changes_nothing()
    {
        var app = NewApp();
        var world = app.GetWorld();
        var e = Mover(world, 1, 1, 0, 0);
        Mover(world, 2, 2, 0, 0);
        var errors = new List<string>();
        _during = q =>
        {
            void Refused(int term, string path, params ulong[] words)
            {
                var list = Words(words);
                errors.Add(Assert.Throws<InvalidOperationException>(() => q.SetPackedColumn(term, path, list)).Message);
                list.Dispose();
            }
            Refused(0, "test/pos", Word(8, 8));
            Refused(0, "test/pos", 1, 2, 3, 4);
            Refused(0, "test/pos");
            Refused(1, "test/vel", 1, 2);
            Refused(0, "test/vel", 1, 2);
        };
        app.RunStartup();

        app.Update();

        Assert.Equal(
        [
            "set-packed-column: 'test/pos' takes 1 word for each of 2 entities, not 1 in all",
            "set-packed-column: 'test/pos' takes 1 word for each of 2 entities, not 4 in all",
            "set-packed-column: 'test/pos' takes 1 word for each of 2 entities, not 0 in all",
            "set-packed-column(1): test/vel is not a `mut` term",
            "set-packed-column(0): that term reads test/pos, not test/vel",
        ], errors);
        Assert.Equal(new CmPos { X = 1, Y = 1 }, world.Get<CmPos>(e));
        NothingFailed(app);
    }
}
