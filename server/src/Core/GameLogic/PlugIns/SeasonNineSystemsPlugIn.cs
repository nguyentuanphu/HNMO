// <copyright file="SeasonNineSystemsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Manages Season 9 Muun companions, Pentagram/Errtel settings, and Season 9 realm progression caps.</summary>
[Guid("7c2e9d14-5b08-4f61-8a32-1e9b4c7d8e05")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineSystemsPlugIn_Name), Description = nameof(PlugInResources.SeasonNineSystemsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SeasonNineSystemsPlugIn :
    IFeaturePlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<SeasonNineSystemsConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <inheritdoc />
    public SeasonNineSystemsConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SeasonNineSystemsConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld || !this.IsActiveFor(player))
        {
            return;
        }

        await this.SendMuunStateAsync(player, requested: false).ConfigureAwait(false);
        await this.SendPentagramStateAsync(player).ConfigureAwait(false);
    }

    /// <summary>Returns whether Season 9 systems apply to <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if enabled and allowed on the player's realm.</returns>
    public bool IsActiveFor(Player player)
    {
        var settings = this.Configuration ??= new();
        return settings.Enabled && (!settings.SeasonNineOnly || player.GameContext.Realm == RealmKind.SeasonNine);
    }

    /// <summary>Sends Muun system state to <see cref="IHnmoMuunViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether explicitly requested.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendMuunStateAsync(Player player, bool requested = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var active = this.IsActiveFor(player) && settings.MuunEnabled;
        var json = JsonSerializer.Serialize(new
        {
            enabled = active,
            evoPointMultiplier = settings.MuunEvoPointMultiplier,
            strictConditions = settings.MuunStrictConditions,
            enforceDatePeriod = settings.MuunEnforceDatePeriod,
            levelUpEnergyCost = settings.MuunLevelUpEnergyCost,
            exchangeEnabled = settings.MuunExchangeEnabled,
            exchangeNpcNumber = settings.MuunExchangeNpcNumber,
            exchangeEvolutionStones = settings.MuunExchangeEvolutionStones,
            message = message ?? string.Empty,
        });

        return player.InvokeViewPlugInAsync<IHnmoMuunViewPlugIn>(x => x.ShowMuunAsync(json, requested));
    }

    /// <summary>Sends Pentagram/Errtel system state to <see cref="IHnmoPentagramViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendPentagramStateAsync(Player player, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var active = this.IsActiveFor(player) && settings.PentagramEnabled;
        var json = JsonSerializer.Serialize(new
        {
            enabled = active,
            elementalDamageMultiplier = settings.PentagramElementalDamageMultiplier,
            elementalAdvantageBonusPct = settings.PentagramElementalAdvantageBonusPct,
            errtelLevelUpZenPerLevel = settings.ErrtelLevelUpZenPerLevel,
            errtelLevelUpBaseRatePct = settings.ErrtelLevelUpBaseRatePct,
            errtelRankUpZen = settings.ErrtelRankUpZen,
            errtelRankUpRatePct = settings.ErrtelRankUpRatePct,
            errtelExtractZen = settings.ErrtelExtractZen,
            message = message ?? string.Empty,
        });

        return player.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(x => x.ShowPentagramAsync(json));
    }

    internal static SeasonNineSystemsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<SeasonNineSystemsPlugIn>();
}
