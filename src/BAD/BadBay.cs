using System.Xml.Serialization;
using Brutal.Numerics;
using Torpedia;
using Torpedia.ModSystem;
using Torpedia.Tasks;
using Torpedia.Ui;

namespace BAD;

/// <summary>
/// The cage: a charging station with one place. The game's own charging is all but off (see BAD.xml): the cage does it
/// itself, with the power of its own cable.
/// </summary>
public sealed class BadBayDef : ChargingStationDef
{
    [XmlElement("BodyTexture")]
    public DataRef<TextureDef>? BodyTexture;

    /// <summary>Looking left: a mirrored picture would mirror its name too.</summary>
    [XmlElement("BodyLeftTexture")]
    public DataRef<TextureDef>? BodyLeftTexture;

    [XmlElement("JawsTexture")]
    public DataRef<TextureDef>? JawsTexture;

    [XmlElement("TailTexture")]
    public DataRef<TextureDef>? TailTexture;

    [XmlElement("LampTexture")]
    public DataRef<TextureDef>? LampTexture;

    /// <summary>On the hinges of the jaws: they light up with the rest.</summary>
    [XmlElement("EyesTexture")]
    public DataRef<TextureDef>? EyesTexture;

    /// <summary>The red halo around its mouth.</summary>
    [XmlElement("GlowTexture")]
    public DataRef<TextureDef>? GlowTexture;

    /// <summary>A cloud of sand.</summary>
    [XmlElement("SiltTexture")]
    public DataRef<TextureDef>? SiltTexture;

    /// <summary>The bars, drawn again in front of the drone; one half of the floor; the lamp when it is on.</summary>
    [XmlElement("FrontTexture")]
    public DataRef<TextureDef>? FrontTexture;

    [XmlElement("DoorTexture")]
    public DataRef<TextureDef>? DoorTexture;

    [XmlElement("WarningTexture")]
    public DataRef<TextureDef>? WarningTexture;

    /// <summary>In open water, the upper cells right under blocks of the hull.</summary>
    public override BuildResult CanBuild(GridBase gridBase)
    {
        Span<Grid2> cells = stackalloc Grid2[CursorManager.CursorGridCount];
        int count = CursorManager.WriteCursorGrids(cells);
        int top = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            top = Math.Max(top, cells[i].y);
        }
        for (int i = 0; i < count; i++)
        {
            if (gridBase.Exists<Hull>(cells[i]) || !gridBase.IsOutsideIgnoringLadder(cells[i])
                || (cells[i].y == top && !gridBase.Exists<Hull>(cells[i] + Grid2.Up)))
            {
                return BuildResult.Fail("Goes outside, under the hull: 3 cells wide and 2 high");
            }
        }
        return base.CanBuild(gridBase);
    }

    public override Thing ToInstance() => new BadBay(this);
}

internal enum DroneState
{
    Docked,
    Hunting,
    Returning,

    /// <summary>Battery empty: it stays where it is until someone fetches it.</summary>
    Dead
}

/// <summary>The cage under the hull, called a bay in here. The drone is an item stored here; while it is out it is still this bay's, which flies and saves it.</summary>
public sealed class BadBay : ChargingStation
{
    private const float PICK_UP_BY_VESSEL = 5f, PICK_UP_BY_DIVER = 1.8f;

    /// <summary>What a bite takes from a sailor, of 1.</summary>
    private const float CREW_BITE = 0.2f;

    /// <summary>From the middle of the drone to its teeth, in metres.</summary>
    private const float TEETH = 0.95f;

    /// <summary>Where a prey sits once the jaws are shut on it: between them, not at their tip.</summary>
    private const float GRIP = 0.78f;

    /// <summary>The dash starts where prey begins to flee, how long it swims about when it sees nothing, and how long it rests after that.</summary>
    private const float DASH = 14f, PATROL = 10f, REST = 15f;

    /// <summary>Seconds without a bite before it gives up a prey, and how long it leaves that prey alone.</summary>
    private const float PATIENCE = 14f, SULKS = 25f;

    /// <summary>Seconds between two bites while it holds on: a creature, a sailor.</summary>
    private const float CHEW = 0.6f, CREW_CHEW = 1.2f;

    /// <summary>A reef shark has a thick skin: a bite takes only this share of what it takes from others.</summary>
    private const float ON_SHARKS = 0.5f;

    /// <summary>How near something bigger may come before it runs home.</summary>
    private const float FEAR = 16f;

    /// <summary>
    /// Bites until a whale has had enough: the first time, and after that. How often it lets itself be hit in one trip, how
    /// long it leaves that whale alone, how fast it flies, and how long until it knows again where up is.
    /// </summary>
    private const int WHALE_WAITS = 4, WHALE_WAITS_LESS = 2, SLAPS = 3;
    private const float LEARNS = 120f, FLIES = 20f, DAZED = 1.7f;

    /// <summary>What the cage draws while it charges. A battery holds 10 kWh, and a second is a minute of the game: 120 seconds.</summary>
    private const float CHARGE_KW = 5f;

    /// <summary>
    /// Seconds: it shakes the cage, the floor drops open, and it falls out. How far it falls: below the open halves.
    /// </summary>
    private const float SHAKES = 0.75f, OPENS = 0.3f, FALLS = 0.6f;
    private const float FALL = 1.9f;

    internal DroneState State;

    /// <summary>May the drone leave? A console aboard says so. One that is out already does not care.</summary>
    internal bool Hunts => !_broken && Fleet.LetsLoose;

    internal float2 Position, Velocity;

    /// <summary>Where its nose points, in radians: 0 is right, a quarter turn is up.</summary>
    internal float Angle;

    /// <summary>1 on its belly looking right, -1 on its belly looking left. It rolls over between the two, half way through a turn.</summary>
    internal float Roll = 1f;

    /// <summary>0 shut, 1 wide open. And where the tail is in its beat.</summary>
    internal float Jaws, Tail;

    internal Agent? Target;
    internal int Bites, Kills;

    internal string Notice = "";
    internal double NoticeUntil, RingUntil, FlashUntil;

    private readonly Dictionary<Agent, double> _leftAlone = [];
    private readonly List<(Agent Agent, float Rank)> _found = [];
    private readonly List<float2> _way = [];
    private float _sinceBite, _sinceSeen, _away, _lookIn, _wayIn, _returning, _snap, _scareIn;
    private float _pace, _side, _turning, _settles, _stirIn, _postIn, _belly = 1f;
    private bool _bumped;
    private float2 _wayTo, _push, _grip, _post;

    /// <summary>What it has between its teeth, for how long, and since the last bite.</summary>
    private Agent? _held;
    private float _heldFor, _holds, _trail;
    private bool _straight = true, _warned, _scared;

