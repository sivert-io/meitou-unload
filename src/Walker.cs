using Unload;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;

// Sends your people somewhere and tells when they're there. It never pushes away an order the player gave, and it stops when the alarm bell rings.
// The same file is in each mod that sends people around
enum Walk { Going, There, Failed }

sealed class Walker
{
    public const int StepTicks = 10;                // call Reach this often
    const int MostTries = 6;
    const int Patience = 30 * 120, Longest = 30 * 300;      // how long to wait for someone who's busy, and the most a walk may take
    const float Arm = 45, StoppedArm = 90, Floor = 30;

    const int Stuck = 30 * 15;          // standing still this long on the way: they walked into something, so they try again from here

    int _tries, _waited, _spent, _still;
    Vector3 _sent, _was;
    bool _walking;
    public string Why = "";     // for the test log

    // Whether my Alarm Bell mod is there and rings: people have a place to be then
    public static bool Alarm => AppDomain.CurrentDomain.GetData("sivert.alarmbell.ringing.clan") is Func<int, bool> { } theirs ? theirs(Clan.Faction)
        : AppDomain.CurrentDomain.GetData("sivert.alarmbell.ringing") is Func<bool> { } ringing && ringing();

    public static bool Free(CharacterCold cold) =>
        cold.Medical is not { Incapacitated: true } && cold.InSomething == HeldState.None && cold.Carrying.IsNone && cold.CarriedBy.IsNone && !cold.InCombat;

    public static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    // Squads that run themselves, like the townspeople in the Fiefdom mod, get their orders from whoever runs them
    public static bool Led(World world, CharacterCold cold) => world.Squads.Find(cold.SquadId) is not { Independent: true };

    // Everyone in those squads, for the menus. The game's menus can't look it up
    public static volatile IReadOnlySet<CharacterId> OnTheirOwn = new HashSet<CharacterId>();

    public static void Note(World world) => OnTheirOwn = world.Squads.All.Where(s => s.Independent && s.Faction == Clan.Faction).SelectMany(s => s.Members).ToHashSet();

    // The player's own people who can do things: no animals, slaves or prisoners
    public static IEnumerable<(int Slot, CharacterId Id, CharacterCold Cold, Vector3 At)> People(World world)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
            if (Clan.Ours(world, slot) is { IsPlayer: true, DiedTick: < 0, IsImprisoned: false, Inventory: not null } cold && cold.Faction == Clan.Faction
                && !SquadRegistry.IsAnimal(cold) && cold.SlaveState == 0 && Led(world, cold))
                yield return (slot, table.IdOf(slot), cold, table.Next[slot].Position);
    }

    // Where my mods sent someone, the same list for all of them. So a rescuer knows a walk of another mod from an order of the player
    static readonly ConditionalWeakTable<CharacterCold, StrongBox<Vector3>> Walks = Shared();

    static ConditionalWeakTable<CharacterCold, StrongBox<Vector3>> Shared()
    {
        if (AppDomain.CurrentDomain.GetData("sivert.walks") is ConditionalWeakTable<CharacterCold, StrongBox<Vector3>> there) return there;
        var made = new ConditionalWeakTable<CharacterCold, StrongBox<Vector3>>();
        AppDomain.CurrentDomain.SetData("sivert.walks", made);
        return made;
    }

    public static bool Walked(CharacterCold cold) => cold.OrderQueue.Front is { Row: TaskType.MoveCusOrdered } order && Walks.TryGetValue(cold, out var sent) && Vector3.Distance(order.Point, sent.Value) < 1;

    // Whether they're doing something they were told to. After a load the game keeps those orders in a second list
    public static bool Ordered(CharacterCold cold) => cold.OrderQueue.Front is not null || cold.Running is { Source: TaskSource.Order } && cold.SecondList.Exists(e => !e.Spent);

    bool Ours(CharacterCold cold) => _walking && cold.OrderQueue.Front is { Row: TaskType.MoveCusOrdered } order && Vector3.Distance(order.Point, _sent) < 1;

    public void Stop(World world, int slot, CharacterCold cold)
    {
        if (Ours(cold)) PlayerOrders.Stop(world, slot, cold);
        _walking = false;
    }

    // storage: the building they need to reach into, null for a plain spot. carrying: they have somebody on their shoulder, which is fine
    public Walk Reach(World world, int slot, CharacterCold cold, Vector3 to, string? storage = null, bool carrying = false, float arm = Arm)
    {
        var at = world.Characters.Next[slot].Position;
        if ((_spent += StepTicks) > Longest) return Fail(world, slot, cold, "too long");
        bool walking = Ours(cold);
        bool able = Free(cold) || carrying && cold.Medical is not { Incapacitated: true } && cold.CarriedBy.IsNone && !cold.InCombat;
        if (!able || !walking && Ordered(cold)) return (_waited += StepTicks) > Patience ? Fail(world, slot, cold, "busy") : Walk.Going;

        // A storage can stand on a floor the walking map doesn't have. The game knows where to stand for it, and when that's close enough
        var production = storage is null ? null : world.SystemOf<ProductionSystem>();
        if (production is not null) to = production.MachineGoal(world, storage!, at) ?? to;
        float near = walking || _tries == 0 ? arm : MathF.Max(arm, StoppedArm);
        if (production?.AtInventory(world, world.Characters.Next[slot], storage!) == true
            || (production is null || !walking && _tries > 2) && MathF.Abs(at.Y - to.Y) < Floor && Flat(at, to) < near)
        {
            if (walking) PlayerOrders.Stop(world, slot, cold);
            _walking = false;
            return Walk.There;
        }
        if (!walking || Vector3.Distance(at, _was) > 15) (_was, _still) = (at, 0);
        if (walking && (_still += StepTicks) > Stuck)
        {
            Stop(world, slot, cold);
            (walking, _still) = (false, 0);
        }
        if (walking && Flat(_sent, to) < 150) return Walk.Going;
        if (!walking && _tries++ >= MostTries) return Fail(world, slot, cold, $"no way, {Flat(at, to):0} away, {at.Y - to.Y:0} up");
        (_sent, _walking) = (to, true);
        Walks.AddOrUpdate(cold, new StrongBox<Vector3>(to));
        world.GiveOrder(world.Characters.IdOf(slot), TaskType.MoveCusOrdered, point: to);
        return Walk.Going;
    }

    Walk Fail(World world, int slot, CharacterCold cold, string why)
    {
        Why = why;
        Stop(world, slot, cold);
        return Walk.Failed;
    }
}
