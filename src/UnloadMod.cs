using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using Meitou.Simulation.Population;

namespace Unload;

// Unload: everyone empties their bags into the right chests, and the same items end up together
public sealed class UnloadMod : IMod
{
    internal static readonly UnloadSettings Settings = new();

    public void Initialize(ModContext context)
    {
        Look.Warm();
        context.AddSettings(Settings);
        context.RegisterCommand("unload.go", new GoCodec());
        context.RegisterCommand("unload.lock", new LockCodec());
        context.RegisterSnapshotExtra("unload.view", new SharedCodec<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>());
        context.AddSystem("unload", build =>
        {
            var population = build.Find<PopulationSystem>();
            return new UnloadClans(() => new UnloadSystem(population, context.Folder));
        }, SystemAnchor.End);
        context.AddFrame(frame => UnloadSystem.Receive(frame.Snapshot));
        var window = new UnloadWindow(context);
        window.Register();
        context.AddFrame(window.Frame);
        context.AddKeyAction("open", "Open Unload", _ => window.Toggle());
        context.AddUi(new UnloadUi());
    }
}

// Shown in the game under Settings, Mods
public sealed class UnloadSettings
{
    [Setting("Food to keep", Hint = "How many pieces of food everyone keeps on them", Min = 0, Max = 20, Step = 1)]
    public int Food { get; set; } = 3;

    [Setting("First aid to keep", Hint = "How many of each kind of kit everyone keeps: first aid, splints and repair kits", Min = 0, Max = 10, Step = 1)]
    public int Kits { get; set; } = 2;
}

// Refresh only counts again, for a window that is open while the game is paused
public enum Go : byte { Stop, Unload, Tidy, Refresh }

public sealed record GoCommand(Go What) : SimCommand, IPausedCommand;

// Chest "" with On false: unlock them all
public sealed record LockCommand(string Chest, bool On) : SimCommand, IPausedCommand;

sealed class GoCodec : ICommandCodec<GoCommand>
{
    public void Write(BinaryWriter writer, GoCommand command) => writer.Write((byte)command.What);

    public GoCommand Read(BinaryReader reader, long tick)
    {
        var what = (Go)reader.ReadByte();
        if (what > Go.Refresh) throw new InvalidDataException("Unknown unload command.");
        return new GoCommand(what) { Tick = tick };
    }
}

sealed class LockCodec : ICommandCodec<LockCommand>
{
    public void Write(BinaryWriter writer, LockCommand command)
    {
        writer.Write(command.Chest);
        writer.Write(command.On);
    }

    public LockCommand Read(BinaryReader reader, long tick) => new(reader.ReadString(), reader.ReadBoolean()) { Tick = tick };
}

// What the window shows, replaced whole. Homeless: things no chest has room for
sealed record UnloadView(int Things, int People, int Misplaced, int Left, Go Doing, IReadOnlyList<string> Homeless, IReadOnlyList<(string Id, string Name)> Locked)
{
    public static readonly UnloadView Empty = new(0, 0, 0, 0, Go.Stop, [], []);
}

// The button on a chest's own panel that keeps the mod away from it
sealed class UnloadUi : IUiExtension
{
    public string Id => "unload";

    public void Register(UiRegistration registration) => registration.AddBuildingActions(context =>
    {
        if (context.Building is not { Owned: true, SiteId: { } site } || !UnloadSystem.Chests.Contains(site)) return [];
        bool locked = UnloadSystem.LockedChests.Contains(site);
        return [new UiBuildingAction(locked ? "Unload: use this again" : "Unload: leave this alone",
            locked ? "Nobody puts things in here or takes them out when you unload or tidy up. Press to change that" : "Keep this chest as it is when you unload or tidy up",
            () => context.Enqueue(new LockCommand(site, !locked) { Tick = context.Tick }))];
    });
}
