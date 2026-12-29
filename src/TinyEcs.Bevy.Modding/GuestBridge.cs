// The `app` bridge a WASM guest/mod calls back into (spawn / insert / remove / despawn,
// emit-event, resource set). Every type here is neutral — no
// wasmtime types, no generated bindings — so it compiles unchanged under the
// component backend, the relay backend (ModRelayBackend applies a mod's CommandBuffer
// through these Impl structs), and under WasmGuest. Each Impl
// struct exposes the guest-facing operations as concrete methods over neutral/BCL
// types (ModSchedule/ModObserverKind/ModQueryTerm, plain strings/spans).
//
// They share a per-mod ModHostContext (World + component registry + the list of
// systems the mod registered during setup). These methods run synchronously
// inside a guest call mid-system, so they touch the World directly (the documented
// carve-out); the runner systems are SingleThreaded to keep that safe.

using TinyEcs;
using TinyEcs.Bevy;

namespace TinyEcs.Bevy.Modding;

internal enum ModParamKind { Commands, Query, Res, ResMut, Events }

/// Events of one type sent since the owning system's last run (an Events param). A
/// host global observer pushes into Pending (ModHostContext.AddEventBuffer); each run
/// swaps Pending into Current.
internal sealed class ModEventBuffer
{
    // A guest that never runs (disabled, idle) must not grow this forever.
    private const int Cap = 1024;

    // Each event's value (Encoding.Typed).
    public readonly List<byte[]> Pending = new();
    public readonly List<byte[]> Current = new();

    public int Count => Current.Count;

    public void Push(ReadOnlySpan<byte> value)
    {
        if (Pending.Count == Cap)
            Pending.RemoveAt(0);
        Pending.Add(value.ToArray());
    }

    public void Swap()
    {
        Current.Clear();
        Current.AddRange(Pending);
        Pending.Clear();
    }
}

internal sealed class ModQuerySpec
{
    // All declared terms (used to compute the matching-entity snapshot).
    public readonly List<(string typePath, bool mut, ModQueryTermKind kind)> Terms = new();
    // ref/mut terms only, in declared order — defines query-result component index.
    public readonly List<(string typePath, bool mut)> Components = new();

    // Registry mappers resolved ONCE per spec. Both hot loops (BuildSnapshot filters
    // every term per candidate entity; the row builder serializes every read term per
    // row) used to hash the type-path string on each visit — O(entities x terms)
    // dictionary lookups per tick. A registry is built once per App and the wire id
    // space is interned in the mod's Handshake, so both are stable for the spec's life.
    private (IModComponent? Comp, ModQueryTermKind Kind)[]? _termMappers;
    // BuildSnapshot's archetype-query plan, built on first use (null = no plain term
    // to drive one: the per-entity path).
    internal ModSnapshotPlan? SnapshotPlan;
    internal bool SnapshotPlanBuilt;
    private (IModComponent Comp, ushort TypeId)[]? _rowMappers;

    // Parallel to Terms; null Comp = the path names nothing registered (BuildSnapshot
    // treats that as "matches only a Without term", same as the lookup it replaces).
    public (IModComponent? Comp, ModQueryTermKind Kind)[] TermMappers(ModComponentRegistry registry)
    {
        if (_termMappers != null)
            return _termMappers;
        var mappers = new (IModComponent?, ModQueryTermKind)[Terms.Count];
        for (var i = 0; i < Terms.Count; i++)
            mappers[i] = (registry.TryGet(Terms[i].typePath, out var comp) ? comp : null, Terms[i].kind);
        return _termMappers = mappers;
    }

    // Parallel to Components. Throws (not skips) on an unregistered read term: the row
    // builder emits one CompValue per read term in declaration order, so a hole would
    // shift every later positional accessor in the guest for the whole row.
    public (IModComponent Comp, ushort TypeId)[] RowMappers(
        ModComponentRegistry registry, Dictionary<string, ushort> pathToId, string systemName)
    {
        if (_rowMappers != null)
            return _rowMappers;
        var mappers = new (IModComponent, ushort)[Components.Count];
        for (var i = 0; i < Components.Count; i++)
        {
            var path = Components[i].typePath;
            if (!registry.TryGet(path, out var comp))
                throw new InvalidOperationException($"system '{systemName}': unregistered component '{path}'");
            mappers[i] = (comp, pathToId.TryGetValue(path, out var id) ? id : (ushort)0xFFFF);
        }
        return _rowMappers = mappers;
    }
}

