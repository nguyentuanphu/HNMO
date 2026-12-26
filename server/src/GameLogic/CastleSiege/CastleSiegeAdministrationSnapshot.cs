// <copyright file="CastleSiegeAdministrationSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>
/// An immutable snapshot of Castle Siege state for administrative display.
/// </summary>
/// <param name="State">The current Castle Siege state.</param>
/// <param name="StateStartTimeUtc">The UTC time at which the current state started.</param>
/// <param name="StateEndTimeUtc">The UTC time at which the current state ends.</param>
/// <param name="IsOccupied">Whether a guild owns the castle.</param>
/// <param name="OwnerGuildId">The persistent identifier of the owning guild.</param>
/// <param name="OwnerGuildName">The name of the owning guild, when it can be resolved.</param>
/// <param name="ChaosTax">The Chaos Machine tax percentage.</param>
/// <param name="StoreTax">The personal-store tax percentage.</param>
/// <param name="HuntTax">The Land of Trials entrance fee.</param>
/// <param name="TributeMoney">The accumulated tribute.</param>
/// <param name="Registrations">The registered guilds.</param>
/// <param name="Npcs">The configured Castle Siege NPCs.</param>
/// <param name="RewardItemGroup">The item group of the participation reward item, if configured.</param>
/// <param name="RewardItemNumber">The item number of the participation reward item, if configured.</param>
/// <param name="GuildScoreCastleSiege">The guild score awarded to the winning guild.</param>
/// <param name="GuildScoreCastleSiegeMembers">The guild score awarded to winning alliance member guilds.</param>
/// <param name="ParticipantRewardMinSeconds">The minimum participation time in seconds for the item reward.</param>
/// <param name="LordsMixEnabled">Whether the Lord's Mix can be used.</param>
/// <param name="LordsMixLimit">The successful Lord's Mixes per period; 0 is no limit.</param>
/// <param name="LordsMixLimitPeriod">The period of the limit.</param>
public sealed record CastleSiegeAdministrationSnapshot(
    CastleSiegeState State,
    DateTime StateStartTimeUtc,
    DateTime StateEndTimeUtc,
    bool IsOccupied,
    Guid? OwnerGuildId,
    string? OwnerGuildName,
    byte ChaosTax,
    byte StoreTax,
    int HuntTax,
    long TributeMoney,
    IReadOnlyList<CastleSiegeRegistrationSnapshot> Registrations,
    IReadOnlyList<CastleSiegeNpcAdministrationSnapshot> Npcs,
    byte? RewardItemGroup = null,
    short? RewardItemNumber = null,
    int GuildScoreCastleSiege = 0,
    int GuildScoreCastleSiegeMembers = 0,
    int ParticipantRewardMinSeconds = 0,
    bool LordsMixEnabled = true,
    int LordsMixLimit = 0,
    LordsMixLimitPeriod LordsMixLimitPeriod = LordsMixLimitPeriod.Day);
