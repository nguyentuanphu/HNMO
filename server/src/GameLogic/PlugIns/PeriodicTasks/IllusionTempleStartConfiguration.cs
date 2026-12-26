// <copyright file="IllusionTempleStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel;
using HNMO.GameLogic.MiniGames;
using HNMO.Interfaces;

/// <summary>
/// The Illusion temple start configuration.
/// </summary>
public class IllusionTempleStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>
    /// Gets the default configuration for Illusion Temple.
    /// </summary>
    public static IllusionTempleStartConfiguration Default =>
        new()
        {
            PreStartMessageDelay = TimeSpan.Zero,
            EntranceOpenedMessage = LocalizedString.WithVietnamese(
                "Illusion Temple entrance is open and closes in {0} minute(s).",
                "Cổng Đền Ảo Ảnh đang mở và sẽ đóng sau {0} phút."),
            EntranceClosedMessage = LocalizedString.WithVietnamese(
                "Illusion Temple entrance closed.",
                "Cổng Đền Ảo Ảnh đã đóng."),
            TaskDuration = TimeSpan.FromMinutes(15),
            Timetable = PeriodicTaskConfiguration.GenerateTimeSequence(TimeSpan.FromMinutes(120)).ToList(),
        };

    /// <summary>
    /// Gets or sets what each member of the winning team gets. It's edited on the page of the timetable, where the items
    /// have their pictures and names; settings which were saved before it existed get the original prize.
    /// </summary>
    [Browsable(false)]
    public PrizeBag WinnerPrize { get; set; } = PrizeBag.CreateIllusionTemple();
}