internal sealed class ModParam
{
    public ModParamKind Kind;
    public ModQuerySpec? Query;     // set when Kind == Query
    public string? TypePath;        // set when Kind == Res / ResMut / Events
    public ModEventBuffer? Events;  // set when Kind == Events
}

internal sealed class ModSystemSpec
{
    public string Name = "";
    public ModSchedule Stage;
    public string? CustomStage;
    public readonly List<ModParam> Params = new();
    // These run before it, if they are of its schedule: ModHostContext.OrderSystems.
    public readonly List<ModSystemSpec> After = new();
    // Consecutive scheduler ticks every query param matched zero entities.
    // Drives the idle-skip in ModdingPlugin.RunSystemsForStage — crossing the
    // component boundary for a no-row tick is a wasted guest call per system.
    public int EmptyStreak;
    // The Changed / Added window of this mod system's query terms (see ModRunWindow).
    public ModRunWindow Window;
    // tinyecs-mod `system.run-on-change`: ModdingPlugin.ShouldSkipRun skips a run whose
    // inputs are all unchanged instead of applying the idle-skip.
    public bool RunOnChange;
    // The guest was called since setup (or since a failed call): the first run of a
    // run-on-change system is never skipped.
    public bool HasRun;
}

/// The (lastRun, thisRun] window a mod system's / observer's Changed and Added terms
/// filter on. lastRun = the runner system's own change tick at the previous EVALUATION
/// (closed even when the run was then skipped: the queries were still evaluated). NOTE:
/// the runner's OWN system tick, not World.CurrentTick — a sibling system of the same
/// parallel batch may have moved the global counter past it, and adopting that higher
/// value would silently swallow the sibling's writes. Before the first evaluation the
/// window reaches back the maximum comparable age, so the first run sees every change
/// made before it (Bevy initializes a system's last_run the same way).
internal struct ModRunWindow
{
    private uint _lastRun;
    private bool _closed;

    public readonly uint Since
        => _closed ? _lastRun : TinyEcs.Bevy.SystemTicks.Current - ChangeTick.MaxChangeAge;

    public void Close()
    {
        _lastRun = TinyEcs.Bevy.SystemTicks.Current;
        _closed = true;
    }
}

/// One Res / ResMut parameter's value across runs: the bytes it last observed, so a
/// backend can tell "unchanged since the previous run" (the run-on-change gate, the
/// relay's ResValue.unchanged) and answer `res.unchanged` (the value equals the one
/// `get` last returned). Grow-only, so steady state allocates nothing.
internal sealed class ModResValue
{
    private byte[] _bytes = Array.Empty<byte>();
    private int _length;
    private bool _known;
    private uint _gen;
    private uint _gotGen;
    private bool _got;

    public bool Present { get; private set; }

    /// Valid while Present, until the next Observe.
    public ReadOnlySpan<byte> Value => _bytes.AsSpan(0, _length);

    /// Records `value` (Encoding.Typed; ignored when absent) as the current value; true
    /// when it equals the previously observed one (absent == absent).
    public bool Observe(ReadOnlySpan<byte> value, bool present)
    {
        if (_known && present == Present && (!present || value.SequenceEqual(Value)))
            return true;
        if (present)
        {
            if (_bytes.Length < value.Length)
                _bytes = new byte[Math.Max(value.Length, _bytes.Length * 2)];
            value.CopyTo(_bytes);
            _length = value.Length;
        }
        else
        {
            _length = 0;
        }
        Present = present;
        _known = true;
        _gen++;
        return false;
    }

    /// The guest took the current value (a typed `get`).
    public void MarkGot()
    {
        _gotGen = _gen;
        _got = true;
    }

    /// `res.unchanged`: the current value is the one `get` last returned. Generation-
    /// based, so a change the guest never fetched (A -> B unseen -> A) still reads as
    /// changed — never a stale cache, at worst one extra parse.
    public bool UnchangedSinceGot => _got && _gotGen == _gen;

    /// After a failed guest call: nothing is assumed delivered any more.
    public void Forget()
    {
        _known = false;
        _got = false;
    }
}

internal sealed class ModObserverSpec
{
    public string Name = "";                       // guest export to call on fire
    public ModObserverKind Kind;
    public string? TypePath;                        // component/event path for Insert/Remove/Custom
    // The observer's own system parameters after the trigger (queries / res / events),
    // evaluated per fire like a system's. Same window bookkeeping as ModSystemSpec.
    public readonly List<ModParam> Params = new();
    public ModRunWindow Window;
    // Packet only: the direction it sees and the message ids (byte 0) as a 256-bit set.
    public ModPacketDirection PacketDirection;
    public readonly ulong[] PacketIds = new ulong[4];

