using TorpediaML;

namespace BAD;

/// <summary>A drone that leaves its bay by itself and bites whatever moves around it.</summary>
public sealed class BadMod : ITorpediaMod
{
    internal static Action<string> Log = _ => { };
    internal static ModSetting<int>? WakeRange, ChaseRange, BitePercent, BatteryPercent, SpeedPercent, HurtPercent, LightPercent;
    internal static ModSetting<bool>? BitesCrew, Revenge;

    internal static float Share(ModSetting<int>? percent) => (percent?.Value ?? 100) / 100f;

    public void OnLoad(ModContext context)
    {
        Log = line => context.Log("[bad] " + line);
        string version = VersionIn(Path.Combine(context.ModDirectory, "mod.toml"));
        context.Settings.Choice("version", "Version of the mod (only to read)", version, version);
        WakeRange = context.Settings.Slider("wake-range", "How near its cage something has to come for it to leave, in metres", 30, 10, 80);
        ChaseRange = context.Settings.Slider("chase-range", "How far from its cage it follows its prey, in metres", 60, 20, 120);
        BitesCrew = context.Settings.Toggle("bites-crew", "It bites your own crew too, when they are in the water", true);
        BitePercent = context.Settings.Slider("bite-percent", "Strength of a bite, in percent", 100, 25, 300);
        SpeedPercent = context.Settings.Slider("speed-percent", "Speed, in percent", 100, 50, 200);
        BatteryPercent = context.Settings.Slider("battery-percent", "Battery life, in percent", 100, 50, 300);
        LightPercent = context.Settings.Slider("light-percent", "Brightness of its light, in percent", 100, 0, 300);
        HurtPercent = context.Settings.Slider("hurt-percent", "Battery it loses when a reef shark bites back, in percent. The tail of a whale takes twice that", 15, 0, 50);
        Revenge = context.Settings.Toggle("revenge", "Those it leaves alive follow it home and attack the vessel", true);
        context.RegisterDefTag("BadBay", typeof(BadBayDef));
        context.RegisterDefTag("BadConsole", typeof(BadConsoleDef));
        context.RegisterDefTag("BadDrone", typeof(BadDroneDef));
        context.Harmony.PatchAll(typeof(BadMod).Assembly);
        Log($"{version} ready: {BadBay.Reach}, bites the crew: {BitesCrew.Value}, bite {BitePercent.Value}%, speed {SpeedPercent.Value}%, battery {BatteryPercent.Value}%, bitten back {HurtPercent.Value}%, revenge {Revenge.Value}.");
    }

    /// <summary>The version is written in one place only.</summary>
    internal static string VersionIn(string path)
    {
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                string[] parts = line.Split('=', 2);
                if (parts.Length == 2 && parts[0].Trim() == "version")
                {
                    return parts[1].Trim().Trim('"');
                }
            }
        }
        catch (Exception exception)
        {
            Log($"the version cannot be read: {exception.Message}");
        }
        return "unknown";
    }
}
