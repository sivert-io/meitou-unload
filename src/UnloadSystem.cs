using System.Numerics;
using System.Text;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace Unload;

// One simulation side for each clan
sealed class UnloadClans(Func<UnloadSystem> make) : PerClan<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>(make), IModSaveData, IPausedCommandHandler
{
    protected override object Send(List<(int Clan, (UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked) View)> all) => Coop<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>.Send(all);
}

// Sends people to the chests with what they carry. Each move happens in one go when they stand there, so nothing can get lost on the way
sealed class UnloadSystem(PopulationSystem? population, string folder) : IModSaveData, IClanBrain<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>
{
    const float Near = 2500;                // a chest further away than this isn't home
    const int Tidiers = 4, Load = 14;       // how many people tidy up, and how many things each takes at once
    const long ShowEveryMs = 1000;

    internal static volatile bool Wanted;
    internal static volatile UnloadView Published = UnloadView.Empty;
    internal static volatile IReadOnlySet<string> Chests = new HashSet<string>();
    internal static volatile IReadOnlySet<string> LockedChests = new HashSet<string>();

    sealed record Chest(BuildSite Site, Machine Machine, Inventory Storage)
    {
        public string Name => (Site.CustomName is { Length: > 0 } own ? own : Site.Name).Trim();
    }

    // Something in the wrong chest and where it belongs
    sealed record Move(ItemInstance Item, string From, string To);

    sealed class Errand
    {
        public CharacterId Who;
        public string? Target;
        public Walker Walker = new();
        public readonly HashSet<string> Bad = [];       // chests they couldn't get to or that turned out full
        public List<Move> Fetch = [];                   // tidying: what to pick up first, all from one chest
        public List<Move> Carry = [];                   // tidying: what they have on them for another chest
        public bool Tidy;
    }

    readonly HashSet<string> _locked = [];
    readonly List<Errand> _errands = [];
    List<Move> _moves = [];         // tidying that nobody has started on yet
    readonly HashSet<string> _touched = [], _homeless = [];
    Go _doing;
    int _moved, _rounds, _last;     // tidying goes a few rounds. _last: how much was in the wrong chest at the start of this one
    long _next;

    public (UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked) Shown => (Published, Chests, LockedChests);

    object IClanBrain<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>.Blank => ((UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked))(UnloadView.Empty, new HashSet<string>(), new HashSet<string>());

    object IClanBrain<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>.Screen
    {
        get => Shown;
        set => Put(((UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked))value);
    }

    // On a player's side of a shared game
    internal static void Receive(WorldSnapshot snapshot) => Coop<(UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked)>.Receive(snapshot, Put);

    static void Put((UnloadView View, IReadOnlySet<string> Chests, IReadOnlySet<string> Locked) got) => (Published, Chests, LockedChests) = got;

    public void Ready(World world, bool fromSave)
    {
        if (!fromSave) _locked.Clear();
        Reset();
        LockedChests = new HashSet<string>(_locked);
        Published = UnloadView.Empty;
        _next = 0;
    }

    void Reset()
    {
        _errands.Clear();
        _moves = [];
        _touched.Clear();
        _homeless.Clear();
        (_doing, _moved, _rounds) = (Go.Stop, 0, 0);
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        bool ours = false;
        foreach (var command in commands)
        {
            switch (command)
            {
                case GoCommand { What: Go.Stop }: Stop(world); break;
                case GoCommand { What: Go.Refresh }: Coop.Ask(world); break;
                case GoCommand go: Start(world, go.What); break;
                case LockCommand { Chest: "" }: _locked.Clear(); break;
                case LockCommand { On: true } on: _locked.Add(on.Chest); break;
                case LockCommand off: _locked.Remove(off.Chest); break;
                default: continue;
            }
            ours = true;
        }
        if (!ours) return;
        LockedChests = new HashSet<string>(_locked);
        Publish(world);
    }

