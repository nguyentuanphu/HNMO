// <copyright file="ChaosCastleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using HNMO.Interfaces;

/// <summary>
/// The chaos castle start configuration.
/// </summary>
public class ChaosCastleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>
    /// Gets the default configuration for chaos castle.
    /// </summary>
    public static ChaosCastleStartConfiguration Default =>
        new()
        {
            PreStartMessageDelay = TimeSpan.Zero,
            EntranceOpenedMessage = LocalizedString.WithVietnamese(
                "Chaos Castle entrance is open and closes in {0} minute(s).",
                "Cổng Hỗn Nguyên Lâu đang mở và sẽ đóng sau {0} phút."),
            EntranceClosedMessage = LocalizedString.WithVietnamese(
                "Chaos Castle entrance closed.",
                "Cổng Hỗn Nguyên Lâu đã đóng."),
            TaskDuration = TimeSpan.FromMinutes(15),
            Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromMinutes(240), startLimit: new TimeOnly(2, 0)).ToList(),
        };
}