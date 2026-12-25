using Brutal.Numerics;
using HarmonyLib;
using Torpedia;

namespace BAD;

/// <summary>
/// What the sea makes of the drone. The game does not tell a creature who has hurt it, so this does: the peaceful ones
/// swim away from the drone, a reef shark turns on it, and one that it leaves alive follows it home to the vessel.
/// All with the swimming, the charge and the flight that the game has given to each of them.
/// </summary>
internal static class Fauna
{
    private const float SCARE = 14f, TOO_FAR = 45f, HALF_DRONE = 0.9f;

    /// <summary>How fast a frightened fish goes, in metres a second. The drone does 9, and 14 at the end.</summary>
    private const float BOLT = 7.5f;
    private const double ANGRY = 45.0, AVENGE = 45.0, BETWEEN_BITES = 3.0;

    /// <summary>What a bite takes from the battery, of 1.</summary>
    internal static float Loss => (BadMod.HurtPercent?.Value ?? 15) / 100f;

    private sealed class Grudge(BadBay bay)
    {
        internal readonly BadBay Bay = bay;
        internal double Until, NextBite, BackOffUntil;

        /// <summary>The drone is home: now it is about the vessel.</summary>
        internal bool Avenges;

        /// <summary>A shark that has shot past and is turning round.</summary>
        internal bool Turns;
    }

    private static readonly Dictionary<Creature, Grudge> Grudges = [];
    private static readonly Action<Creature, float3, float, float>? FishFlees =
        AccessTools.Method(typeof(Creature), "TriggerSympatheticFlee")?.CreateDelegate<Action<Creature, float3, float, float>>();

    private static readonly AccessTools.FieldRef<Creature, CreatureAiState> Doing = AccessTools.FieldRefAccess<Creature, CreatureAiState>("_aiState");
    private static readonly AccessTools.FieldRef<Creature, float3> Threat = AccessTools.FieldRefAccess<Creature, float3>("_threatPosition");
    private static readonly AccessTools.FieldRef<Creature, float> Turned = AccessTools.FieldRefAccess<Creature, float>("_fleeScatterRad");
    private static readonly AccessTools.FieldRef<Creature, double> Since = AccessTools.FieldRefAccess<Creature, double>("_fleeStartTime");

    private static readonly HashSet<Creature> Panicked = [];
    private static readonly HashSet<Type> Deaf = [];
    private static bool _failed;

    // ---- what happens to the drone

    /// <summary>The drone has bitten it and it lives.</summary>
    internal static void Bitten(Creature creature, BadBay bay) => Safely(() =>
    {
        double now = GameTime.ElapsedTime;
        foreach (Creature gone in Grudges.Keys.Where(old => old.IsDestroying || old.IsDead).ToList())
        {
            Grudges.Remove(gone);
        }
        switch (creature)
        {
            case Shark { AiSlot: >= 0 } shark when shark.SharkDef.Ai.Strike is not null:
                // One that has had enough is not coming back for more.
                if (shark.Brain.Core.Phase != SharkPhase.Flee)
                {
                    TurnsOn(shark, bay, now);
                    shark.Brain.Core.NextThink = now;
                }
                break;
            default:
                Flee(creature, bay.Position);
                break;
        }
    });

    private static void TurnsOn(Creature creature, BadBay bay, double now)
    {
        if (!Grudges.TryGetValue(creature, out Grudge? grudge) || !ReferenceEquals(grudge.Bay, bay))
        {
            // It takes a moment to turn round to what hangs on it.
            grudge = Grudges[creature] = new Grudge(bay) { NextBite = now + 1.5 };
            BadMod.Log($"{Prey.NameOf(creature)} turns on the drone.");
        }
        grudge.Avenges = false;
        grudge.Until = now + ANGRY;
    }

    /// <summary>The drone is hunting: whoever is peaceful and near gets out of its way.</summary>
    internal static void Scare(BadBay bay) => Safely(() =>
    {
        Panicked.Clear();
        foreach (Creature creature in GameManager.AllCreatures)
        {
            // A whale does not run from something that small.
            if (creature is Whale || !IsPeaceful(creature) || Water.Distance(Prey.PlaceOf(creature), bay.Position) >= SCARE)
            {
                continue;
            }
            Panicked.Add(creature);
            // One that bolts takes its whole school along.
            if (!creature.CreatureDef.RunsOwnBrain && creature.ParentGroup?.GroupsMembers is { } school)
            {
                foreach (Creature other in school)
                {
                    if (IsPeaceful(other) && Water.Distance(Prey.PlaceOf(other), bay.Position) < SCARE * 2f)
                    {
                        Panicked.Add(other);
                    }
                }
            }
        }
        foreach (Creature creature in Panicked)
        {
            Flee(creature, bay.Position);
        }
    });