    public void SlowWorld(World world)
    {
        Test(world);
        if (_doing != Go.Stop)
        {
            if (Walker.Alarm)
            {
                Stop(world);
                Clan.Post(world, "Unload: stopped because the alarm bell rings.");
            }
            else if (world.Tick % Walker.StepTicks == 0) Work(world);
        }
        if (world.Tick % 60 == 0) Chests = All(world).Select(c => c.Site.Id).ToHashSet();
        if ((Wanted || Coop.Asked) && Environment.TickCount64 >= _next) Publish(world);
    }

    // ---- Chests

    static IEnumerable<Chest> All(World world)
    {
        foreach (var machine in world.Machines.All)
            if (machine is { Data.IsStorage: true, Storage: { } storage } && world.Buildings.Find(machine.Site) is { Complete: true, Destroyed: false } site && site.Owner == Clan.Faction)
                yield return new Chest(site, machine, storage);
    }

    // What's for sale in a shop stays there, and nothing gets added to it
    List<Chest> Open(World world)
    {
        (_town, var burning) = (Town.Stock(world), Town.Burning(world));
        return [.. All(world).Where(c => !_locked.Contains(c.Site.Id) && !c.Machine.ShopStock && !burning.Contains(c.Site.Id))];
    }

    HashSet<string> _town = [];     // the town stock of the Fiefdom mod. Your things go there only when none of your own chests take them

    static bool Close(Vector3 a, Vector3 b) => Walker.Flat(a, b) < Near;

    // How right a chest is for something. 3: made for exactly this. 2: made for this kind of thing. 1: already has some. 0: takes anything. -1: no
    static int Rank(Chest chest, ItemInstance item, bool room = true)
    {
        var data = chest.Machine.Data;
        if (chest.Machine.Closed || !data.TakesLoot(item.Record, item.Type) || room && !HasRoom(chest, item)) return -1;
        if (data.StorageLimit.Count > 0) return 3;
        if (data.IsStorageBuilding || data.ItemTypeLimit == FcsRecordType.Weapon) return 2;
        string kind = KindOf(item);
        return chest.Storage.Items.Exists(i => i != item && KindOf(i) == kind) ? 1 : 0;
    }

    static bool HasRoom(Chest chest, ItemInstance item)
    {
        string section = item.Section;
        item.Section = "main";
        bool room = chest.Storage.HasRoomFor(item);
        item.Section = section;
        return room;
    }

    // Weapons go with weapons and armour with armour. Everything else goes with the same item
    static string KindOf(ItemInstance item) => item.Type switch
    {
        FcsRecordType.Weapon or FcsRecordType.Crossbow => "weapons",
        FcsRecordType.Armour => "armour",
        _ => item.Record,
    };

    (Chest Chest, int Rank)? Best(List<Chest> chests, Vector3 at, ItemInstance item, HashSet<string> bad)
    {
        (Chest, int)? best = null;
        float most = float.MinValue;
        foreach (var chest in chests)
        {
            if (bad.Contains(chest.Site.Id) || !Close(chest.Site.Position, at)) continue;
            int rank = Rank(chest, item);
            if (rank < 0) continue;
            float score = rank * 10000 - Walker.Flat(chest.Site.Position, at) - (_town.Contains(chest.Site.Id) ? 100000 : 0);
            if (score > most) (best, most) = ((chest, rank), score);
        }
        return best;
    }

    // ---- What people carry that they don't need

    List<ItemInstance> Loads(World world, CharacterCold cold)
    {
        var set = UnloadMod.Settings;
        var inventory = cold.Inventory!;
        int food = set.Food;
        var kits = new Dictionary<int, int>();
        var bows = inventory.All().Where(i => i.Type == FcsRecordType.Crossbow).ToList();
        HashSet<string>? work = null;
        var loads = new List<ItemInstance>();
        foreach (var item in inventory.All().ToList())
        {
            if (item.Section is not ("main" or "backpack_content") || item.IsLocked || item.LockedOn || item.Contents is not null || item.Unique) continue;
            if (item.IsFood)
            {
                food -= item.Quantity;
                if (food >= 0) continue;
            }
            else if (item.ItemFunction is ItemInfo.FirstAidKitFunction or ItemInfo.SplintKitFunction or ItemInfo.RobotKitFunction)
            {
                int left = kits.GetValueOrDefault(item.ItemFunction, set.Kits) - item.Quantity;
                kits[item.ItemFunction] = left;
                if (left >= 0) continue;
            }
            else if (bows.Exists(b => LoadedWith(b, item.Record))) continue;
            else if ((work ??= Work(world, cold)).Contains(item.Record)) continue;
            loads.Add(item);
        }
        return loads;
    }

