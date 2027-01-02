// <copyright file="HubRemoteControlConsent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// The host's permission to control this server through the linked hub account. It is given on the admin panel for a few hours
/// at most and ends by itself; without it no command is asked for or carried out.
/// </summary>
public static class HubRemoteControlConsent
{
    /// <summary>The longest time the permission can be given for, in minutes.</summary>
    public const int MaxMinutes = 240;

    /// <summary>Determines whether the permission holds now.</summary>
    /// <param name="settings">The host's settings as they are saved now; <see langword="null"/> when they can't be read.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns><see langword="true"/> only when the saved file holds a permission which hasn't ended.</returns>
    public static bool IsGiven(HostSettings? settings, DateTimeOffset nowUtc) =>
        settings is { IsOldCopy: false, IsFromMissingFile: false, HubRemoteControlUntilUtc: { } untilUtc }
        && untilUtc > nowUtc

        // Further away than the panel can set it: the file was written by hand or the clock was put back.
        && untilUtc <= nowUtc.AddMinutes(MaxMinutes);
}