    private static bool IsPeaceful(Creature creature) =>
        creature is not (null or Shark or Squid or Kraken) && !creature.IsDestroying && !creature.IsDead;

    /// <summary>Home by its own strength. Those that are still angry have seen where it lives.</summary>
    internal static void CameHome(BadBay bay)
    {
        foreach ((Creature creature, Grudge grudge) in Grudges.ToList())
        {
            if (!ReferenceEquals(grudge.Bay, bay) || grudge.Avenges || creature.IsDestroying || creature.IsDead)
            {
                continue;
            }
            if (BadMod.Revenge?.Value ?? true)
            {
                grudge.Avenges = true;
                grudge.Until = GameTime.ElapsedTime + AVENGE;
                BadMod.Log($"{Prey.NameOf(creature)} has followed the drone home.");
            }
            else
            {
                grudge.Until = 0.0;
            }
        }
    }

    internal static void Forget(BadBay bay)
    {
        foreach (Creature creature in Grudges.Where(pair => ReferenceEquals(pair.Value.Bay, bay)).Select(pair => pair.Key).ToList())
        {
            Grudges.Remove(creature);
        }
    }

    /// <summary>A fish between the jaws of a drone of iron goes nowhere.</summary>
    internal static void Pin(Agent prey)
    {
        if (prey is Creature { CreatureDef.RunsOwnBrain: false } fish)
        {
            fish.CurrentMoveSpeed = 0f;
            fish.Velocity = float2.Zero;
        }
    }

    // ---- the peaceful ones

    /// <summary>A kind of creature that cannot be told to flee stays as it is, and the others still do.</summary>
    private static void Flee(Creature creature, float2 from)
    {
        if (Deaf.Contains(creature.GetType()))
        {
            return;
        }
        try
        {
            StartToFlee(creature, from);
        }
        catch (Exception exception)
        {
            Deaf.Add(creature.GetType());
            BadMod.Log($"creatures: {creature.GetType().Name} does not flee until the next start: {exception}");
        }
    }

    private static void StartToFlee(Creature creature, float2 from)
    {
        double now = GameTime.ElapsedTime;
        switch (creature)
        {
            case Dolphin { AiSlot: >= 0 } dolphin:
            {
                // Never one on its way to breathe.
                DolphinPhase phase = dolphin.Brain.Core.Phase;
                if (phase is DolphinPhase.Rise or DolphinPhase.Breathe)
                {
                    return;
                }
                if (phase != DolphinPhase.Flee)
                {
                    DolphinSense sense = dolphin.Sense(now);
                    if (sense.Airborne || sense.Turning)
                    {
                        return;
                    }
                    dolphin.Apply(new DolphinDecision(DolphinDecisionKind.StartFlee), in sense);
                    dolphin.Brain.Core.Point = Away(sense.Self, from);
                }
                dolphin.Brain.Core.ThreatPoint = from;
                break;
            }
            case Whale { AiSlot: >= 0 } whale:
            {
                WhalePhase phase = whale.Brain.Core.Phase;
                if (phase is WhalePhase.Rise or WhalePhase.Blow or WhalePhase.BreachDive or WhalePhase.Breach)
                {
                    return;
                }
                if (phase != WhalePhase.Startled)
                {
                    WhaleSense sense = whale.Sense(now);
                    if (sense.Airborne || sense.Turning)
                    {
                        return;
                    }
                    whale.Apply(new WhaleDecision(WhaleDecisionKind.StartStartled), in sense);
                    whale.Brain.Core.Point = Away(sense.Self, from);
                }
                whale.Brain.Core.ThreatPoint = from;
                break;
            }
            case ReefSquid { AiSlot: >= 0 } squid:
                if (squid.Brain.Core.Phase != ReefSquidPhase.Flee)
                {
                    ReefSquidSense sense = squid.Sense(now);
                    squid.Apply(new ReefSquidDecision(ReefSquidDecisionKind.Flee, from), in sense);
                }
                break;
            case Jellyfish { AiSlot: >= 0 } jellyfish:
                if (jellyfish.Brain.Core.Phase != JellyfishPhase.Recoil)
                {
                    JellyfishSense sense = jellyfish.Sense(now);
                    jellyfish.Apply(new JellyfishDecision(JellyfishDecisionKind.StartRecoil), in sense);
                    jellyfish.Brain.Core.ThreatPoint = from;
                    jellyfish.Brain.Core.Point = Away(sense.Self, from, jellyfish.JellyfishDef.Ai.Recoil.DistanceTiles);
                }
                break;
            default:
                if (!creature.CreatureDef.RunsOwnBrain)
                {
                    Bolt(creature, from, now);
                }
                break;
        }
    }