    /// <summary>Since a whale has started to slap it, or less than 0. And which one, how often, and which way it flies.</summary>
    private float _slapFor = -1f;
    private Whale? _slapper;
    private int _slaps, _whaleBites;
    private bool _hit;
    private float2 _flies;

    /// <summary>Since it has seen something and rattles the cage, or less than 0. Since the floor has opened. And how much longer it shakes.</summary>
    private float _leaving = -1f, _openFor, _shakes;

    /// <summary>Whom it hides from in its cage, or null. How long until it believes that the coast is clear, and until it looks again.</summary>
    private string? _hidesFrom;
    private float _clearIn, _watchIn;

    /// <summary>Who swims next to all the prey there is.</summary>
    private Creature? _shunned;

    internal bool IsHiding => State == DroneState.Docked && Drone is not null && Hunts && _hidesFrom is not null;

    /// <summary>Since it falls out of the cage, or less than 0. And on its way back: is it coming up through the floor?</summary>
    private float _fallsFor = -1f;
    private bool _enters;

    /// <summary>The floor: 0 shut, 1 open.</summary>
    internal float Gate { get; private set; }

    /// <summary>How far the halves of the floor hang down, in radians. They swing a little.</summary>
    internal float Hang => Gate * 1.5f + (Gate >= 1f ? 0.1f * MathF.Sin(_openFor * 18f) * MathF.Exp(-3f * _openFor) : 0f);

    /// <summary>It shakes the cage from inside, in metres.</summary>
    internal float Shake => _shakes > 0f ? 0.02f * MathF.Sin(_shakes * 70f) : 0f;

    /// <summary>The red lamp: it may come out. It blinks while it is about to.</summary>
    internal bool IsWarning => Drone is not null && (IsOut || (Hunts && (_shakes <= 0f || (int)(_shakes * 7f) % 2 == 0)));

    /// <summary>In the water under the open floor.</summary>
    private float2 Below => Berth - new float2(0f, FALL);

    private readonly int _shut, _open;

    /// <summary>After an error it stays in, until the console is switched again.</summary>
    private bool _broken;

    private VoxelData[]? _zone;

    public BadBay(BadBayDef def) : base(def)
    {
        BadDef = def;
        _shut = FindHandleIndex("Bay");
        _open = FindHandleIndex("Open");
    }

    internal BadBayDef BadDef { get; }

    internal BadDrone? Drone => StoredItems is { Count: > 0 } items ? items[0] as BadDrone : null;

    internal bool IsOut => State is DroneState.Hunting or DroneState.Returning;

    /// <summary>From 0 to 1.</summary>
    internal float Charge
    {
        get => Drone?.Charge?.Fraction ?? 0f;
        private set
        {
            if (Drone?.Charge is { } battery)
            {
                battery.Current = Math.Clamp(value, 0f, 1f) * battery.Capacity;
            }
        }
    }

    internal float BatteryLife => (Drone?.BadDef.BatterySeconds ?? 120f) * BadMod.Share(BadMod.BatteryPercent);

    /// <summary>How near its bay something has to come for it to leave.</summary>
    internal static float Wake => BadMod.WakeRange?.Value ?? 30;

    /// <summary>
    /// How far from its bay it follows what it is after. Well beyond the place where it wakes: prey flees from it, and would
    /// be out at once if both were the same.
    /// </summary>
    internal static float Chase => MathF.Max(BadMod.ChaseRange?.Value ?? 60, Wake + 10f);

    internal static string Reach => $"leaves at {Wake:0} m, follows to {Chase:0} m";

    private float Speed => (Drone?.BadDef.Speed ?? 9f) * BadMod.Share(BadMod.SpeedPercent);

    /// <summary>The middle of the drone when it is in the bay.</summary>
    internal float2 Berth => TransformPoint(new float2(0f, -0.58f));

    /// <summary>Dark in the bay, red as long as it is out; the last number is how bright it is.</summary>
    internal float4 Lamp
    {
        get
        {
            return Drone is not null && (IsOut || _leaving >= 0f || _shakes > 0f) ? new float4(1f, 0.16f, 0.1f, 1f) : float4.Zero;
        }
    }

    /// <summary>Where it points, one metre long.</summary>
    internal float2 Ahead => new(MathF.Cos(Angle), MathF.Sin(Angle));

    public override bool EachFrame()
    {
        if (!base.EachFrame())
        {
            return false;
        }
        Fleet.Join(this);
        if (!IsOn)
        {
            // It has no switch: only the console has one. Bays from before 0.6 were off, for they drew nothing.
            IsOn = true;
        }
        PowerDueToDeviceBeingUsed = PowerWanted;
        Parts.Safely("wires", LookForCables);
        try
        {
            float dt = MathF.Min(GameTime.DeltaTime, 2f);
            // In short steps, so that it does not jump over its prey when time runs fast.
            for (int steps = Math.Max(1, (int)MathF.Ceiling(dt / 0.05f)), i = 0; i < steps; i++)
            {
                Tick(dt / steps);
            }
        }
        catch (Exception exception)
        {
            BadMod.Log($"error, the drone goes back to its bay: {exception}");
            Dock("after an error");
            _broken = true;
        }
        ShowFloor();
        return true;
    }

    /// <summary>A game loads paused, and nothing has its first frame until it runs: the drone has to be seen before that.</summary>
    public override void OnFinishedLoading()
    {
        base.OnFinishedLoading();
        Fleet.Join(this);
        ShowFloor();
    }

    /// <summary>The picture of the cage with its floor shut, or the one without a floor: the halves are drawn apart.</summary>
    private void ShowFloor()
    {
        if (_shut < 0 || _open < 0 || Sprites is not { } sprites)
        {
            return;
        }
        sprites[_shut].Enabled = Gate <= 0f;
        sprites[_open].Enabled = Gate > 0f;
        foreach (int part in (ReadOnlySpan<int>)[_shut, _open])
        {
            if (sprites[part].CachedTransform is { } place)
            {
                place.LocalPosition = new float2(Shake, 0f);
            }
        }
    }

    // ---- power

    private bool HasPower => IsOnAndPowered;

    /// <summary>In kW: nothing with a full drone, or without one.</summary>
    private float PowerWanted => Drone is not null && State == DroneState.Docked && Charge < 1f ? CHARGE_KW : 0f;

    protected override float PeakDrawFromUse => CHARGE_KW;

    public override bool OnDeviceTick()
    {
        bool works = base.OnDeviceTick();
        // The game's charging has just written its own.
        PowerDueToDeviceBeingUsed = PowerWanted;
        return works;
    }

