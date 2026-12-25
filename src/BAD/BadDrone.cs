using System.Xml.Serialization;
using Torpedia;

namespace BAD;

/// <summary>The drone as an item: made at a bench, carried by a sailor, docked in its bay. Its charge stays with it.</summary>
public sealed class BadDroneDef : EquipmentDef
{
    /// <summary>How long a full battery lasts, and how long the bay takes to fill it.</summary>
    [XmlAttribute("BatterySeconds")]
    public float BatterySeconds = 120f;

    [XmlAttribute("ChargeSeconds")]
    public float ChargeSeconds = 90f;

    /// <summary>In metres per second: on the way, and in the last metres before a bite.</summary>
    [XmlAttribute("Speed")]
    public float Speed = 9f;

    [XmlAttribute("Dash")]
    public float Dash = 14f;

    /// <summary>What a bite takes from a creature. A harpoon takes 0.25.</summary>
    [XmlAttribute("Bite")]
    public float Bite = 0.4f;

    public override Thing ToInstance() => new BadDrone(this);
}

public sealed class BadDrone(BadDroneDef def) : Equipment(def)
{
    internal BadDroneDef BadDef { get; } = def;

    public override InteractionResult OnInteraction(InteractionObject interaction, bool doInteraction = false) =>
        // Nobody wears it.
        interaction.Interaction == Interaction.Equip ? InteractionResult.Hide : base.OnInteraction(interaction, doInteraction);
}
