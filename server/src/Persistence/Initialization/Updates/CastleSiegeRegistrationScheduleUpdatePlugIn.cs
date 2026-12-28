// <copyright file="CastleSiegeRegistrationScheduleUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Widens the default Castle Siege guild registration window from Monday only to Day 0 00:00–Day 1 23:59
/// (Sunday 00:00 through Monday 23:59), preserving any host-customized schedule.
/// </summary>
[PlugIn]
[Guid("6B7D4C30-5F1A-4E93-A22D-7C8E4B0F9101")]
public class CastleSiegeRegistrationScheduleUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => "Castle Siege registration starts on Sunday";

    /// <inheritdoc />
    public override string Description => "Updates the default Castle Siege registration window from Monday only to Sunday 00:00 through Monday 23:59 when the schedule still matches the old default.";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 28, 1, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.CastleSiegeConfiguration is not { StateSchedule: { } schedule })
        {
            return ValueTask.CompletedTask;
        }

        var idle1 = schedule.FirstOrDefault(e => e.State == CastleSiegeState.Idle1);
        var registerGuild = schedule.FirstOrDefault(e => e.State == CastleSiegeState.RegisterGuild);
        var idle2 = schedule.FirstOrDefault(e => e.State == CastleSiegeState.Idle2);

        if (idle1 is { DayOfWeek: DayOfWeek.Sunday, Hour: 0, Minute: 0 }
            && registerGuild is { DayOfWeek: DayOfWeek.Monday, Hour: 0, Minute: 0 }
            && idle2 is { DayOfWeek: DayOfWeek.Tuesday, Hour: 0, Minute: 0 })
        {
            schedule.Remove(idle1);
            registerGuild.DayOfWeek = DayOfWeek.Sunday;
            registerGuild.Hour = 0;
            registerGuild.Minute = 0;
        }

        return ValueTask.CompletedTask;
    }
}
