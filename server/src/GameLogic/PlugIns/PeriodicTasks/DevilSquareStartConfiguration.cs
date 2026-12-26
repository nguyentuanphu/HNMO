// <copyright file="DevilSquareStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using HNMO.Interfaces;

/// <summary>
/// The devil square start configuration.
/// </summary>
public class DevilSquareStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>
    /// Gets the default configuration for devil square.
    /// </summary>
    public static DevilSquareStartConfiguration Default =>
        new()
        {
            PreStartMessageDelay = TimeSpan.Zero,
            EntranceOpenedMessage = LocalizedString.WithVietnamese(
                "Devil Square entrance is open and closes in {0} minute(s).",
                "Cổng Quảng Trường Quỷ đang mở và sẽ đóng sau {0} phút."),
            EntranceClosedMessage = LocalizedString.WithVietnamese(
                "Devil Square entrance closed.",
                "Cổng Quảng Trường Quỷ đã đóng."),
            TaskDuration = TimeSpan.FromMinutes(25),
            Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromMinutes(240)).ToList(),
        };
}