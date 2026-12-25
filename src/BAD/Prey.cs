using Brutal.Numerics;
using HarmonyLib;
using Torpedia;

namespace BAD;

/// <summary>What the drone goes after: whatever moves in the water near its bay and is no match for it. It is a predator, not a weapon.</summary>
internal static class Prey
{
    private static readonly Func<Creature, bool>? IsMarked =
        AccessTools.Method(typeof(AreaOrder), "IsAttackTarget", [typeof(Creature)])?.CreateDelegate<Func<Creature, bool>>();

    internal static bool IsCrew(Agent agent) => agent is Human { Side: PersonSide.Player };

    internal static float2 PlaceOf(Agent agent) => agent is Creature creature ? creature.AimPoint : (float2)agent.Transform.Position;

    /// <summary>The life of a reef shark: the strongest of the dangerous ones that it dares to bite.</summary>
    private const float DARES = 1.6f;

    /// <summary>
    /// Too much for it: great whites, hammerheads, orcas, giant squid, giant crabs, the Kraken. An order to attack them does
    /// not change that.
    /// </summary>
    internal static bool IsFoe(Creature creature)
    {
        if (creature is Kraken or Squid)
        {
            return true;
        }
        return creature.CreatureStats?.Difficulty is { IsAggressive: true } kind && (creature.MaximumHealth > DARES || (kind.LargeCreature && creature is not Shark));
    }

    /// <summary>A giant jellyfish is as big as a submarine and leaves nothing behind.</summary>
    private static bool IsScenery(Creature creature) => creature.HarvestResourceDef is null && creature.CreatureStats?.Difficulty is { LargeCreature: true };

    /// <summary>The nearest one that it is afraid of and can see from there.</summary>
    internal static Creature? FoeNear(float2 from, float range)
    {
        Creature? nearest = null;
        foreach (Creature creature in GameManager.AllCreatures)
        {
            if (creature is null || creature.IsDestroying || creature.IsDead || !IsFoe(creature))
            {
                continue;
            }
            float2 at = PlaceOf(creature);
            float far = Water.Distance(at, from);
            if (far < range && SwimGrid.HasClearLine(from, at))
            {
                range = far;
                nearest = creature;
            }
        }
        return nearest;
    }

    internal static string NameOf(Agent agent) => agent.DisplayName;

    /// <summary>
    /// The nearest place well inside the body, from the middle of the prey: the middle itself for a small one. The box of a
    /// body has empty corners, so what counts is the oval in it.
    /// </summary>
    internal static float2 Flesh(Agent agent, float2 offset)
    {
        float2 middle = float2.Zero, half = new(0.3f, 0.5f);
        if (agent is Creature creature && creature.TryBodyBox(out float2 min, out float2 max))
        {
            middle = (min + max) * 0.5f - PlaceOf(agent);
            half = (max - min) * 0.5f;
        }
        half = new float2(MathF.Max(0.02f, half.X * 0.85f - 0.3f), MathF.Max(0.02f, half.Y * 0.85f - 0.3f));
        float2 from = offset - middle;
        float far = MathF.Sqrt(from.X * from.X / (half.X * half.X) + from.Y * from.Y / (half.Y * half.Y));
        return far <= 1f ? offset : middle + from / far;
    }

    /// <summary>From a place to the nearest point of its body.</summary>
    internal static float Gap(Agent agent, float2 from)
    {
        float2 at = PlaceOf(agent), half = new(0.35f, 0.6f);
        if (agent is Creature creature && creature.TryBodyBox(out float2 min, out float2 max))
        {
            at = (min + max) * 0.5f;
            half = (max - min) * 0.5f;
        }
        float x = MathF.Max(0f, MathF.Abs(from.X - at.X) - half.X), y = MathF.Max(0f, MathF.Abs(from.Y - at.Y) - half.Y);
        return MathF.Sqrt(x * x + y * y);
    }

    internal static bool IsGame(Agent agent, float2 centre, float range)
    {
        if (agent is null || agent.IsDestroying || agent.IsDead)
        {
            return false;
        }
        float2 at = PlaceOf(agent);
        if (Water.Distance(at, centre) > range || at.Y > GameManager.SurfacePosition - 0.2f)
        {
            return false;
        }
        return agent switch
        {
            // Even it is not that stupid.
            Creature creature => !IsFoe(creature) && !IsScenery(creature),
            // Castaways and people of missions are left alone, and so is anybody inside the vessel.
            Human human => human.Side != PersonSide.Neutral && (human.Side != PersonSide.Player || (BadMod.BitesCrew?.Value ?? true))
                && human.IsOceanOrWater() && !human.Indoors && HostileBrain.IsPresent(human) && !Water.IsInVessel(at),
            _ => false
        };
    }

    /// <summary>Everything it could go after, best first: what the player has marked for attack, then what is nearest.</summary>
    internal static void Find(float2 centre, float range, float2 from, Func<Agent, bool> refused, List<(Agent Agent, float Rank)> found)
    {
        found.Clear();
        foreach (Creature creature in GameManager.AllCreatures)
        {
            Consider(creature);
        }
        ReadOnlySpan<int> slots = Agents.DensePool.ActiveSlots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (Agents.DensePool.AtSlot(slots[i]) is Human human)
            {
                Consider(human);
            }
        }
        found.Sort((a, b) => a.Rank.CompareTo(b.Rank));

        void Consider(Agent agent)
        {
            if (IsGame(agent, centre, range) && !refused(agent))
            {
                bool marked = agent is Creature creature && (IsMarked?.Invoke(creature) ?? false);
                found.Add((agent, Water.Distance(from, PlaceOf(agent)) - (marked ? 1000f : 0f)));
            }
        }
    }
}