    bool LoadedWith(ItemInstance bow, string record)
    {
        if (population?.Data.Combat.Crossbow(bow.Record) is not { } x) return false;
        for (int k = 0; k < x.AmmoCount; k++)
            if (x.AmmoAt(k) == record) return true;
        return false;
    }

    // What they're bringing to the station they work at
    static HashSet<string> Work(World world, CharacterCold cold)
    {
        var items = new HashSet<string>();
        foreach (var job in cold.Jobs)
            if (job.Site is { } site && world.Machines.Find(site) is { } machine)
                foreach (var input in machine.Inputs) items.Add(input.Item);
        return items;
    }

    // ---- Doing it

    void Start(World world, Go what)
    {
        Stop(world);
        if (Walker.Alarm)
        {
            Clan.Post(world, "Unload: not while the alarm bell rings.");
            return;
        }
        var chests = Open(world);
        if (what == Go.Unload)
        {
            bool busy = false;
            foreach (var p in Walker.People(world))
            {
                if (!chests.Exists(c => Close(c.Site.Position, p.At)) || Loads(world, p.Cold).Count == 0) continue;
                if (Walker.Free(p.Cold) && !Walker.Ordered(p.Cold)) _errands.Add(new Errand { Who = p.Id });
                else busy = true;
            }
            if (_errands.Count == 0)
            {
                Clan.Post(world, busy ? "Unload: whoever has something to put away is busy right now." : "Unload: nobody at home has anything to put away.");
                return;
            }
        }
        else
        {
            _moves = Misplaced(chests);
            if (_moves.Count == 0)
            {
                foreach (var chest in chests) InventoryCommands.Arrange(chest.Storage);
                Clan.Post(world, "Unload: everything is in the right chest already.");
                return;
            }
        }
        (_doing, _last) = (what, _moves.Count);
        Work(world);
    }

    void Stop(World world)
    {
        foreach (var errand in _errands)
            if (world.Characters.TryResolveNext(errand.Who, out int slot) && world.Characters.Cold(slot) is { } cold) errand.Walker.Stop(world, slot, cold);
        Reset();
    }

    void Work(World world)
    {
        var chests = Open(world);
        if (_doing == Go.Tidy) Hand(world);
        foreach (var errand in _errands.ToList())
        {
            if (!world.Characters.TryResolveNext(errand.Who, out int slot) || world.Characters.Cold(slot) is not { DiedTick: < 0, Inventory: not null } cold
                || (errand.Fetch.Count > 0 ? PickUp(world, chests, errand, slot, cold) : PutAway(world, chests, errand, slot, cold)))
                _errands.Remove(errand);
        }
        if (_errands.Count > 0 || _moves.Count > 0 && _doing == Go.Tidy) return;

        foreach (var chest in chests)
            if (_touched.Contains(chest.Site.Id)) InventoryCommands.Arrange(chest.Storage);
        // The first round makes room for things that didn't fit before, so another one can help
        if (_doing == Go.Tidy && ++_rounds < 3 && Misplaced(chests) is { Count: > 0 } more && more.Count < _last)
        {
            (_moves, _last) = (more, more.Count);
            return;
        }
        string full = _homeless.Count == 0 ? "" : $" Couldn't put away: {string.Join(", ", _homeless.Order().Take(4))}{(_homeless.Count > 4 ? $" and {_homeless.Count - 4} more" : "")}.";
        Clan.Post(world, $"Unload: done, {(_moved == 1 ? "1 thing" : $"{_moved} things")} put away.{full}");
        Reset();
    }