    /// <summary>
    /// Fish. The flight of the game is a calm one, from where the threat was at the start, all side by side: next to the
    /// drone it looks as if nothing happened. So they start with a jerk, each its own way, and know where the drone is now.
    /// </summary>
    private static void Bolt(Creature fish, float2 from, double now)
    {
        // Not those on a hook, in the air or attacking.
        if (Doing(fish) > CreatureAiState.Fleeing)
        {
            return;
        }
        float2 self = Prey.PlaceOf(fish);
        bool starts = Doing(fish) != CreatureAiState.Fleeing;
        if (starts)
        {
            float calm = MathF.Max(0.5f, fish.AgentStats?.Movement.Speed ?? 2f);
            FishFlees?.Invoke(fish, new float3(from, 0f), SCARE * 1.6f, Math.Clamp(BOLT / calm, 2f, 8f));
            if (Doing(fish) != CreatureAiState.Fleeing)
            {
                return;
            }
        }
        // Its own way, up to 40 degrees off, the same as long as it flees, and never into the rock.
        float own = ((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(fish) & 1023) / 511.5f - 1f) * 0.7f;
        float2 way = Away(self, from, 8f, own) - self;
        float2 straight = self - from;
        Threat(fish) = new float3(from, 0f);
        Since(fish) = now;
        Turned(fish) = MathF.Atan2(straight.X * way.Y - straight.Y * way.X, float2.Dot(straight, way));
        if (starts && way.LengthSquared() > 0.01f)
        {
            fish.Heading = new float3(way / way.Length(), 0f);
            fish.CurrentMoveSpeed = BOLT;
            fish.Velocity = fish.Heading.XY * BOLT;
        }
    }

    /// <summary>A place away from there with nothing in between.</summary>
    private static float2 Away(float2 self, float2 from, float far = 16f, float own = 0f)
    {
        float2 away = self - from;
        float angle = away.LengthSquared() < 0.01f ? 0f : MathF.Atan2(away.Y, away.X) + own;
        foreach (float turn in (ReadOnlySpan<float>)[0f, 0.5f, -0.5f, 1f, -1f, 1.5f, -1.5f])
        {
            (float sin, float cos) = MathF.SinCos(angle + turn);
            float2 there = CreatureLegs.UnderCeiling(self + new float2(cos, sin) * far, 2f);
            if (Water.Distance(self, there) > far * 0.5f && SwimGrid.HasClearLine(self, there))
            {
                return there;
            }
        }
        return self + new float2(MathF.Cos(angle), MathF.Sin(angle)) * 3f;
    }

    // ---- the others

