// <copyright file="AutoPlayDailyTimeState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Persistent container storing per-day Auto Play elapsed seconds so usage survives restarts.</summary>
public sealed class AutoPlayDailyTimeState
{
    /// <summary>Gets or sets accumulated seconds keyed by <c>{dayKey}:{playerKey}</c>.</summary>
    public Dictionary<string, double> UsedSecondsByDayAndPlayer { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