    /// No ids = every id.
    public void SetPacketFilter(ModPacketDirection dir, ReadOnlySpan<byte> ids)
    {
        PacketDirection = dir;
        if (ids.IsEmpty)
            PacketIds.AsSpan().Fill(ulong.MaxValue);
        foreach (var id in ids)
            PacketIds[id >> 6] |= 1UL << (id & 63);
    }

    public bool SeesPacket(ModPacketDirection dir, byte id)
        => PacketDirection == dir && (PacketIds[id >> 6] & (1UL << (id & 63))) != 0;
}

/// Shared glue for one mod instance. Public so a host can configure per-mod
/// behaviour (extra linker imports, input wiring) from a ModdingConfig hook.
public sealed class ModHostContext
{
    public World World = null!;
    public ModComponentRegistry Registry = null!;
    // Manifest name of the mod this context belongs to — diagnostics raised deep in
    // the guest-call path (a rejected command, a bad payload) name the mod.
    public string Name = "";
    // Index of this mod among the loaded runtimes — stamped onto every ModEntity
    // this mod spawns (ModEntity.Slot) so the host can scope a mod's entities for
    // disable/reload teardown without touching other mods' entities.
    public int Slot;
    // The host App — used to resolve singleton resources lazily at call time.
    // Absent in bare unit-test apps, so every use is guarded by HasResource.
    public App? App;
    // Which entities this mod may insert into / remove from / despawn / reparent besides
    // its own (ModEntity.Slot == Slot). Null = any entity of the host. Hidden ones and those of
    // another mod are never writable. See ModWriteGuard.
    public Func<ulong, bool>? HostEntityWritable;
    // Ids this mod spawned. Not ModEntity: that stamp is deferred while the mod's
    // commands apply, so a same-frame spawn wouldn't be recognised yet.
    // ponytail: ids the host despawns stay listed; ids are generational, so a stale
    // one never matches a new entity — only memory, cleared on reload.
    internal readonly HashSet<ulong> Spawned = new();
    // The mod's commands are being applied. What they cause must not call the mod: its next
    // commands would mix with those being read. See ModPacketChain.Run.
    internal bool Applying;
    // Optional host hook to consume a mouse button (the input-override capability).
    // The generic lib has no input model of its own; the host wires this.
    public Action<byte>? ConsumeMouse;
    // Keyboard half of the input-override capability (consume a key this frame).
    public Action<uint>? ConsumeKeyboard;
    // Union of the PacketObservers' id sets — ModPacketChain's cheap pre-check: 256
    // bits per direction, Incoming words 0..3, Outgoing 4..7. Cleared on reload.
    internal readonly ulong[] PacketInterest = new ulong[8];
    // The Events-param buffers of the mod's setup, by event path. A host observer can't be
    // unregistered, so each path has one, which a reloaded mod uses again.
    private readonly Dictionary<string, List<ModEventBuffer>> _eventBuffers = new();
    internal readonly List<ModSystemSpec> Systems = new();
    // Systems bucketed by stage so the per-frame runner does a dict lookup
    // instead of scanning every system and filtering. Populated in AddSystems;
    // per-stage insertion order preserved (declaration order within a stage).
    internal readonly Dictionary<ModSchedule, List<ModSystemSpec>> SystemsByStage = new();
    // Observers the mod registered during setup; wired to host global observers
    // after setup (see ModdingPlugin.RegisterModObservers).
    internal readonly List<ModObserverSpec> Observers = new();
    // Packet observers in declaration order — never wired to host observers; the
    // packet chain calls them directly.
    internal readonly List<ModObserverSpec> PacketObservers = new();

    internal ModEventBuffer AddEventBuffer(string path)
    {
        if (!_eventBuffers.TryGetValue(path, out var buffers))
        {
            buffers = new();
            if (App != null)
                Registry.BinaryEvent(path).Observe(App, () => buffers.Count > 0, (_, value) =>
                {
                    foreach (var b in buffers)
                        b.Push(value);
                });
            _eventBuffers[path] = buffers;
        }
        var buffer = new ModEventBuffer();
        buffers.Add(buffer);
        return buffer;
    }

    // The mod reloads or goes: nobody reads its buffers any more.
    internal void ClearEventBuffers()
    {
        foreach (var buffers in _eventBuffers.Values)
            buffers.Clear();
    }

