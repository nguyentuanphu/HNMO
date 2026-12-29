// <copyright file="GremoryCaseEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

/// <summary>Represents a pending Gremory Case reward awaiting player claim.</summary>
/// <param name="RewardId">The unique reward identifier.</param>
/// <param name="AccountLoginName">The owning account login name.</param>
/// <param name="CharacterName">Optional character restriction; empty allows any character on the account.</param>
/// <param name="ItemGroup">The item definition group.</param>
/// <param name="ItemNumber">The item definition number.</param>
/// <param name="ItemLevel">The item level.</param>
/// <param name="Durability">The item durability (0 uses definition default).</param>
/// <param name="Source">The reward origin label.</param>
/// <param name="ExpiresAtUtc">The UTC expiration timestamp.</param>
/// <param name="AuthCode">Optional non-zero claim authorization code.</param>
public sealed record GremoryCaseEntry(
    Guid RewardId,
    string AccountLoginName,
    string CharacterName,
    byte ItemGroup,
    short ItemNumber,
    byte ItemLevel,
    byte Durability,
    string Source,
    DateTime ExpiresAtUtc,
    uint AuthCode = 0);
