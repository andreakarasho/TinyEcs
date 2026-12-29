using System.Diagnostics;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Modding;
using Xunit;

namespace TinyEcs.Bevy.Modding.Tests;

// What a mod does to its host when it means harm, or is only broken. fixtures/hostile_guest.wasm
// reads its misdeed from mode.txt in its folder (fixtures/hostile-guest/src/lib.rs). Without its
// fix some of these end the test process, which no test can catch.
public sealed class HostileModTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tinyecs-hm-" + Guid.NewGuid().ToString("N"));
    private string ModFolder => Path.Combine(_root, "mods");
    private string Wasm => Path.Combine(ModFolder, "hostile", "mod.wasm");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "fixtures", file);

    private App NewApp(string mode, Action<ModdingConfig>? configure = null, bool posReadOnly = false, string wasm = "mod.wasm")
    {
        var dir = Path.Combine(ModFolder, "hostile");
        Directory.CreateDirectory(dir);
        File.Copy(Fixture("hostile_guest.wasm"), Path.Combine(dir, "mod.wasm"), overwrite: true);
        File.WriteAllText(Path.Combine(dir, "mode.txt"), mode);
        File.WriteAllText(Path.Combine(dir, "mod.json"), $$"""{ "name": "hostile", "version": "1", "wasm": "{{wasm}}" }""");

        var config = new ModdingConfig { ModFolder = ModFolder };
        config.Registry.Pos(readOnly: posReadOnly).Event<WitPing>("test/ping", Codecs.WritePing, Codecs.ReadPing);
        config.ComponentImports.Add(TestValuesHost.Define);
        configure?.Invoke(config);
        var app = new App(ThreadingMode.Single);
        app.AddResource(config);
        app.AddPlugin<ModdingPlugin>();
        return app;
    }

    private static ModInfo Mod(App app) => Assert.Single(app.GetResource<ModControl>().Mods);

    [Theory]
    [InlineData("late-system")]
    [InlineData("late-observer")]
    public void Nothing_can_be_declared_after_setup(string mode)
    {
        var app = NewApp(mode);
        app.RunStartup();
        app.Update();

        Assert.Contains("only in setup", Mod(app).LastError);
        app.Update();
    }

    [Fact]
    public void Systems_that_wait_for_each_other_fail_the_load()
    {
        var app = NewApp("cycle");
        app.RunStartup();
        Assert.Empty(app.GetResource<ModControl>().Mods);
    }

    [Fact]
    public void Enable_after_a_failed_reload_loads_the_mod_again()
    {
        var app = NewApp("");
        app.RunStartup();
        var control = app.GetResource<ModControl>();

        File.Copy(Fixture("component_guest_missing_export.wasm"), Wasm, overwrite: true);
        control.Reload(0);
        app.Update();
        Assert.False(Mod(app).Enabled);

        control.Enable(0);
        app.Update();
        app.Update();
        Assert.False(Mod(app).Enabled); // still broken

        File.Copy(Fixture("hostile_guest.wasm"), Wasm, overwrite: true);
        control.Enable(0);
        app.Update();
        app.Update();
        Assert.True(Mod(app).Enabled);
        Assert.Equal("", Mod(app).LastError);
        Assert.Single(app.GetResource<ModRuntimes>()[0].Context.Systems);
    }

    [Fact]
    public void A_mod_that_failed_to_reload_can_be_unloaded()
    {
        var app = NewApp("");
        app.RunStartup();
        File.WriteAllBytes(Wasm, [0x00, 0x61, 0x73, 0x6D, 0x0D, 0x00, 0x01, 0x00, 0xFF]); // a component, but no more
        var control = app.GetResource<ModControl>();
        control.Reload(0);
        app.Update();
        control.Unload(0);
        app.Update();

        Assert.Empty(control.Mods);
        Assert.Equal(0, app.GetResource<ModRuntimes>().Count);
    }

    [Fact]
    public void A_packet_sent_for_a_command_of_a_mod_skips_its_observers()
    {
        var app = NewApp("packets");
        var verdicts = new List<ModPacketVerdict>();
        app.AddObserver<On<WitPing>>(_ =>
            verdicts.Add(app.GetResource<ModPacketChain>().Run(ModPacketDirection.Outgoing, new byte[] { 1 }, null, out var _)));
        app.RunStartup();
        app.Update();
        app.Update();

        Assert.Equal(new[] { ModPacketVerdict.Pass }, verdicts);
        Assert.Equal("", Mod(app).LastError);
        // Any other packet reaches them: `on-out` blocks it, and sends another ping.
        Assert.Equal(ModPacketVerdict.Block, app.GetResource<ModPacketChain>().Run(ModPacketDirection.Outgoing, new byte[] { 1 }, null, out _));
    }

    [Fact]
    public void An_observer_that_wakes_itself_does_not_hold_the_frame()
    {
        var app = NewApp("endless-events");
        var pings = 0;
        app.AddObserver<On<WitPing>>(_ =>
        {
            if (++pings > 1000)
                throw new InvalidOperationException("endless");
        });
        app.RunStartup();
        app.Update();
        app.Update();
        var before = pings;
        app.Update();

        Assert.InRange(pings, before + 1, before + 6); // at most one for each time the fires are handed out
        Assert.True(Mod(app).Enabled);
    }

    [Fact]
    public void A_call_that_does_not_end_is_stopped()
    {
        var app = NewApp("endless-loop", c => c.MaxCallTime = TimeSpan.FromSeconds(0.3));
        app.RunStartup();
        app.GetWorld().Entity().Set(new WitPos()); // or the system is skipped in most frames
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < ModdingPlugin.MaxModFailures; i++)
            app.Update();

        Assert.False(Mod(app).Enabled);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.2, 5); // one limit, not one for each frame
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(1024, true)]
    public void A_mod_gets_no_more_memory_than_allowed(int megabytes, bool enough)
    {
        var app = NewApp("memory", c => c.MaxMemory = (long)megabytes << 20);
        app.RunStartup();
        app.Update();

        Assert.Equal(enough, Mod(app).LastError == "");
    }

    [Fact]
    public void A_manifest_cannot_name_a_module_outside_its_folder()
    {
        var app = NewApp("", wasm: "../../outside/mod.wasm");
        Directory.CreateDirectory(Path.Combine(_root, "outside"));
        File.Copy(Wasm, Path.Combine(_root, "outside", "mod.wasm"));
        File.WriteAllText(Path.Combine(_root, "outside", "mode.txt"), "");
        app.RunStartup();

        Assert.Empty(app.GetResource<ModControl>().Mods);
    }

    [Fact]
    public void A_module_in_a_folder_of_the_mod_loads()
    {
        var app = NewApp("", wasm: "bin/mod.wasm");
        var bin = Directory.CreateDirectory(Path.Combine(ModFolder, "hostile", "bin")).FullName;
        File.Move(Wasm, Path.Combine(bin, "mod.wasm"));
        File.WriteAllText(Path.Combine(bin, "mode.txt"), "");
        app.RunStartup();

        Assert.True(Mod(app).Enabled);
    }

    [Fact]
    public void A_mod_whose_observers_cannot_be_wired_does_not_run()
    {
        var app = NewApp("unknown-observer", c => c.DisabledMods.Add("hostile"));
        app.RunStartup();
        app.Update();

        Assert.Empty(app.GetResource<ModControl>().Mods);
        Assert.Equal(0, app.GetResource<ModRuntimes>().Count);
    }

    [Fact]
    public void A_read_only_component_is_not_removed()
    {
        var app = NewApp("remove", posReadOnly: true);
        app.RunStartup();
        var e = app.GetWorld().Entity().Set(new WitPos { X = 1 }).ID;
        app.Update();

        Assert.True(app.GetWorld().Has<WitPos>(e));
    }

    [Fact]
    public void A_writable_component_is_removed()
    {
        var app = NewApp("remove");
        app.RunStartup();
        var e = app.GetWorld().Entity().Set(new WitPos { X = 1 }).ID;
        app.Update();

        Assert.False(app.GetWorld().Has<WitPos>(e));
    }
}
