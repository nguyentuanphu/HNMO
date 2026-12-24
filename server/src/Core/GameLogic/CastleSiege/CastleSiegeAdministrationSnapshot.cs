// <copyright file="CastleSiegeAdministrationSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;

/// <summary>What the administration sees of the castle siege.</summary>
/// <param name="State">The state.</param>
/// <param name="StateStartTimeUtc">When it began.</param>
/// <param name="StateEndTimeUtc">When it ends.</param>
/// <param name="IsOccupied">Whether a guild owns the castle.</param>
/// <param name="OwnerGuildId">The guild which owns the castle.</param>
/// <param name="OwnerGuildName">The name of this guild.</param>
/// <param name="ChaosTax">The tax at the chaos machine, in percent.</param>
/// <param name="StoreTax">The tax of merchants, in percent.</param>
/// <param name="HuntTax">The price for the hunting zone.</param>
/// <param name="TributeMoney">The money in the treasury.</param>
/// <param name="Registrations">The registered guilds, in their order.</param>
/// <param name="Npcs">Everything which stands in the castle, by number and instance.</param>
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
    IReadOnlyList<CastleSiegeNpcAdministrationSnapshot> Npcs);