    /// <summary>
    /// The cage hangs in the water, where no cable goes. It takes its power from the three hull blocks right above it, as a
    /// light takes it from the block it is fixed to, and from the cell on the other side of the hull.
    /// </summary>
    public override int WritePowerAdjacentCells(Span<Grid2> cells)
    {
        Grid2 middle = LocalGridCoord + Grid2.Up;
        Span<Grid2> all = [middle, middle + Grid2.Left, middle + Grid2.Right, middle + Grid2.Up];
        int count = Math.Min(cells.Length, all.Length);
        all[..count].CopyTo(cells);
        return count;
    }

    private readonly HashSet<CableNetwork> _wires = [];
    private float _wiresIn;

    /// <summary>The game tells a device about a cable next to it, not about one behind the hull, so the cage looks by itself.</summary>
    private void LookForCables()
    {
        _wiresIn -= GameTime.UnscaledDeltaTime;
        if (_wiresIn > 0f || Parent is not { } vessel)
        {
            return;
        }
        _wiresIn = 0.5f;
        Span<Grid2> cells = stackalloc Grid2[4];
        int count = WritePowerAdjacentCells(cells);
        bool changed = false;
        _wires.Clear();
        for (int i = 0; i < count; i++)
        {
            if (vessel.Find<Cable>(cells[i])?.BasicNetwork is CableNetwork network && _wires.Add(network))
            {
                changed |= !ConnectedCableNetworks.Contains(network) || !network.StructureList.Contains(this);
            }
        }
        if (changed || _wires.Count != ConnectedCableNetworks.Count)
        {
            RefreshConnectedNetworks();
            BadMod.Log(ConnectedCableNetworks.Count > 0 ? "the cage is wired." : "the cage is not wired any more.");
        }
    }

    /// <summary>Why it does not charge. Null when all is well.</summary>
    private string? PowerTrouble => HasPower ? null
        : IsDisabledByDamage ? "The cage is broken"
        : ConnectedCableNetworks.Count == 0 ? "Not wired: bring a cable to the hull above" : "No power";

    private void Tick(float dt)
    {
        CheckZone();
        if (Drone is null)
        {
            _leaving = -1f;
            if (State != DroneState.Docked)
            {
                Reset();
                BadMod.Log("there is no drone in this bay any more.");
            }
            return;
        }
        if (dt <= 0f)
        {
            return;
        }
        _lookIn -= dt;
        _wayIn -= dt;
        _shakes = MathF.Max(0f, _shakes - dt);
        Gate = Toward(Gate, State != DroneState.Docked || _leaving >= SHAKES ? 1f : 0f, dt / OPENS);
        _openFor = Gate >= 1f ? _openFor + dt : 0f;
        switch (State)
        {
            case DroneState.Docked:
                if (_leaving >= 0f && _leaving < SHAKES && Prey.FoeNear(Berth, FEAR + 6f) is not null)
                {
                    // The floor is still shut: it thinks better of it.
                    _leaving = -1f;
                    _shakes = _watchIn = 0f;
                }
                if (_leaving >= 0f)
                {
                    // It has seen something: no way back.
                    Rattle();
                    _leaving += dt;
                    if (_leaving >= SHAKES + OPENS)
                    {
                        Launch();
                    }
                    break;
                }
                if (HasPower)
                {
                    Charge += dt / (Drone.BadDef.ChargeSeconds * BadMod.Share(BadMod.BatteryPercent));
                }
                Watch(dt);
                if (_shakes > 0f)
                {
                    Rattle();
                }
                else
                {
                    Jaws = Toward(Jaws, 0f, 5f * dt);
                }
                if (Hunts && Charge >= 0.5f && !IsDisabledByDamage && _lookIn <= 0f && _clearIn <= 0f)
                {
                    _lookIn = 0.5f;
                    if (Choose(Berth, Wake))
                    {
                        if (_hidesFrom is not null)
                        {
                            CoastIsClear();
                        }
                        _leaving = 0f;
                        _shakes = SHAKES;
                    }
                }
                break;
            case DroneState.Hunting:
                Hunt(dt);
                UseBattery(dt);
                break;
            case DroneState.Returning:
                Return(dt);
                UseBattery(dt);
                break;
            case DroneState.Dead:
                LookForRescue();
                break;
        }
    }

    /// <summary>In its cage and let loose: is there anyone outside that it is afraid of? It says so, or it looks broken.</summary>
    private void Watch(float dt)
    {
        if (!Hunts)
        {
            _hidesFrom = null;
            _shunned = null;
            _clearIn = _watchIn = 0f;
            return;
        }
        _clearIn = MathF.Max(0f, _clearIn - dt);
        _watchIn -= dt;
        if (_watchIn > 0f && (_clearIn > 0f || _hidesFrom is null))
        {
            return;
        }
        _watchIn = 0.5f;
        Creature? foe = Prey.FoeNear(Berth, FEAR + 6f);
        if (foe is not null)
        {
            _clearIn = CLEAR;
        }
        else if (Charge >= 0.5f)
        {
            foe = _shunned;
        }
        if (foe is { IsDestroying: false, IsDead: false })
        {
            string name = Prey.NameOf(foe);
            if (_hidesFrom != name)
            {
                _hidesFrom = name;
                _shakes = 0f;
                Say(HidesLine(name));
                BadMod.Log($"hides in its cage: {name} is {Water.Distance(Prey.PlaceOf(foe), Berth):0} m away.");
            }
        }
        else if (_hidesFrom is not null && _clearIn <= 0f)
        {
            CoastIsClear();
        }
    }

    private void CoastIsClear()
    {
        _hidesFrom = null;
        Say("The coast is clear. Keep the crew inside");
        BadMod.Log("the coast is clear.");
    }

    /// <summary>In seconds: how long nobody must be near before it believes it.</summary>
    private const float CLEAR = 3f;

    private static string HidesLine(string name) => $"{name} outside: B.A.D. stays in its cage until it is gone";

    /// <summary>It snaps at the bars.</summary>
    private void Rattle() => Jaws = 0.4f + 0.3f * MathF.Sin(_shakes * 24f);

    // ---- on the hunt

    /// <summary>The best prey that it can get to. False when there is none.</summary>
    private bool Choose(float2 from, float range)
    {
        if (State != DroneState.Hunting && (Prey.FoeNear(Berth, FEAR + 6f) ?? Prey.FoeNear(from, FEAR + 6f)) is not null)
        {
            Target = null;
            return false;
        }
        _shunned = null;
        Creature? shunned = null;
        double now = GameTime.ElapsedTime;
        Prey.Find(Berth, range, from, agent => _leftAlone.TryGetValue(agent, out double until) && until > now, _found);
        for (int i = 0, tries = 0; i < _found.Count && tries < 4; i++)
        {
            Agent agent = _found[i].Agent;
            // Not next to something that it would run from at once.
            if (Prey.FoeNear(Prey.PlaceOf(agent), FEAR + 3f) is { } near)
            {
                shunned ??= near;
                continue;
            }
            tries++;
            if (FindWay(from, Prey.PlaceOf(agent)))
            {
                if (!ReferenceEquals(agent, Target))
                {
                    Target = agent;
                    _sinceBite = 0f;
                    BadMod.Log($"goes after {Prey.NameOf(agent)}, {Water.Distance(from, Prey.PlaceOf(agent)):0} m away{(_straight ? "" : $", round something in {_way.Count} steps")}; {_found.Count} in range.");
                }
                return true;
            }
        }
        Target = null;
        _shunned = shunned;
        return false;
    }

