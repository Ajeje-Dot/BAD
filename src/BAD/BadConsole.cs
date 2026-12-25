using Torpedia;
using Torpedia.ModSystem;
using Torpedia.Ui;

namespace BAD;

public sealed class BadConsoleDef : PoweredDeviceDef
{
    public override Thing ToInstance() => new BadConsole(this);
}

/// <summary>
/// The only switch of the hunt, inside the vessel. It is the plain on and off of the game: a sailor has to walk to it, and
/// the game saves it. It lets every bay of the vessel loose, and it does not call back a drone that is already out.
/// </summary>
public sealed class BadConsole : PoweredDevice
{
    private readonly int _lever, _eyes;
    private bool _settling;
    private bool? _was;

    public BadConsole(BadConsoleDef def) : base(def)
    {
        _lever = FindHandleIndex("Lever");
        _eyes = FindHandleIndex("Eyes");
    }

    /// <summary>The game turns on whatever has just been built. Not this one.</summary>
    public override bool IsOn
    {
        get => base.IsOn;
        set
        {
            if (!_settling)
            {
                base.IsOn = value;
            }
        }
    }

    public override void OnVesselRegistered(GridBase vessel)
    {
        _settling = true;
        try
        {
            base.OnVesselRegistered(vessel);
        }
        finally
        {
            _settling = false;
        }
    }

    /// <summary>A game loads paused: the lever has to be right before the first frame.</summary>
    public override void OnFinishedLoading()
    {
        base.OnFinishedLoading();
        Fleet.Join(this);
        ShowLever();
    }

    private void ShowLever()
    {
        if (_lever >= 0 && _eyes >= 0 && Sprites is { } sprites)
        {
            // The lever is where the sailor left it. The red light needs power, and shines by itself.
            sprites[_lever].Enabled = IsOn;
            sprites[_eyes].Enabled = IsOnAndPowered;
            sprites[_eyes].ForceUnlit = true;
        }
    }

    public override bool EachFrame()
    {
        if (!base.EachFrame())
        {
            return false;
        }
        Fleet.Join(this);
        ShowLever();
        if (_was != IsOn)
        {
            // Not on the first frame: that is a console just built or loaded.
            if (_was is not null)
            {
                BadMod.Log($"the console is turned {(IsOn ? "on" : "off")}{(IsOn && !IsOnAndPowered ? ", but it has no power" : "")}.");
                foreach (BadBay bay in Fleet.Aboard)
                {
                    bay.Told(IsOn, IsOnAndPowered);
                }
            }
            _was = IsOn;
        }
        return true;
    }

    public override void DrawTooltip()
    {
        base.DrawTooltip();
        ValueWidgets.Row("Hunt", !IsOn ? "Off" : IsOnAndPowered ? "On" : "On, but no power");
        BadBay.ReachRows();
        bool any = false;
        foreach (BadBay bay in Fleet.Aboard)
        {
            any = true;
            bay.ShowRing();
            ValueWidgets.Row("Drone", $"{bay.ShortState}, {bay.Charge * 100f:0}%");
        }
        if (!any)
        {
            ValueWidgets.Row("Drone", "No B.A.D. Cage on the hull");
        }
    }

    public override void OnDestroy()
    {
        Fleet.Leave(this);
        base.OnDestroy();
    }
}
