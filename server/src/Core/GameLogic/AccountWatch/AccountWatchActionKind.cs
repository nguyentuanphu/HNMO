// <copyright file="AccountWatchActionKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountWatch;

/// <summary>Quick actions supported by account watch for absent players.</summary>
public enum AccountWatchActionKind
{
    /// <summary>Pause or resume auto-play.</summary>
    ToggleAutoPlay = 0,

    /// <summary>Safely return the character to town.</summary>
    ReturnToTown = 1,

    /// <summary>Enable or disable offline leveling.</summary>
    ToggleOfflineLeveling = 2,

    /// <summary>Switch the active loot filter profile.</summary>
    SwitchLootFilter = 3,
}
