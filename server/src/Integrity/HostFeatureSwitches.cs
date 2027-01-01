// <copyright file="HostFeatureSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.Collections.Generic;

/// <summary>What the HNMO Hub has switched, for a kind of host or for a single one. Whatever is missing keeps its default.</summary>
/// <param name="Features">The switched functions: <see langword="true"/> is on.</param>
/// <param name="PlayerLimit">The players online at once, or <see langword="null"/>.</param>
/// <param name="BotLimit">The bots online at once in one season, or <see langword="null"/>.</param>
/// <param name="ReferralPlayers">Optional signed raised free player limit from the 5-host referral gift (Row 49).</param>
public sealed record HostFeatureSwitches(IReadOnlyDictionary<string, bool> Features, int? PlayerLimit = null, int? BotLimit = null, int? ReferralPlayers = null)
{
    /// <summary>Gets the switches of a Hub which has said nothing.</summary>
    public static HostFeatureSwitches None { get; } = new(new Dictionary<string, bool>());
}