    // At the end of setup: as declared, but for what after / before ask.
    internal void OrderSystems()
    {
        foreach (var (stage, systems) in SystemsByStage)
        {
            var ordered = new List<ModSystemSpec>(systems.Count);
            var begun = new HashSet<ModSystemSpec>();
            foreach (var system in systems)
                Add(system);
            SystemsByStage[stage] = ordered;

            void Add(ModSystemSpec system)
            {
                if (!begun.Add(system))
                {
                    if (!ordered.Contains(system))
                        throw new InvalidOperationException($"system '{system.Name}' is after itself");
                    return;
                }
                foreach (var other in system.After)
                {
                    if (systems.Contains(other))
                        Add(other);
                }
                ordered.Add(system);
            }
        }
    }

    internal void AddObserver(ModObserverSpec spec)
    {
        if (spec.Kind != ModObserverKind.Packet)
        {
            Observers.Add(spec);
            return;
        }
        PacketObservers.Add(spec);
        var baseWord = (int)spec.PacketDirection * 4;
        for (var i = 0; i < 4; i++)
            PacketInterest[baseWord + i] |= spec.PacketIds[i];
    }
}

internal struct AppImpl(ModHostContext ctx)
{
    public void AddSystems(ModSchedule schedule, string? customStage, ReadOnlySpan<SystemImpl> systems)
    {
        foreach (var s in systems)
        {
            var spec = s.Spec;
            spec.Stage = schedule;
            spec.CustomStage = customStage;
            ctx.Systems.Add(spec);
            if (!ctx.SystemsByStage.TryGetValue(spec.Stage, out var bucket))
                ctx.SystemsByStage[spec.Stage] = bucket = new List<ModSystemSpec>();
            bucket.Add(spec);
        }
    }

    public void AddObserver(string name, ModObserverKind kind, string? typePath)
        => ctx.AddObserver(new ModObserverSpec { Name = name, Kind = kind, TypePath = typePath });

    public void AddPacketObserver(string name, ModPacketDirection dir, ReadOnlySpan<byte> ids)
    {
        var spec = new ModObserverSpec { Name = name, Kind = ModObserverKind.Packet };
        spec.SetPacketFilter(dir, ids);
        ctx.AddObserver(spec);
    }
}

internal struct SystemImpl
{
    public readonly ModSystemSpec Spec;

    public SystemImpl(string name) => Spec = new ModSystemSpec { Name = name };

    public void AddCommands() => Spec.Params.Add(new ModParam { Kind = ModParamKind.Commands });

    public void AddQuery(ReadOnlySpan<ModQueryTerm> query)
    {
        var q = new ModQuerySpec();
        foreach (var qf in query)
        {
            switch (qf.Kind)
            {
                case ModQueryTermKind.Ref:
                    q.Terms.Add((qf.TypePath, false, qf.Kind));
                    q.Components.Add((qf.TypePath, false));
                    break;
                case ModQueryTermKind.Mut:
                    q.Terms.Add((qf.TypePath, true, qf.Kind));
                    q.Components.Add((qf.TypePath, true));
                    break;
                // Changed is BOTH a filter term (Terms, so BuildSnapshot applies the
                // change gate) and a read term (Components, so the row carries the
                // payload) — the guest sees it interleaved with Ref/Mut in declaration
                // order, exactly like a Ref.
                case ModQueryTermKind.Changed:
                case ModQueryTermKind.Added:
                    q.Terms.Add((qf.TypePath, false, qf.Kind));
                    q.Components.Add((qf.TypePath, false));
                    break;
                case ModQueryTermKind.With:
                    q.Terms.Add((qf.TypePath, false, qf.Kind));
                    break;
                case ModQueryTermKind.Without:
                    q.Terms.Add((qf.TypePath, false, qf.Kind));
                    break;
            }
        }
        Spec.Params.Add(new ModParam { Kind = ModParamKind.Query, Query = q });
    }

    public void AddRes(string path, bool mutable)
        => Spec.Params.Add(new ModParam { Kind = mutable ? ModParamKind.ResMut : ModParamKind.Res, TypePath = path });

    public void AddEvents(ModHostContext ctx, string path)
        => Spec.Params.Add(EventsParam(ctx, path));

    internal static ModParam EventsParam(ModHostContext ctx, string path)
        => new() { Kind = ModParamKind.Events, TypePath = path, Events = ctx.AddEventBuffer(path) };

    public void After(SystemImpl other) => Spec.After.Add(other.Spec);
    public void Before(SystemImpl other) => other.Spec.After.Add(Spec);
}

/// One component of a spawn / insert: its Encoding.Typed value (empty for a tag), applied
/// through the path's binary view.
internal readonly record struct ModPayload(string Path, ReadOnlyMemory<byte> Data, IModBinaryComponent Binary);

