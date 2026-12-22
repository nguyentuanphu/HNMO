// <copyright file="MagicEffectDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Attributes;

/// <summary>
/// The definition of a magic effect.
/// </summary>
[Cloneable]
public partial class MagicEffectDefinition
{
    /// <summary>Gets or sets the number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the sub type.</summary>
    public byte SubType { get; set; }

    /// <summary>Gets or sets a value indicating whether observers are informed.</summary>
    public bool InformObservers { get; set; }

    /// <summary>Gets or sets a value indicating whether death stops the effect.</summary>
    public bool StopByDeath { get; set; }

    /// <summary>Gets or sets a value indicating whether the duration is sent.</summary>
    public bool SendDuration { get; set; }

    /// <summary>Gets or sets a value indicating whether the duration depends on the level of the target.</summary>
    public bool DurationDependsOnTargetLevel { get; set; }

    /// <summary>Gets or sets the divisor of the target level for monsters.</summary>
    public float MonsterTargetLevelDivisor { get; set; } = 1f;

    /// <summary>Gets or sets the divisor of the target level for players.</summary>
    public float PlayerTargetLevelDivisor { get; set; } = 1f;

    /// <summary>Gets or sets the chance.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? Chance { get; set; }

    /// <summary>Gets or sets the chance for PvP.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? ChancePvp { get; set; }

    /// <summary>Gets or sets the duration.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? Duration { get; set; }

    /// <summary>Gets or sets the duration for PvP.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? DurationPvp { get; set; }

    /// <summary>Gets the power-ups.</summary>
    [MemberOfAggregate]
    public virtual ICollection<PowerUpDefinition> PowerUpDefinitions { get; protected set; } = null!;

    /// <summary>Gets the power-ups for PvP.</summary>
    [MemberOfAggregate]
    public virtual ICollection<PowerUpDefinition> PowerUpDefinitionsPvp { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => $"{this.Name} ({this.Number})";
}