    // True when this person is finished
    bool PutAway(World world, List<Chest> chests, Errand errand, int slot, CharacterCold cold)
    {
        var at = world.Characters.Next[slot].Position;
        var loads = errand.Tidy ? errand.Carry.Select(m => m.Item).Where(cold.Inventory!.All().Contains).ToList() : Loads(world, cold);
        // Tidied things go where they belong, or anywhere they fit when that has filled up
        Chest? Meant(ItemInstance item) => errand.Carry.Find(m => m.Item == item) is { } move && !errand.Bad.Contains(move.To) ? chests.Find(c => c.Site.Id == move.To && HasRoom(c, item)) : null;
        if (errand.Target is null)
        {
            Chest? next = null;
            var stuck = new List<string>();
            foreach (var item in loads)
            {
                var there = Meant(item) ?? Best(chests, at, item, errand.Bad)?.Chest;
                if (there is null) stuck.Add(item.Name.Trim());
                else if (next is null || Walker.Flat(there.Site.Position, at) < Walker.Flat(next.Site.Position, at)) next = there;
            }
            if (next is null)
            {
                _homeless.UnionWith(stuck);
                return true;
            }
            (errand.Target, errand.Walker) = (next.Site.Id, new Walker());
        }
        if (chests.Find(c => c.Site.Id == errand.Target) is not { } chest)
        {
            errand.Target = null;       // sold, destroyed or locked on the way
            return false;
        }
        switch (errand.Walker.Reach(world, slot, cold, chest.Site.Position, chest.Site.Id))
        {
            case Walk.Going: return false;
            case Walk.Failed:
                if (TestWhat is { Length: > 0 }) File.AppendAllText(Path.Combine(folder, "failed.txt"), $"{world.Tick - _testStart} {cold.Name} at {at} to {chest.Name} {chest.Site.Position}: {errand.Walker.Why}, order {cold.OrderQueue.Front?.Row}, held {cold.InSomething} carrying {cold.Carrying} fighting {cold.InCombat} down {cold.Medical?.Incapacitated}\n");
                // Ordered away by you. Somebody tidying up still has other people's things, so they go on later
                if (errand.Walker.Why == "busy")
                {
                    errand.Walker = new Walker();
                    return !errand.Tidy;
                }
                errand.Bad.Add(chest.Site.Id);
                errand.Target = null;
                return errand.Bad.Count > 5;
        }
        int before = _moved;
        foreach (var item in loads)
        {
            bool here = Meant(item) is { } meant
                ? meant.Site.Id == chest.Site.Id
                : Best(chests, at, item, errand.Bad) is { } best && Rank(chest, item) >= best.Rank && (!_town.Contains(chest.Site.Id) || _town.Contains(best.Chest.Site.Id));
            if (!here || !Shift(cold.Inventory!, item, chest.Storage, "main")) continue;
            errand.Carry.RemoveAll(m => m.Item == item);
            _moved++;
        }
        if (_moved == before) errand.Bad.Add(chest.Site.Id);
        else Refresh(cold);
        _touched.Add(chest.Site.Id);
        errand.Target = null;
        return false;
    }

    // Moves a whole stack, or as much of it as fits. True when all of it went
    static bool Shift(Inventory from, ItemInstance item, Inventory to, string section)
    {
        var grid = from.Items.Contains(item) ? from : from.Items.Find(i => i.Contents?.Items.Contains(item) == true)?.Contents;
        if (grid is null) return false;
        int at = grid.Items.IndexOf(item);
        var (was, x, y, turned) = (item.Section, item.X, item.Y, item.Rotated);
        grid.Items.RemoveAt(at);
        (item.Section, item.Rotated) = ("main", false);
        if (to.AddTo(section, item)) return true;
        (item.Rotated, item.Section, item.X, item.Y) = (turned, was, x, y);
        grid.Items.Insert(Math.Min(at, grid.Items.Count), item);
        return false;
    }

