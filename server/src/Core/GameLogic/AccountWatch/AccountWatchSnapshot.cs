// <copyright file="AccountWatchSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountWatch;

/// <summary>Read-only live status snapshot returned to the signed-in owner of an account.</summary>
/// <param name="AccountName">Owner account login name.</param>
/// <param name="CharacterName">Active character name.</param>
/// <param name="Online">Whether the character is currently connected or offline-leveling.</param>
/// <param name="AutoPlayPaused">Whether auto-play is paused.</param>
/// <param name="OfflineLevelingActive">Whether offline leveling is enabled.</param>
/// <param name="LootFilterProfile">Current loot filter profile key.</param>
/// <param name="MapName">Current map name.</param>
/// <param name="Alerts">Recent account alerts.</param>
public sealed record AccountWatchSnapshot(
    string AccountName,
    string CharacterName,
    bool Online,
    bool AutoPlayPaused,
    bool OfflineLevelingActive,
    string LootFilterProfile,
    string MapName,
    IReadOnlyList<AccountWatchAlert> Alerts);