// Internal: the lib tests drive it directly via InternalsVisibleTo (see the csproj).
internal struct CommandsImpl(ModHostContext ctx, ModEntityResolver? resolve = null)
{
    public EntityCommandsImpl SpawnEmpty()
    {
        var ent = ctx.World.Entity();
        ent.Set(new ModEntity { Slot = (byte)ctx.Slot });
        ctx.Spawned.Add(ent.ID);
        return new EntityCommandsImpl(ctx, ent.ID, resolve);
    }

    public EntityCommandsImpl Spawn(ReadOnlySpan<ModPayload> bundle)
    {
        var e = SpawnEmpty();
        e.Insert(bundle);
        return e;
    }

    public EntityCommandsImpl EntityById(ulong id) => new EntityCommandsImpl(ctx, id, resolve);

    // Singleton-resource write by type-path (the "change resource" capability). The
    // calling mod's name rides along: a resource holding per-mod state serves this mod's
    // slice (see IModResourceOf); every other mapper ignores it.
    public void ResourceSet(IModBinaryResource codec, ReadOnlySpan<byte> value)
    {
        if (ctx.App != null)
            codec.Set(ctx.App, value, ctx.Name);
    }

    // Input override — consume a mouse button this frame. The lib owns no input
    // model; route to the host's hook (no-op if the host didn't wire one).
    public void InputConsumeMouse(byte button) => ctx.ConsumeMouse?.Invoke(button);

    // Keyboard half of the input override — same routing (no-op if unwired).
    public void InputConsumeKeyboard(uint key) => ctx.ConsumeKeyboard?.Invoke(key);

    // Emit a host-registered event. Fires as a typed host trigger (On<T>), so host
    // systems and any mod observing it both receive it.
    public void EmitEvent(IModBinaryEvent codec, ulong entity, ReadOnlySpan<byte> value)
        => codec.Emit(ctx.World, entity, value, resolve);
}

internal static class ModWriteGuard
{
    // Throws (the per-command guards log it with the mod's name) when `entity` is hidden, of
    // another mod, or refused by the host.
    public static void Require(ModHostContext ctx, ulong entity)
    {
        if (!ctx.World.Exists(entity))
            return;
        var allowed = !ctx.World.Has<ModHidden>(entity)
            && (ctx.Spawned.Contains(entity)
                || (!ctx.World.Has<ModEntity>(entity) && ctx.HostEntityWritable?.Invoke(entity) != false));
        if (!allowed)
            throw new InvalidOperationException($"mod '{ctx.Name}' may not modify entity {entity}");
    }
}

internal struct EntityCommandsImpl(ModHostContext ctx, ulong entity, ModEntityResolver? resolve = null)
{
    public ulong Id => entity;

    // Exists-guarded like Remove/AddChild/Despawn: a guest's insert routinely names an
    // entity that died between the pushed query snapshot and this apply (or an
    // unresolvable temp ref, which ModAbiRunner.Resolve maps to 0). World.Set panics on a
    // dead id, and that throw escapes the whole CommandBuffer — every later command in
    // the buffer would be silently dropped.
    public void Insert(ReadOnlySpan<ModPayload> bundle)
    {
        if (!ctx.World.Exists(entity))
            return;
        ModWriteGuard.Require(ctx, entity);
        foreach (var p in bundle)
            p.Binary.Set(ctx.World, entity, p.Data.Span, resolve);
    }

    public void Remove(ReadOnlySpan<string> bundle)
    {
        ModWriteGuard.Require(ctx, entity);
        foreach (var typePath in bundle)
            if (ctx.Registry.TryGet(typePath, out var comp) && ctx.World.Exists(entity))
            {
                if (comp.ReadOnly)
                    throw new InvalidOperationException($"remove: '{typePath}' is read-only");
                comp.Remove(ctx.World, entity);
            }
    }

    // `entity` is the parent (this entity-commands' entity); add `child` under it.
    public void AddChild(ulong child, uint index)
    {
        if (!ctx.World.Exists(entity) || !ctx.World.Exists(child))
            return;
        ModWriteGuard.Require(ctx, entity);
        ModWriteGuard.Require(ctx, child);
        ctx.World.AddChild(entity, child, index >= int.MaxValue ? -1 : (int)index);
    }

    public void Despawn()
    {
        if (!ctx.World.Exists(entity))
            return;
        ModWriteGuard.Require(ctx, entity);
        ctx.Spawned.Remove(entity);
        ctx.World.Delete(entity);
    }
}