    private bool FindWay(float2 from, float2 to)
    {
        _wayIn = 0.4f;
        _wayTo = to;
        _straight = Water.IsStraight(from, to);
        return _straight || Water.FindWay(from, to, Berth, Chase + 12f, _way);
    }

    private void Launch()
    {
        State = DroneState.Hunting;
        Position = Berth;
        Velocity = float2.Zero;
        Level();
        _fallsFor = 0f;
        Bites = Kills = 0;
        _away = _sinceSeen = _snap = 0f;
        _warned = false;
        _slaps = _whaleBites = 0;
        BadMod.Log($"leaves the bay at {Position.X:0},{Position.Y:0}, battery {Charge:P0}, {Reach}.");
    }

    private void Hunt(float dt)
    {
        if (_fallsFor >= 0f)
        {
            // Out of the cage first, floor and all, and then it looks where to go.
            _fallsFor += dt;
            float before = Below.Y;
            Drift(new float2(0f, -FALL / FALLS * (0.4f + 1.2f * MathF.Min(1f, _fallsFor / FALLS))), dt);
            Open(1f, dt);
            Trim(dt, 4f);
            if (_fallsFor >= FALLS || Position.Y <= before)
            {
                _fallsFor = -1f;
                _wayIn = 0f;
            }
            return;
        }
        if (_slapFor >= 0f)
        {
            Fly(dt);
            return;
        }
        if (Prey.FoeNear(Position, FEAR) is { } foe)
        {
            Say($"{Prey.NameOf(foe)}! B.A.D. was never here");
            GoHome($"{Prey.NameOf(foe)} is {Water.Distance(Prey.PlaceOf(foe), Position):0} m away and it is afraid of it");
            _scared = true;
            return;
        }
        _scareIn -= dt;
        if (_scareIn <= 0f)
        {
            _scareIn = 0.4f;
            Fauna.Scare(this);
        }
        float home = Water.Distance(Position, Berth);
        if (Charge * BatteryLife < home * 1.6f / Speed + 8f)
        {
            GoHome($"battery {Charge:P0}, {home:0} m from the bay");
            return;
        }
        if (Target is not null && !Prey.IsGame(Target, Berth, Chase))
        {
            BadMod.Log($"{Prey.NameOf(Target)} is {(Target.IsDead ? "dead" : $"gone, {Water.Distance(Prey.PlaceOf(Target), Berth):0} m from the bay")}.");
            LeaveAlone(Target, 8f);
        }
        if (Target is null)
        {
            if (_lookIn <= 0f)
            {
                _lookIn = 0.3f;
                // Not at the very edge: that one would be out again at once.
                Choose(Position, MathF.Max(Wake, Chase * 0.85f));
            }
            if (Target is null)
            {
                _sinceSeen += dt;
                Patrol(dt);
                Open(0.15f, dt);
                if (_sinceSeen > PATROL)
                {
                    GoHome("nothing moves any more");
                }
                return;
            }
        }
        _sinceSeen = 0f;
        _sinceBite += dt;
        if (_sinceBite > PATIENCE)
        {
            BadMod.Log($"gives up {Prey.NameOf(Target)}: no bite in {PATIENCE:0} s.");
            LeaveAlone(Target, SULKS);
            return;
        }

        if (_held is not null)
        {
            Hold(dt);
            return;
        }
        if (_away > 0f)
        {
            // Past its prey, for another run.
            _away -= dt;
            Open(1f, dt);
            Swim(dt, Ahead, Speed, 99f);
            return;
        }
        float2 prey = Prey.PlaceOf(Target);
        float far = Water.Distance(Position, prey);
        if (_wayIn <= 0f && !FindWay(Position, prey))
        {
            BadMod.Log($"cannot get to {Prey.NameOf(Target)}.");
            // In a crack of the rock, likely: it will still be there in a while.
            LeaveAlone(Target, 60f);
            return;
        }
        Open(far < 12f ? 1f : 0.2f, dt);
        bool runs = _straight && far < DASH;
        Swim(dt, Heading(prey), runs ? (Drone?.BadDef.Dash ?? 14f) * BadMod.Share(BadMod.SpeedPercent) : Speed, _straight ? far - 1.2f : 1.5f);
        if (Prey.Gap(Target, Position + Ahead * TEETH) < 0.35f || Prey.Gap(Target, Position) < 0.45f)
        {
            Bite(Target);
        }
    }

    /// <summary>The jaws are shut on it, and stay shut.</summary>
    private void Bite(Agent prey)
    {
        _held = prey;
        _heldFor = _holds = 0f;
        _grip = (Position + Ahead * TEETH - Prey.PlaceOf(prey));
        _trail = Angle;
        if (Prey.IsCrew(prey))
        {
            Say($"B.A.D. has {Prey.NameOf(prey)}. It says it was authorized.");
        }
        Chew(prey);
    }

    /// <summary>
    /// It hangs on by its teeth, shakes its head and bites again and again. What is big or strong drags it along, a small
    /// fish does not. It lets go of what is dead, of what gets away into the vessel, and when something bites it off.
    /// </summary>
    private void Hold(float dt)
    {
        Agent prey = _held!;
        if (!ReferenceEquals(prey, Target))
        {
            LetGo("it is gone");
            return;
        }
        _heldFor += dt;
        _holds += dt;
        _sinceBite = 0f;
        Fauna.Pin(prey);
        float2 place = Prey.PlaceOf(prey);
        // It reaches the prey with the tip of its teeth, and sinks them in at once.
        _grip += (Prey.Flesh(prey, _grip) - _grip) * (1f - MathF.Exp(-16f * dt));
        float2 mouth = place + _grip;
        // Like a trailer: the body follows where the teeth are pulled.
        float2 pull = mouth - Position;
        if (pull.LengthSquared() > 0.04f)
        {
            float turn = MathF.IEEERemainder(MathF.Atan2(pull.Y, pull.X) - _trail, MathF.Tau);
            _trail += Math.Clamp(turn, -7f * dt, 7f * dt);
        }
        float shake = MathF.Sin(_heldFor * 17f) * 0.3f * MathF.Max(0.25f, 1f - _holds);
        Angle = MathF.IEEERemainder(_trail + shake, MathF.Tau);
        float2 landed = Water.Move(Position, mouth - Ahead * GRIP);
        Velocity = (landed - Position) / dt;
        Position = landed;
        _pace = MathF.Min(Velocity.Length(), Speed);
        float pause = prey is Human ? CREW_CHEW : CHEW;
        // It chews: a little open before each bite, then shut.
        Open(_holds > pause - 0.25f ? 0.75f : 0.2f, dt);
        Trim(dt, 7f);
        if (Water.Distance(Position + Ahead * GRIP, mouth) > 1.3f)
        {
            LetGo("torn off by what was in the way");
            return;
        }
        if (_holds >= pause)
        {
            _holds = 0f;
            Chew(prey);
        }
    }

