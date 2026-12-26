// <copyright file="BloodCastleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using HNMO.Interfaces;

/// <summary>
/// The blood castle start configuration.
/// </summary>
public class BloodCastleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>
    /// Gets the default configuration for blood castle.
    /// </summary>
    public static BloodCastleStartConfiguration Default =>
        new()
        {
            PreStartMessageDelay = TimeSpan.Zero,
            EntranceOpenedMessage = LocalizedString.WithVietnamese(
                "Blood Castle entrance is open and closes in {0} minute(s).",
                "Cổng Huyết Lâu đang mở và sẽ đóng sau {0} phút."),
            EntranceClosedMessage = LocalizedString.WithVietnamese(
                "Blood Castle entrance closed.",
                "Cổng Huyết Lâu đã đóng."),
            TaskDuration = TimeSpan.FromMinutes(20),
            Timetable = GenerateTimeSequence(TimeSpan.FromMinutes(240), startLimit: new TimeOnly(1, 0)).ToList(),
        };
}