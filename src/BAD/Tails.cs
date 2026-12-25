using Brutal.Numerics;
using HarmonyLib;
using Torpedia;

namespace BAD;

/// <summary>
/// A whale does not bite. What it has is a tail, and the game can lift it already, for a dive: here it goes down first and
/// then up, fast, with the drone above it.
/// </summary>
internal static class Tails
{
    /// <summary>Seconds from the start until the tail hits, and until it is at rest again.</summary>
    internal const float HIT = 0.62f, OVER = 1.6f;

    private const float DOWN = -0.75f, UP = 0.85f;

    /// <summary>How near a calf its mother has to be to do it for her.</summary>
    private const float MOTHER = 16f;

    private static readonly Dictionary<Whale, double> Slaps = [];
    private static readonly Action<MarineMammal, float>? Lift = AccessTools.PropertySetter(typeof(MarineMammal), nameof(MarineMammal.TailLift))?.CreateDelegate<Action<MarineMammal, float>>();

    /// <summary>Whose tail answers for this one. Nobody's while it leaps or turns round, or for a calf on its own.</summary>
    internal static Whale? Answers(Whale bitten)
    {
        Whale? by = bitten;
        if (bitten.AiSlot >= 0 && bitten.IsCalf)
        {
            by = bitten.Mother is { IsDead: false, IsDestroying: false } mother && Water.Distance(Prey.PlaceOf(mother), Prey.PlaceOf(bitten)) < MOTHER ? mother : null;
        }
        return by is null || by.AiSlot < 0 || by.Airborne || by.Turning || by.Phase is WhalePhase.BreachDive or WhalePhase.Breach ? null : by;
    }

    internal static void Slap(Whale whale)
    {
        foreach (Whale gone in Slaps.Keys.Where(old => old.IsDestroying || old.IsDead).ToList())
        {
            Slaps.Remove(gone);
        }
        Slaps[whale] = GameTime.ElapsedTime;
    }

    /// <summary>From -1 to 1, after so many seconds.</summary>
    internal static float LiftAt(float t) => t switch
    {
        < 0.42f => DOWN * Smooth(t / 0.42f),
        < HIT => DOWN + (UP - DOWN) * Smooth((t - 0.42f) / (HIT - 0.42f)),
        < 0.8f => UP,
        < OVER => UP * (1f - Smooth((t - 0.8f) / (OVER - 0.8f))),
        _ => 0f
    };

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    /// <summary>A little above the end of its tail when that is at rest: where the drone is when it gets hit.</summary>
    internal static float2 Above(Whale whale, float t)
    {
        float size = whale.BodyScale, reach = whale.Body.FlukeLift * size;
        ReadOnlySpan<float2> spine = whale.DrawnSpine();
        float2 end = spine.Length > 0
            ? spine[^1] - new float2(0f, reach * LiftAt(t))
            : Prey.PlaceOf(whale) - float2.NormalizeOrZero(whale.Heading.XY) * (whale.Body.Length * size * 0.5f);
        return end + new float2(0f, reach * 0.55f + 0.4f);
    }

    /// <summary>After the game has decided what the tail does.</summary>
    internal static void Move(Whale whale)
    {
        if (Slaps.Count == 0 || !Slaps.TryGetValue(whale, out double start))
        {
            return;
        }
        float t = (float)(GameTime.ElapsedTime - start);
        if (t is < 0f or >= OVER || whale.Airborne || Lift is null)
        {
            Slaps.Remove(whale);
            return;
        }
        Lift(whale, LiftAt(t));
    }
}

[HarmonyPatch(typeof(Whale), "Motor")]
internal static class WhaleSlaps
{
    private static bool _failed;

    private static void Postfix(Whale __instance)
    {
        if (_failed)
        {
            return;
        }
        try
        {
            Tails.Move(__instance);
        }
        catch (Exception exception)
        {
            _failed = true;
            BadMod.Log($"whales: their tails stay down until the next start: {exception}");
        }
    }
}
