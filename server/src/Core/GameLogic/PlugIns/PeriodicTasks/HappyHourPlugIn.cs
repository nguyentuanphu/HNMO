// <copyright file="HappyHourPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Gives more experience and items for some hours.</summary>
/// <remarks>Unconfirmed: a message of the settings replaces the usual one.</remarks>
[Guid("6542E452-9780-45B8-85AE-4036422E9A6E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HappyHourPlugIn_Name), Description = nameof(PlugInResources.HappyHourPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HappyHourPlugIn : PeriodicTaskBasePlugIn<HappyHourConfiguration, PeriodicTaskGameServerState>
{
    /// <inheritdoc />
    public override object CreateDefaultConfig() => HappyHourConfiguration.Default;

    /// <inheritdoc />
    protected override PeriodicTaskGameServerState CreateState(IGameContext gameContext) => new(gameContext);

    /// <inheritdoc />
    protected override async ValueTask OnStartedAsync(PeriodicTaskGameServerState state)
    {
        var settings = this.Settings;
        if (state.Context is GameContext context)
        {
            var rates = new HappyHourRates(
                Math.Max(0, settings.ExperienceMultiplier),
                Math.Max(0, 1 + (settings.ItemDropBonusPercent / 100.0)),
                Math.Max(0, settings.ExcellentDropBonusPerTenThousand / 10_000.0));
            context.StartHappyHour(rates, state.NextRunUtc);
        }

        (await state.Context.GetPlayersAsync().ConfigureAwait(false))
            .ShowMessage(() => settings.StartMessage.ToString() is { Length: > 0 } message ? message : PlayerMessage.HappyHourEventHasBeenStarted);
    }

    /// <inheritdoc />
    protected override async ValueTask OnFinishedAsync(PeriodicTaskGameServerState state)
    {
        (state.Context as GameContext)?.StartHappyHour(HappyHourRates.None, default);
        (await state.Context.GetPlayersAsync().ConfigureAwait(false)).ShowMessage(() => this.Settings.EndMessage.ToString());
    }
}