    private void Chew(Agent prey)
    {
        float before = prey.CurrentHealth;
        float bite = (prey is Human ? CREW_BITE : Drone?.BadDef.Bite ?? 0.4f) * BadMod.Share(BadMod.BitePercent) * (prey is Shark ? ON_SHARKS : 1f);
        // No crumbs of life left by the rounding.
        prey.ApplyDamage(before - bite < 0.01f ? before + 0.01f : bite);
        Bites++;
        _sinceBite = 0f;
        _snap = 0.12f;
        bool dead = prey.IsDead;
        BadMod.Log($"bites {Prey.NameOf(prey)}: health {before:0.00} -> {(dead ? 0f : prey.CurrentHealth):0.00}{(dead ? ", dead" : "")}.");
        if (dead)
        {
            Kills++;
            LetGo("it is dead");
            Target = null;
            _lookIn = 0f;
        }
        else if (prey is Creature creature)
        {
            Fauna.Bitten(creature, this);
            if (creature is Whale whale && ++_whaleBites >= (_slaps == 0 ? WHALE_WAITS : WHALE_WAITS_LESS) && Tails.Answers(whale) is { } by)
            {
                LetGo("it is shaken off");
                _away = _slapFor = 0f;
                _whaleBites = 0;
                _hit = false;
                _slapper = by;
                Tails.Slap(by);
            }
        }
    }

    /// <summary>Off the whale, over its tail, and away with it. It never costs so much that it cannot get home.</summary>
    private void Fly(float dt)
    {
        _slapFor += dt;
        _sinceBite = _sinceSeen = 0f;
        Whale whale = _slapper!;
        float since = _slapFor - Tails.HIT, away = MathF.CopySign(1f, _hit ? _flies.X : Berth.X - Position.X);
        if (!_hit)
        {
            float2 way = Tails.Above(whale, _slapFor) - Position;
            float far = way.Length(), step = MathF.Min(far * (1f - MathF.Exp(-9f * dt)), 24f * dt);
            Drift(far > 0.01f ? way / far * (step / dt) : float2.Zero, dt);
            Turn(3.5f * dt);
            Open(0.7f, dt);
            if (since >= 0f)
            {
                _hit = true;
                _slaps++;
                // To the side of the bay, unless there is a wall.
                float2 up = new(away * 0.86f, 0.5f), other = new(-away * 0.86f, 0.5f);
                _flies = Water.IsStraight(Position, Position + up * 5f) || !Water.IsStraight(Position, Position + other * 5f) ? up : other;
                float home = (Water.Distance(Position, Berth) * 1.6f / Speed + 14f) / BatteryLife;
                Charge -= MathF.Max(0f, MathF.Min(Fauna.Loss * 2f, Charge - home));
                FlashUntil = GameTime.UnscaledElapsedTime + 0.25;
                BubbleManager.EmitAt(Position, 40, Torpedia.Ocean.OceanCurrent.SurfaceYAt(Position.X), indoors: false);
                Say($"{Prey.NameOf(whale)} has had enough of B.A.D.");
                BadMod.Log($"{Prey.NameOf(whale)} slaps the drone with its tail, {_slaps} of {SLAPS}: battery {Charge:P0}.");
            }
            return;
        }
        Drift(_flies * (FLIES * MathF.Exp(-2.2f * since)), dt);
        // Head over tail, slower and slower, and a shake of the head at the end.
        Turn(since < 1.1f ? 15f * MathF.Exp(-1.8f * since) * dt : MathF.Cos(since * 38f) * 7f * dt);
        Open(0.35f, dt);
        if (since < DAZED)
        {
            return;
        }
        _slapFor = -1f;
        _slapper = null;
        _pace = 0f;
        _wayIn = 0f;
        if (_slaps >= SLAPS || Charge < 0.35f)
        {
            if (Target is not null)
            {
                LeaveAlone(Target, LEARNS);
            }
            GoHome("the whale has won");
        }

        void Turn(float by) => Angle = MathF.IEEERemainder(Angle - by * away, MathF.Tau);
    }

    /// <summary>Carried by something else than its own tail.</summary>
    private void Drift(float2 velocity, float dt)
    {
        float2 to = Position + velocity * dt;
        to.Y = MathF.Min(to.Y, MathF.Max(Water.Roof, Position.Y));
        float2 landed = Water.Move(Position, to);
        Velocity = (landed - Position) / dt;
        Position = landed;
        KeepNoseOut(dt);
    }

    private void LetGo(string why)
    {
        if (_held is null)
        {
            return;
        }
        BadMod.Log($"lets go of {Prey.NameOf(_held)} after {_heldFor:0.0} s: {why}.");
        _held = null;
        _away = 0.4f;
        _wayIn = 0f;
    }

    /// <summary>Something bites back: it takes a part of the battery, and pushes.</summary>
    internal void IsBitten(Creature by, float loss)
    {
        if (!IsOut)
        {
            return;
        }
        Charge -= loss;
        FlashUntil = GameTime.UnscaledElapsedTime + 0.25;
        if (ReferenceEquals(by, _held))
        {
            LetGo("it was bitten off");
        }
        float2 push = Position - Prey.PlaceOf(by);
        _push += push.LengthSquared() > 0.01f ? push / push.Length() * 5f : float2.Zero;
        Say($"{Prey.NameOf(by)} bites back");
        BadMod.Log($"{Prey.NameOf(by)} bites the drone: battery {Charge:P0}.");
    }

    private void LeaveAlone(Agent agent, float seconds)
    {
        LetGo("it is left alone");
        double now = GameTime.ElapsedTime;
        foreach (Agent old in _leftAlone.Keys.Where(old => old.IsDestroying || _leftAlone[old] < now).ToList())
        {
            _leftAlone.Remove(old);
        }
        _leftAlone[agent] = now + seconds;
        Target = null;
        _lookIn = 0f;
    }