    // Takes a stack out of a chest, or as much of it as they have room for. True when they got all of it. A chest can hold more in one place than a bag,
    // so it may end up as a few stacks. They're all kept apart from what this person already has, or nobody could tell later what has to go where
    static bool Take(Inventory from, Move move, Inventory to, List<Move> taken)
    {
        var item = move.Item;
        bool turned = item.Rotated;
        item.Rotated = false;
        foreach (var (grid, section) in new[] { (to, "main"), (InventoryCommands.FitsInBag(item) ? to.Backpack?.Contents : null, "backpack_content") })
        {
            if (grid is null) continue;
            int limit = grid.LimitOf(item);
            while (grid.FindCell(section, item.Width, item.Height, out int x, out int y))
            {
                bool all = item.Quantity <= limit;
                var unit = all ? item : item.WithQuantity(limit);
                if (all) from.Items.Remove(item);
                else item.Quantity -= limit;
                (unit.Section, unit.X, unit.Y) = (section, x, y);
                grid.Items.Add(unit);
                taken.Add(move with { Item = unit });
                if (all) return true;
            }
        }
        item.Rotated = turned;
        return false;
    }

    void Refresh(CharacterCold cold)
    {
        if (population?.Data is { } data) CharacterRefresh.Refresh(data, cold, CharacterRefreshKind.Equipment);
    }

    // ---- Tidying up

    List<Move> Misplaced(List<Chest> chests)
    {
        var moves = new List<Move>();
        var loose = new List<(ItemInstance Item, Chest From)>();
        // Between the town's boxes and yours nothing gets moved, so the townspeople only have what you gave them
        chests = [.. chests.Where(c => !_town.Contains(c.Site.Id))];
        foreach (var chest in chests)
        {
            if (chest.Machine.Data.StorageLimit.Count > 0 || chest.Machine.Data.IsStorageBuilding) continue;     // it's where it belongs
            foreach (var item in chest.Storage.Items)
                if (!item.IsLocked && item.Contents is null) loose.Add((item, chest));
        }
        foreach (var kind in loose.GroupBy(l => KindOf(l.Item)))
        {
            // The general chest that has the most of it, for everything no special storage takes
            var most = kind.GroupBy(l => l.From).OrderByDescending(g => g.Sum(l => l.Item.Quantity)).ThenBy(g => g.Key.Site.Id, StringComparer.Ordinal).First().Key;
            foreach (var (item, from) in kind)
            {
                var special = chests.Where(c => c != from && Close(c.Site.Position, from.Site.Position) && Rank(c, item) >= 2)
                    .OrderByDescending(c => Rank(c, item)).ThenBy(c => Walker.Flat(c.Site.Position, from.Site.Position)).FirstOrDefault();
                var to = special ?? (most != from && Rank(from, item, room: false) < 2 && Close(most.Site.Position, from.Site.Position) && Rank(most, item) >= 0 ? most : null);
                if (to is not null) moves.Add(new Move(item, from.Site.Id, to.Site.Id));
            }
        }
        return moves;
    }

    // Gives the next armful to whoever has nothing to do, or to anyone when they all work
    void Hand(World world)
    {
        if (_moves.Count == 0 || _errands.Count >= Tidiers) return;
        var free = Walker.People(world).Where(p => Walker.Free(p.Cold) && !Walker.Ordered(p.Cold) && !_errands.Exists(e => e.Who == p.Id)).ToList();
        if (free.Exists(p => p.Cold.Jobs.Count == 0)) free.RemoveAll(p => p.Cold.Jobs.Count > 0);
        while (_moves.Count > 0 && _errands.Count < Tidiers && free.Count > 0)
        {
            string from = _moves[0].From;
            var armful = _moves.Where(m => m.From == from).Take(Load).ToList();
            _moves.RemoveAll(armful.Contains);
            if (world.Buildings.Find(from) is not { } site) continue;
            var who = free.MinBy(p => Walker.Flat(p.At, site.Position));
            if (!Close(who.At, site.Position)) continue;
            free.Remove(who);
            _errands.Add(new Errand { Who = who.Id, Tidy = true, Fetch = armful });
        }
        // Nobody can right now, and nobody is on it either: try again later, but not when they all left
        if (_errands.Count == 0 && _moves.Count > 0 && !Walker.People(world).Any()) _moves = [];
    }

