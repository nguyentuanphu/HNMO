// <copyright file="SeasonNineSystemsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Muun;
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
    private MuunService? _muuns;

    /// <inheritdoc />
    public SeasonNineSystemsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the state store backing Muun companion persistence.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Gets or sets the state file name backing Muun companion persistence.</summary>
    public string? StateFileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets the Season 9 Muun companion gameplay service.</summary>
    public MuunService Muuns => this._muuns ??= new(
        () => this.StateStore,
        () => this.StateFileName,
        () => this.Configuration ??= new(),
        this.IsActiveFor);

    /// <summary>Builds a safe disabled Muun state payload with empty lists so clients never dereference missing arrays.</summary>
    /// <param name="message">Optional status message.</param>
    /// <returns>The serialized JSON payload.</returns>
    public static string CreateDisabledMuunPayload(string? message = null) => JsonSerializer.Serialize(new
    {
        enabled = false,
        equipped = Array.Empty<object>(),
        inventory = Array.Empty<object>(),
        items = Array.Empty<object>(),
        pets = Array.Empty<object>(),
        message = message ?? string.Empty,
    });

    /// <summary>Builds a safe disabled Pentagram state payload with empty lists so clients never dereference missing arrays.</summary>
    /// <param name="message">Optional status message.</param>
    /// <returns>The serialized JSON payload.</returns>
    public static string CreateDisabledPentagramPayload(string? message = null) => JsonSerializer.Serialize(new
    {
        enabled = false,
        equipped = Array.Empty<object>(),
        pentagrams = Array.Empty<object>(),
        errtels = Array.Empty<object>(),
        items = Array.Empty<object>(),
        slots = Array.Empty<object>(),
        grades = Array.Empty<object>(),
        message = message ?? string.Empty,
    });

    /// <summary>Gets the effective master level cap for <paramref name="player"/>, clamping to the realm table maximum.</summary>
    /// <param name="player">The player.</param>
    /// <param name="realmMaximumMasterLevel">The realm leveling table maximum master level.</param>
    /// <returns>The effective master level cap.</returns>
    public static int GetEffectiveMasterLevelCap(Player player, int realmMaximumMasterLevel)
    {
        if (Find(player.GameContext) is not { } plugIn || !plugIn.IsActiveFor(player))
        {
            return realmMaximumMasterLevel;
        }

        var configuredCap = (plugIn.Configuration ??= new()).MasterLevelMaxCap;
        return configuredCap > 0 ? Math.Min(realmMaximumMasterLevel, configuredCap) : realmMaximumMasterLevel;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SeasonNineSystemsConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection
            || currentState == PlayerState.Disconnected
            || currentState == PlayerState.Finished)
        {
            this.Muuns.ClearPlayerEffects(player);
            return;
        }

        if (previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld || !this.IsActiveFor(player))
        {
            return;
        }

        await this.Muuns.RefreshPlayerEffectsAsync(player, notifyClient: true).ConfigureAwait(false);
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
        => this.Muuns.SendStateAsync(player, requested, message);

    /// <summary>Sends Pentagram/Errtel system state to <see cref="IHnmoPentagramViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>The task.</returns>
    /// <remarks>Emits <c>enabled: false</c> with safe empty arrays until full F5:5B gameplay is wired.</remarks>
    public ValueTask SendPentagramStateAsync(Player player, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var json = JsonSerializer.Serialize(new
        {
            enabled = false,
            equipped = Array.Empty<object>(),
            pentagrams = Array.Empty<object>(),
            errtels = Array.Empty<object>(),
            items = Array.Empty<object>(),
            slots = Array.Empty<object>(),
            grades = Array.Empty<object>(),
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