    /// <summary>Nothing to go after: it swims about for a while, never farther out than it is.</summary>
    private void Patrol(float dt)
    {
        _postIn -= dt;
        if (_postIn <= 0f || Water.Distance(Position, _post) < 2.5f)
        {
            _postIn = 1f;
            _post = Position;
            float most = MathF.Max(Wake, Water.Distance(Position, Berth));
            for (int i = 0; i < 12; i++)
            {
                (float sin, float cos) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
                float2 there = Position + new float2(cos, sin * 0.6f) * (9f + Random.Shared.NextSingle() * 9f);
                if (Water.Distance(there, Berth) < most && Water.Fits(there) && Water.IsStraight(Position, there))
                {
                    _post = there;
                    _postIn = 5f;
                    break;
                }
            }
        }
        float2 way = _post - Position;
        float far = way.Length();
        Swim(dt, far < 0.5f ? float2.Zero : way / far, Speed * 0.6f, MathF.Max(0f, far - 0.5f));
    }

    // ---- on the way home

    private void GoHome(string why)
    {
        LetGo("it goes home");
        _away = 0f;
        State = DroneState.Returning;
        _scared = false;
        Target = null;
        _returning = _settles = 0f;
        _enters = false;
        _wayIn = 0f;
        _lookIn = 1f;
        BadMod.Log($"goes home: {why}. {Bites} bites, {Kills} kills.");
    }

    private void Return(float dt)
    {
        _returning += dt;
        float2 berth = Berth;
        float far = Water.Distance(Position, berth);
        _settles = far < 0.7f ? _settles + dt : 0f;
        if ((far < 0.2f && MathF.Abs(Angle) < 0.12f && Roll > 0.95f) || _settles > 1.5f)
        {
            Fauna.CameHome(this);
            Dock("back by itself");
            return;
        }
        if (_returning > 45f)
        {
            Dock("it did not find the way for 45 s, so it is simply there");
            return;
        }
        if (Hunts && !_enters && _lookIn <= 0f)
        {
            _lookIn = 0.5f;
            if (Charge * BatteryLife > far * 1.6f / Speed + 25f && Choose(Position, Wake))
            {
                State = DroneState.Hunting;
                _scared = false;
                return;
            }
        }
        // From below, through the open floor. If there is no room under it, straight in.
        float2 goal = berth;
        if (far > FALL + 1.6f)
        {
            _enters = false;
        }
        if (!_enters && Water.Fits(Below))
        {
            goal = Below;
            far = Water.Distance(Position, goal);
            _enters = far < 0.8f;
            _wayIn = _enters ? 0f : _wayIn;
        }
        if (_wayIn <= 0f && !FindWay(Position, goal))
        {
            _straight = true;
        }
        Open(0.15f, dt);
        if (_straight && far < (goal.Y < berth.Y ? 1.5f : 3f))
        {
            // Into the cage the way it hangs there.
            Hover(dt, (_enters ? Straight(berth) : Heading(goal)) * MathF.Min(Speed, MathF.Max(far, _enters ? Water.Distance(Position, berth) : 0f) * 3f), 0f);
            return;
        }
        // Afraid, it goes as fast as it can.
        Swim(dt, Heading(goal), MathF.Min(_scared ? Speed * 1.5f : Speed, 2f + far * 2f), _straight ? far : 1.5f);
    }

    // ---- swimming

    /// <summary>Which way to swim to get there.</summary>
    private float2 Heading(float2 goal)
    {
        float2 next = goal;
        if (!_straight)
        {
            while (_way.Count > 1 && Water.Distance(Position, _way[0]) < 1.3f)
            {
                _way.RemoveAt(0);
            }
            next = _way.Count > 0 ? _way[0] : _wayTo;
        }
        float far = Water.Distance(Position, next);
        return far > 0.01f ? (next - Position) / far : float2.Zero;
    }

    private float2 Straight(float2 goal) => float2.NormalizeOrZero(goal - Position);

    private const float CIRCLE = 1.7f;

    /// <summary>
    /// It swims where its nose points, and has to turn to go elsewhere: after a bite that makes a small circle. One that
    /// takes too long gets tighter, so that it never goes round and round its prey.
    /// </summary>
    private void Swim(float dt, float2 way, float speed, float reach = 0f)
    {
        if (way.LengthSquared() < 0.01f)
        {
            Hover(dt, float2.Zero, MathF.Cos(Angle) < 0f ? MathF.PI : 0f);
            return;
        }
        // Rock, sand or a hull ahead: it pulls up in time and goes along it.
        float look = Math.Clamp(_pace * 0.42f, 1.2f, 6f);
        bool closes = !Water.IsClear(Position, Angle, look);
        float off = MathF.IEEERemainder(WayRound(MathF.Atan2(way.Y, way.X), MathF.Min(look, reach)) - Angle, MathF.Tau);
        if (MathF.Abs(off) > 2f)
        {
            // Nearly behind it: one side is as good as the other, so it takes the one with room and stays with it.
            if (_side == 0f)
            {
                float up = MathF.Cos(Angle) < 0f ? -1f : 1f;
                _side = HasRoom(up) ? up : HasRoom(-up) ? -up : MathF.Sign(off);
            }
            off = off * _side < 0f ? off + _side * MathF.Tau : off;
        }
        else
        {
            _side = 0f;
        }
        float sharp = MathF.Abs(off);
        _turning = sharp > 0.5f ? _turning + dt : 0f;
        _pace += (speed * (closes ? 0.7f : 1f) * (1f - 0.35f * MathF.Min(1f, sharp / 1.5f)) - _pace) * (1f - MathF.Exp(-4.5f * dt));
        float circle = MathF.Max(0.6f, (closes ? 0.8f : _straight && !_bumped ? CIRCLE : 1f) - MathF.Max(0f, _turning - 0.7f) * 1.5f);
        float most = MathF.Min(9f, MathF.Max(_pace, 3f) / circle) * dt;
        Angle = MathF.IEEERemainder(Angle + Math.Clamp(off * (1f - MathF.Exp(-14f * dt)), -most, most), MathF.Tau);
        Go(dt, Ahead * _pace);
    }

    /// <summary>The way it wants, or the nearest one with water ahead.</summary>
    private float WayRound(float wanted, float reach)
    {
        if (reach < 0.3f || Water.IsClear(Position, wanted, reach))
        {
            return wanted;
        }
        for (float turn = 0.25f; turn < 2.8f; turn += 0.25f)
        {
            bool up = Water.IsClear(Position, wanted + turn, reach), down = Water.IsClear(Position, wanted - turn, reach);
            if (up || down)
            {
                bool nearer = MathF.Abs(MathF.IEEERemainder(wanted + turn - Angle, MathF.Tau)) <= MathF.Abs(MathF.IEEERemainder(wanted - turn - Angle, MathF.Tau));
                return up && (!down || nearer) ? wanted + turn : wanted - turn;
            }
        }
        return wanted;
    }