    bool PickUp(World world, List<Chest> chests, Errand errand, int slot, CharacterCold cold)
    {
        if (chests.Find(c => c.Site.Id == errand.Fetch[0].From) is not { } chest) return true;
        switch (errand.Walker.Reach(world, slot, cold, chest.Site.Position, chest.Site.Id))
        {
            case Walk.Going: return false;
            case Walk.Failed: return true;
        }
        foreach (var move in errand.Fetch)
        {
            if (!chest.Storage.Items.Contains(move.Item)) continue;     // used or taken meanwhile
            if (!Take(chest.Storage, move, cold.Inventory!, errand.Carry) && errand.Carry.Count > 0) _moves.Add(move);     // full pockets: the rest on the next trip
        }
        errand.Fetch = [];
        _touched.Add(chest.Site.Id);
        if (errand.Carry.Count == 0) return true;
        Refresh(cold);
        return false;
    }

    // ---- Showing it

    void Publish(World world)
    {
        _next = Environment.TickCount64 + ShowEveryMs;
        var chests = Open(world);
        int things = 0, people = 0;
        var homeless = new SortedSet<string>();
        foreach (var p in Walker.People(world))
        {
            if (!chests.Exists(c => Close(c.Site.Position, p.At))) continue;
            var loads = Loads(world, p.Cold);
            int fits = 0;
            foreach (var item in loads)
                if (Best(chests, p.At, item, []) is not null) fits++;
                else homeless.Add(item.Name.Trim());
            things += fits;
            if (fits > 0) people++;
        }
        int left = _doing == Go.Unload ? things : _moves.Count + _errands.Sum(e => e.Fetch.Count + e.Carry.Count);
        Published = new UnloadView(things, people, _doing == Go.Tidy ? 0 : Misplaced(chests).Count, left, _doing, [.. homeless],
            [.. All(world).Where(c => _locked.Contains(c.Site.Id)).Select(c => (c.Site.Id, c.Name))]);
    }

    // ---- Saving

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(1);
        w.Write(_locked.Count);
        foreach (string id in _locked.Order(StringComparer.Ordinal)) w.Write(id);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        _locked.Clear();
        if (r.ReadInt32() != 1) return;
        for (int i = r.ReadInt32(); i > 0; i--) _locked.Add(r.ReadString());
    }

    // For testing without the window: MEITOU_UNLOAD_TEST=unload or tidy starts it after 300 ticks and writes test.txt
    static readonly string? TestWhat = Environment.GetEnvironmentVariable("MEITOU_UNLOAD_TEST");
    long _testStart = -1;

    void Test(World world)
    {
        if (TestWhat is not { Length: > 0 }) return;
        if (_testStart < 0) _testStart = world.Tick;
        long at = world.Tick - _testStart;
        if (at == 300) Start(world, TestWhat == "tidy" ? Go.Tidy : Go.Unload);
        if (at is not 299 && (at < 300 || at % 600 != 0)) return;
        Publish(world);
        var v = Published;
        int all = Walker.People(world).Sum(p => p.Cold.Inventory!.All().Sum(i => i.Quantity)) + All(world).Sum(c => c.Storage.All().Sum(i => i.Quantity));
        File.AppendAllText(Path.Combine(folder, "test.txt"), $"at {at}: {v.Doing} {v.Things} things on {v.People}, {v.Misplaced} misplaced, {v.Left} left, {_moved} moved, {all} in all, no room: {string.Join(", ", v.Homeless)}\n");
        File.AppendAllText(Path.Combine(folder, "test.txt"), "  bags: " + string.Join("; ", Walker.People(world).Select(p => $"{p.Cold.Name}: {string.Join(", ", p.Cold.Inventory!.All().Where(i => i.Section is "main" or "backpack_content").GroupBy(i => i.Name.Trim()).Select(g => $"{g.Key} {g.Sum(i => i.Quantity)}"))}")) + "\n");
    }
}
