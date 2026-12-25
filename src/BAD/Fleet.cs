using Torpedia;

namespace BAD;

/// <summary>
/// The bays and consoles of the player's vessel. One joins when it runs its first frame: the game also makes copies for its menus and
/// for the cursor, which never do.
/// </summary>
internal static class Fleet
{
    private static readonly List<BadBay> Bays = [];
    private static readonly List<BadConsole> Consoles = [];

    internal static bool IsEmpty => Bays.Count == 0;

    internal static IEnumerable<BadBay> Aboard
    {
        get
        {
            Submarine? vessel = GameManager.PlayerSubmarine;
            foreach (BadBay bay in Bays)
            {
                if (vessel is not null && !bay.IsDestroying && ReferenceEquals(bay.Parent, vessel))
                {
                    yield return bay;
                }
            }
        }
    }

    internal static void Join(BadBay bay)
    {
        if (!Bays.Contains(bay) && bay.Parent is Submarine { IsPlayerSub: true })
        {
            Bays.RemoveAll(old => old.IsDestroying || !ReferenceEquals(old.Parent, bay.Parent));
            Bays.Add(bay);
        }
    }

    internal static void Leave(BadBay bay) => Bays.Remove(bay);

    internal static bool HasConsole => Consoles.Exists(IsAboard);

    /// <summary>One console that is on, with power, is enough for every bay.</summary>
    internal static bool LetsLoose => Consoles.Exists(console => IsAboard(console) && console.IsOnAndPowered);

    private static bool IsAboard(BadConsole console) =>
        !console.IsDestroying && GameManager.PlayerSubmarine is { } vessel && ReferenceEquals(console.Parent, vessel);

    internal static void Join(BadConsole console)
    {
        if (!Consoles.Contains(console) && console.Parent is Submarine { IsPlayerSub: true })
        {
            Consoles.RemoveAll(old => old.IsDestroying || !ReferenceEquals(old.Parent, console.Parent));
            Consoles.Add(console);
        }
    }

    internal static void Leave(BadConsole console) => Consoles.Remove(console);
}