    /// <summary>True when the shark has been told what to do, and its own mind is not asked.</summary>
    internal static bool Drives(Shark shark, in SharkDecision decision, in SharkSense sense)
    {
        if (_failed || !Grudges.TryGetValue(shark, out Grudge? grudge))
        {
            return false;
        }
        if (shark.Brain.Core.Phase == SharkPhase.Breach || sense.Airborne)
        {
            return false;
        }
        double now = sense.Now;
        SharkAiSpec ai = shark.SharkDef.Ai;
        if (decision.Kind is SharkDecisionKind.StartFlee or SharkDecisionKind.StartBreakOff)
        {
            Grudges.Remove(shark);
            shark.Apply(in decision, in sense);
            if (grudge.Bay.IsOut)
            {
                shark.Brain.Core.ThreatPoint = grudge.Bay.Position;
                shark.Brain.Core.Point = Away(sense.Self, grudge.Bay.Position);
            }
            BadMod.Log($"{Prey.NameOf(shark)} has had enough and flees.");
            return true;
        }
        if (decision.Kind == SharkDecisionKind.Enrage)
        {
            return false;
        }
        if (now > grudge.Until || (!grudge.Avenges && !grudge.Bay.IsOut)
            || (!grudge.Avenges && Water.Distance(sense.Self, grudge.Bay.Position) > TOO_FAR))
        {
            LetGo(in sense, "calms down");
            return true;
        }
        if (grudge.Avenges)
        {
            HullVisitParams? visit = ai.HullVisit;
            if (visit is null || sense.Vessel is null)
            {
                LetGo(in sense, "calms down");
                return true;
            }
            if (sense.VesselDistance <= visit.SenseRangeTiles * 0.8f)
            {
                // From here on it is an attack of the game, with its warning.
                LetGo(in sense, "takes it out on the vessel");
                shark.WanderCentre = sense.Self;
                shark.MakeVisitReady();
                return true;
            }
        }

        ref SharkBrain brain = ref shark.Brain;
        brain.Core.LastHealth = sense.Health;
        if (now >= grudge.BackOffUntil)
        {
            float2 goal = grudge.Avenges ? sense.VesselCentre : grudge.Bay.Position;
            // A shark cannot turn round while it charges. When it has shot past, it slows down, turns and comes again.
            float2 way = goal - sense.Self;
            float side = shark.Heading.X >= 0f ? 1f : -1f;
            bool past = way.LengthSquared() > 1f && way.X * side < -0.25f * way.Length();
            if (past && brain.Prey == SharkPrey.None && brain.Core.Phase is SharkPhase.Charge or SharkPhase.Recoil)
            {
                brain.Core.Enter(SharkPhase.Cruise, now, 10f);
                grudge.Turns = true;
            }
            else if (!past)
            {
                grudge.Turns = false;
            }
            if (!grudge.Turns && (brain.Core.Phase != SharkPhase.Charge || brain.Prey != SharkPrey.None))
            {
                shark.Apply(new SharkDecision(SharkDecisionKind.GiveUp), in sense, grudge);
                brain.Prey = SharkPrey.None;
                brain.Core.EndPursuit();
                brain.Core.Enter(SharkPhase.Charge, now, ai.Strike.ChargeTimeoutSeconds);
            }
            brain.Core.Point = CreatureLegs.UnderCeiling(goal, ai.Waypoints.CeilingMarginTiles);
            if (!grudge.Avenges && now >= grudge.NextBite && Water.Distance(sense.Self, goal) < ai.Strike.ReachTiles + HALF_DRONE)
            {
                Hurt(shark, grudge, now);
                grudge.BackOffUntil = now + ai.Strike.RecoilSeconds;
                brain.Core.Enter(SharkPhase.Recoil, now, ai.Strike.RecoilSeconds);
                brain.Core.Point = CreatureLegs.UnderCeiling(sense.Self + float2.NormalizeOrZero(shark.Heading.XY) * (float.IsFinite(ai.Strike.RecoilDistanceTiles) ? MathF.Max(4f, ai.Strike.RecoilDistanceTiles) : 6f), ai.Waypoints.CeilingMarginTiles);
            }
        }
        brain.Core.Restamp(now, true, ai.Senses);
        return true;

        void LetGo(in SharkSense sense, string why)
        {
            Grudges.Remove(shark);
            shark.Apply(new SharkDecision(SharkDecisionKind.GiveUp), in sense);
            BadMod.Log($"{Prey.NameOf(shark)} {why}.");
        }
    }

    /// <summary>The game's own end of what the shark was doing, with the grudge put aside for that moment.</summary>
    private static void Apply(this Shark shark, SharkDecision decision, in SharkSense sense, Grudge grudge)
    {
        Grudges.Remove(shark);
        shark.Apply(in decision, in sense);
        Grudges[shark] = grudge;
    }

    private static void Hurt(Creature creature, Grudge grudge, double now)
    {
        grudge.NextBite = now + BETWEEN_BITES;
        grudge.Until = now + ANGRY;
        grudge.Bay.IsBitten(creature, Loss);
    }

    /// <summary>If the game has changed under the mod, the creatures go back to minding their own business.</summary>
    internal static void Failed(Exception exception)
    {
        _failed = true;
        Grudges.Clear();
        BadMod.Log($"creatures: they do not react to the drone until the next start: {exception}");
    }

    private static void Safely(Action action)
    {
        if (_failed)
        {
            return;
        }
        try
        {
            action();
        }
        catch (Exception exception)
        {
            Failed(exception);
        }
    }
}

[HarmonyPatch(typeof(Shark), nameof(Shark.Apply))]
internal static class SharkReacts
{
    private static bool Prefix(Shark __instance, ref SharkDecision decision, ref SharkSense sense)
    {
        try
        {
            return !Fauna.Drives(__instance, in decision, in sense);
        }
        catch (Exception exception)
        {
            Fauna.Failed(exception);
            return true;
        }
    }
}
