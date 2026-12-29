// <copyright file="CastleSiegeConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The configuration of the castle siege.
/// </summary>
[Cloneable]
public partial class CastleSiegeConfiguration
{
    /// <summary>Gets or sets a value indicating whether the castle siege is enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the time for holding the crown, in seconds.</summary>
    public int CrownHoldTimeSeconds { get; set; } = 30;

    /// <summary>Gets or sets the minimum level for the registration.</summary>
    public int RegisterMinLevel { get; set; } = 200;

    /// <summary>Gets or sets the minimum number of members for the registration.</summary>
    public int RegisterMinMembers { get; set; } = 20;

    /// <summary>Gets or sets the sign of lord.</summary>
    public virtual ItemDefinition? SignOfLordItemDefinition { get; set; }

    /// <summary>Gets or sets the level of the sign of lord.</summary>
    public byte SignOfLordItemLevel { get; set; } = 3;

    /// <summary>Gets or sets the minimum number of seconds for the reward of participants.</summary>
    public int ParticipantRewardMinSeconds { get; set; }

    /// <summary>Gets or sets the maximum number of attacking guilds.</summary>
    public int MaxAttackingGuilds { get; set; } = 3;

    /// <summary>Gets or sets the guild score for the castle siege.</summary>
    public int GuildScoreCastleSiege { get; set; }

    /// <summary>Gets or sets the guild score for the members in the castle siege.</summary>
    public int GuildScoreCastleSiegeMembers { get; set; }

    /// <summary>Gets or sets the price for buying a gate.</summary>
    public int GateBuyPrice { get; set; }

    /// <summary>Gets or sets the price for buying a statue.</summary>
    public int StatueBuyPrice { get; set; }

    /// <summary>Gets or sets the cost of repairing a health point of a gate.</summary>
    public int GateRepairCostPerHealthPoint { get; set; } = 5;

    /// <summary>Gets or sets the cost of repairing a health point of a statue.</summary>
    public int StatueRepairCostPerHealthPoint { get; set; } = 3;

    /// <summary>Gets or sets the cost of a repair for each upgrade level.</summary>
    public int RepairCostPerUpgradeLevel { get; set; } = 1_000_000;

    /// <summary>Gets or sets the map of the castle siege.</summary>
    public virtual GameMapDefinition? CastleSiegeMapDefinition { get; set; }

    /// <summary>Gets or sets the map of the land of trials.</summary>
    public virtual GameMapDefinition? LandOfTrialsMapDefinition { get; set; }

    /// <summary>Gets or sets the item of the reward.</summary>
    public virtual ItemDefinition? RewardItemDefinition { get; set; }

    /// <summary>Gets or sets a value indicating whether the Lord's Mix is enabled.</summary>
    public bool LordsMixEnabled { get; set; }

    /// <summary>Gets or sets the maximum number of Lord's Mix uses per period.</summary>
    public int LordsMixLimit { get; set; }

    /// <summary>Gets or sets the period over which <see cref="LordsMixLimit"/> applies.</summary>
    public LordsMixLimitPeriod LordsMixLimitPeriod { get; set; }

    /// <summary>Gets the schedule of the states.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeStateScheduleEntry> StateSchedule { get; protected set; } = null!;

    /// <summary>Gets the definitions of the NPCs.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeNpcDefinition> NpcDefinitions { get; protected set; } = null!;

    /// <summary>Gets the upgrades of the defense of gates.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeUpgradeDefinition> GateDefenseUpgrades { get; protected set; } = null!;

    /// <summary>Gets the upgrades of the life of gates.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeUpgradeDefinition> GateLifeUpgrades { get; protected set; } = null!;

    /// <summary>Gets the upgrades of the defense of statues.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeUpgradeDefinition> StatueDefenseUpgrades { get; protected set; } = null!;

    /// <summary>Gets the upgrades of the life of statues.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeUpgradeDefinition> StatueLifeUpgrades { get; protected set; } = null!;

    /// <summary>Gets the upgrades of the regeneration of statues.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeUpgradeDefinition> StatueRegenUpgrades { get; protected set; } = null!;

    /// <summary>Gets the zones of the attack machines.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeZoneDefinition> AttackMachineZones { get; protected set; } = null!;

    /// <summary>Gets the zones of the defense machines.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CastleSiegeZoneDefinition> DefenseMachineZones { get; protected set; } = null!;

    /// <summary>Gets or sets the area in which the defense appears again.</summary>
    [MemberOfAggregate]
    public virtual CastleSiegeZoneDefinition? DefenseRespawnArea { get; set; }

    /// <summary>Gets or sets the area in which the attack appears again.</summary>
    [MemberOfAggregate]
    public virtual CastleSiegeZoneDefinition? AttackRespawnArea { get; set; }

    /// <inheritdoc />
    public override string ToString() => typeof(CastleSiegeConfiguration).GetTypeCaption();
}