    /// <summary>The body fits, but the jaws stick out: the nose turns along what it would go into.</summary>
    private void KeepNoseOut(float dt)
    {
        if (Water.IsOpen(Position + Ahead * Water.NOSE))
        {
            return;
        }
        for (float turn = 0.12f; turn < 2.4f; turn += 0.12f)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float there = Angle + turn * side;
                if (Water.IsOpen(Position + new float2(MathF.Cos(there), MathF.Sin(there)) * Water.NOSE))
                {
                    Angle = MathF.IEEERemainder(Angle + MathF.Min(turn, 16f * dt) * side, MathF.Tau);
                    return;
                }
            }
        }
    }

    /// <summary>Close over the ground and fast enough, it stirs up what lies there.</summary>
    private void Stir(float dt)
    {
        _stirIn -= dt;
        float pace = Velocity.Length();
        if (_stirIn > 0f || pace < 2.5f)
        {
            return;
        }
        for (float down = 0.5f; down <= 1.3f; down += 0.2f)
        {
            float2 ground = Position - new float2(0f, down);
            if (!SwimGrid.IsClearOfTerrain(SwimGrid.CellOf(ground)))
            {
                _stirIn = 0.05f;
                Silt.Puff(ground + new float2(0f, 0.15f), Velocity * 0.15f, 1.5f - down);
                return;
            }
        }
    }

    /// <summary>Is there water where it would come out of the turn?</summary>
    private bool HasRoom(float side)
    {
        float2 there = Position + new float2(-Ahead.Y, Ahead.X) * (side * CIRCLE * 2f);
        return there.Y < Water.Roof && Water.IsStraight(Position, there);
    }

    /// <summary>Slowly, in any direction, with its nose where it should be: to stop, and to get into the bay.</summary>
    private void Hover(float dt, float2 velocity, float nose)
    {
        Angle = MathF.IEEERemainder(Angle + MathF.IEEERemainder(nose - Angle, MathF.Tau) * (1f - MathF.Exp(-5f * dt)), MathF.Tau);
        _side = _turning = 0f;
        float2 now = Velocity + (velocity - Velocity) * (1f - MathF.Exp(-4.5f * dt));
        _pace = MathF.Max(0f, float2.Dot(now, Ahead));
        Go(dt, now);
    }

    private void Go(float dt, float2 velocity)
    {
        velocity += _push;
        _push *= MathF.Exp(-5f * dt);
        float roof = Water.Roof;
        float2 to = Position + velocity * dt;
        // The bay can be above the waterline: drop into the sea first.
        to.Y = Position.Y > roof ? MathF.Max(roof, Position.Y - 6f * dt) : MathF.Min(to.Y, roof);
        float2 landed = Water.Move(Position, to);
        float wanted = velocity.Length(), moved = Water.Distance(Position, landed) / dt;
        Velocity = moved < 1.5f * wanted + 7f ? (landed - Position) / dt : float2.Zero;
        Position = landed;
        // Against something it loses its pace and turns on the spot.
        _bumped = wanted > 1f && moved < wanted * 0.6f;
        if (_bumped)
        {
            _pace = MathF.Max(1.5f, MathF.Min(_pace, moved + 1f));
        }

        KeepNoseOut(dt);
        Stir(dt);
        Trim(dt, Velocity.Length());
    }

    /// <summary>Rolls on its belly, and beats its tail.</summary>
    private void Trim(float dt, float effort)
    {
        float side = MathF.Cos(Angle);
        if (MathF.Abs(side) > 0.15f)
        {
            _belly = MathF.Sign(side);
        }
        Roll = Toward(Roll, _belly, 6f * dt);
        Tail = (Tail + dt * (0.6f + effort * 0.28f)) % 1f;
    }

    private void Level()
    {
        Angle = _pace = _side = _turning = _away = 0f;
        _held = null;
        _slapFor = _fallsFor = _leaving = -1f;
        _slapper = null;
        _enters = false;
        _belly = Roll = 1f;
        _push = float2.Zero;
        _bumped = false;
    }

    /// <summary>The jaws open slowly, and shut at once on a bite.</summary>
    private void Open(float wanted, float dt)
    {
        Jaws = _snap > 0f ? Toward(Jaws, 0f, 16f * dt) : Toward(Jaws, wanted, 3f * dt);
        _snap -= dt;
    }

    private static float Toward(float from, float to, float most) => from + Math.Clamp(to - from, -most, most);

    // ---- battery, bay, zone

    private void UseBattery(float dt)
    {
        if (!IsOut)
        {
            return;
        }
        Charge -= dt / BatteryLife;
        if (Charge <= 0.2f && !_warned)
        {
            _warned = true;
            BadMod.Log($"battery {Charge:P0}, {Water.Distance(Position, Berth):0} m from the bay.");
        }
        if (Charge <= 0f)
        {
            LetGo("no battery");
            State = DroneState.Dead;
            Target = null;
            Velocity = float2.Zero;
            BadMod.Log($"battery empty: the drone is at {Position.X:0},{Position.Y:0}. Bring a sailor or the cage to it.");
        }
    }

    private void LookForRescue()
    {
        if (Water.Distance(Position, Berth) < PICK_UP_BY_VESSEL)
        {
            Dock("picked up by the vessel");
            return;
        }
        foreach (Human human in Parent?.Crew ?? [])
        {
            if (human is not null && !human.IsDead && Water.Distance(Position, Prey.PlaceOf(human)) < PICK_UP_BY_DIVER)
            {
                Dock($"picked up by {human.DisplayName}");
                return;
            }
        }
    }

    /// <summary>The vessel has sailed into another stretch of sea: the drone comes along.</summary>
    private void CheckZone()
    {
        VoxelData[]? zone = TerrainManager.Instance?.WorldArray;
        if (!ReferenceEquals(zone, _zone))
        {
            bool first = _zone is null;
            _zone = zone;
            _leftAlone.Clear();
            if (!first && State != DroneState.Docked)
            {
                Dock("the vessel changed zone");
            }
        }
    }

    private void Reset()
    {
        State = DroneState.Docked;
        Target = null;
        Velocity = float2.Zero;
        Jaws = 0f;
        Level();
        _lookIn = 2f;
    }

    private void Dock(string why)
    {
        if (State != DroneState.Returning)
        {
            Fauna.Forget(this);
        }
        bool idle = State == DroneState.Returning && Kills == 0;
        Reset();
        if (idle)
        {
            // It got nothing out there: no point in going out for the same thing right away.
            _lookIn = REST;
        }
        BadMod.Log($"in the bay: {why}. Battery {Charge:P0}{(idle ? $", rests {REST:0} s" : "")}.");
    }

    internal void Say(string notice)
    {
        Notice = notice;
        NoticeUntil = GameTime.UnscaledElapsedTime + 5.0;
    }

    // ---- what the player and the crew do with the bay

    public override bool CanTakeItem(Item item) => item is BadDrone && base.CanTakeItem(item);

    /// <summary>The console has been switched.</summary>
    internal void Told(bool on, bool powered)
    {
        _broken = false;
        _lookIn = 0f;
        Creature? foe = on && powered && State == DroneState.Docked && Drone is not null ? Prey.FoeNear(Berth, FEAR + 6f) : null;
        _clearIn = foe is null ? 0f : CLEAR;
        if (foe is null && on && powered && State == DroneState.Docked && Drone is not null && _leaving < 0f && Charge >= 0.5f && !IsDisabledByDamage && !Choose(Berth, Wake))
        {
            foe = _shunned;
        }
        _hidesFrom = foe is null ? null : Prey.NameOf(foe);
        if (on && powered)
        {
            if (State == DroneState.Docked && Drone is not null && _leaving < 0f && foe is null)
            {
                _shakes = SHAKES;
            }
            RingUntil = GameTime.UnscaledElapsedTime + 6.0;
        }
        string told = !on ? IsOut ? "Too late: B.A.D. comes back when it is done" : "B.A.D. stays in its cage"
            : !powered ? "The B.A.D. Console has no power"
            : Drone is null ? "There is no B.A.D. in the cage: make one at a bench and have a sailor dock it"
            : _hidesFrom is { } name ? HidesLine(name)
            : State == DroneState.Docked && Charge < 0.5f ? HasPower ? "It leaves when the battery is at half" : "Its battery is low and the cage has no power"
            : "B.A.D. is loose. Keep the crew inside";
        Say(told);
        BadMod.Log($"{told}. Drone {ShortState.ToLowerInvariant()}, battery {Charge:P0}.");
    }

    public override InteractionResult OnInteraction(InteractionObject interaction, bool doInteraction = false)
    {
        switch (interaction.Interaction)
        {
            // Only the console inside does that.
            case Interaction.On:
            case Interaction.Off:
                return InteractionResult.Hide;
            case Interaction.TakeItem:
                // The menu asks for this row twice: once plain (-1) and once for each place. Only the place answers.
                if (Drone is null || State != DroneState.Docked || _leaving >= 0f || interaction.InteractionChoice != 0)
                {
                    return InteractionResult.Hide;
                }
                if (CursorManager.Instance.SelectedHuman is not { } human)
                {
                    return InteractionResult.Disabled(DisabledReasonKind.NoCrewSelected);
                }
                if (doInteraction)
                {
                    InteractTask.Create(this, human, TakeDrone);
                }
                return InteractionResult.Enabled;
            default:
                return base.OnInteraction(interaction, doInteraction);
        }
    }

    /// <summary>In the hand, not worn as the game does with a scooter.</summary>
    private static readonly Action<Structure, Human> TakeDrone = (structure, human) =>
    {
        if (structure is BadBay { State: DroneState.Docked, _leaving: < 0f, Drone: { } drone } bay)
        {
            bay.DropFromStorage(drone);
            human.HoldOrDrop(drone);
            BadMod.Log($"{human.DisplayName} took the drone from the bay.");
        }
    };

    public override bool SetInStorage(Item item)
    {
        bool had = Drone is not null;
        bool stored = base.SetInStorage(item);
        if (stored && !had && Drone is not null)
        {
            BadMod.Log($"the drone is docked, battery {Charge:P0}.");
        }
        return stored;
    }

    internal string ShortState => State switch
    {
        _ when Drone is null => "None",
        DroneState.Docked when IsHiding => $"Hiding from {_hidesFrom}",
        DroneState.Docked when _leaving >= 0f => "It has seen something",
        DroneState.Docked when Hunts => Charge < 0.5f ? HasPower ? "Charging, then it hunts" : "Low battery, no power" : "Waiting for something to move",
        DroneState.Docked => "In its cage",
        DroneState.Hunting when _slapFor >= 0f => "Regretting it",
        DroneState.Hunting when _held is not null => $"Has {Prey.NameOf(_held)}",
        DroneState.Hunting => Target is null ? "Looking around" : $"After {Prey.NameOf(Target)}",
        DroneState.Returning => "On its way back",
        _ => "Battery empty"
    };

    public override void DrawTooltip()
    {
        base.DrawTooltip();
        ShowRing();
        ValueWidgets.Row("Hunt", Hunts ? "On" : Fleet.HasConsole ? "Off, at the console" : "Needs a B.A.D. Console inside");
        ReachRows();
        ValueWidgets.Row("Drone", ShortState);
        ValueWidgets.Row("Drone battery", $"{Charge * 100f:0}%");
        if (PowerTrouble is { } trouble)
        {
            ValueWidgets.Row("Power", trouble);
        }
    }

    /// <summary>What the two circles mean.</summary>
    internal static void ReachRows()
    {
        ValueWidgets.Row("Wakes up at", $"{Wake:0} m");
        ValueWidgets.Row("Lets go at", $"{Chase:0} m");
    }

    /// <summary>While the mouse is on the bay or on the console.</summary>
    internal void ShowRing() => RingUntil = Math.Max(RingUntil, GameTime.UnscaledElapsedTime + 0.4);

    // ---- save

    private const long SAVE_KIND = 0xBAD1;

    /// <summary>A mod cannot add a kind of save data, so the bay uses one of the game that holds a list of numbers.</summary>
    public override ThingData SerializeSave(bool onlyMakeDataObject = false)
    {
        DoorControlData data = new();
        if (!onlyMakeDataObject)
        {
            ThingData saved = data;
            InitialiseSaveData(ref saved);
            data.DoorIds =
            [
                SAVE_KIND, Hunts ? 1 : 0, (long)State, (long)MathF.Round(Position.X * 100f), (long)MathF.Round(Position.Y * 100f)
            ];
        }
        return data;
    }

    public override void DeserializeSave(ThingData saveData)
    {
        base.DeserializeSave(saveData);
        // Only for a saved game: a vessel copied from a design has its drone in the bay.
        if (saveData is DoorControlData { DoorIds: { Count: >= 5 } numbers } && numbers[0] == SAVE_KIND && (Parent?.SetReferenceId ?? false))
        {
            // Loading a game does not call it back either.
            State = numbers[2] switch
            {
                (long)DroneState.Hunting => DroneState.Hunting,
                (long)DroneState.Returning => DroneState.Returning,
                (long)DroneState.Dead => DroneState.Dead,
                _ => DroneState.Docked
            };
            Position = new float2(numbers[3] / 100f, numbers[4] / 100f);
            Gate = State == DroneState.Docked ? 0f : 1f;
            BadMod.Log($"from the save: {State} at {Position.X:0},{Position.Y:0}.");
        }
    }

    public override void OnDestroy()
    {
        Fleet.Leave(this);
        Fauna.Forget(this);
        base.OnDestroy();
    }
}
