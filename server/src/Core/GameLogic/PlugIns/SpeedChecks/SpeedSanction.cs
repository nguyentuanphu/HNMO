// <copyright file="SpeedSanction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

/// <summary>What happens to a player who is too fast.</summary>
/// <param name="IsWarned">Whether the player is told.</param>
/// <param name="IsDisconnected">Whether the player is disconnected.</param>
/// <param name="IsBanned">Whether the account is banned.</param>
public readonly record struct SpeedSanction(bool IsWarned, bool IsDisconnected, bool IsBanned)
{
    /// <summary>Decides what happens.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="warnings">The number of warnings, with this one.</param>
    /// <param name="canPunish">Whether it's a usual player.</param>
    /// <returns>What happens.</returns>
    public static SpeedSanction Decide(SpeedHackDetectConfiguration settings, int warnings, bool canPunish)
        => !canPunish || settings.ObserveOnly ? default
            : warnings > settings.MaxWarnings && (settings.AutoBan || settings.DisconnectOnViolation) ? new(false, settings.DisconnectOnViolation, settings.AutoBan)
            : new(true, false, false);
}
