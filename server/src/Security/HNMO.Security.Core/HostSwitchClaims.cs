// <copyright file="HostSwitchClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>The functions and limits which the Hub switched for one kind of host or for a single host.</summary>
/// <param name="Features">The switched functions by their key; whatever is missing keeps its default.</param>
/// <param name="PlayerLimit">The players online at once; <c>null</c> keeps the default.</param>
/// <param name="BotLimit">The bots online at once in one season; <c>null</c> keeps the default.</param>
/// <param name="ReferralPlayers">Optional signed raised free player limit from the 5-host referral gift (Row 49); ignored by 1.0.9 servers.</param>
public sealed record HostSwitchClaims(IReadOnlyDictionary<string, bool> Features, int? PlayerLimit, int? BotLimit, int? ReferralPlayers = null);
