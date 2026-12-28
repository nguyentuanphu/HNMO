// <copyright file="DiscordProvisioningResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Result of <see cref="DiscordBot.SetUpDiscordServerAsync"/> (§2.2).</summary>
public sealed record DiscordProvisioningResult(
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Existing,
    IReadOnlyList<string> Failed,
    IReadOnlyList<string> PublicFallbackCategories);
