// <copyright file="MuHelperSettingsInitializationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Initialized the MU Helper settings when the player enters the world.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperSettingsInitializationPlugIn_Name), Description = nameof(PlugInResources.MuHelperSettingsInitializationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E2306042-8484-4082-9421-7D2DC03F7D51")]
public class MuHelperSettingsInitializationPlugIn : IPlayerStateChangedPlugIn
{
    private IGameContext? _watchedContext;

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState != PlayerState.EnteredWorld)
        {
            return default;
        }

        this.WatchMuHelperSettings(player.GameContext);

        if (previousState == PlayerState.CharacterSelection && player is not OfflinePlayer)
        {
            // Another character may have been selected on the same connection;
            // the previous character's settings must not carry over to it.
            // Offline players and bots get their settings before entering the world.
            player.MuHelperSettings = null;
        }

        if (player.MuHelperSettings is null)
        {
            if (player.SelectedCharacter?.MuHelperConfiguration is { } configuration)
            {
                player.MuHelperSettings = MuHelperFeaturePolicy.WrapForPlayer(MuHelperSettingsSerializer.TryDeserialize(configuration), player);
            }
            else if (player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>() is not null)
            {
                var defaultBlob = MuHelperFeaturePolicy.BuildNewCharacterBlob(player);
                player.MuHelperSettings = MuHelperFeaturePolicy.WrapForPlayer(MuHelperSettingsSerializer.TryDeserialize(defaultBlob), player);
            }
        }

        return default;
    }

    private void WatchMuHelperSettings(IGameContext gameContext)
    {
        if (Interlocked.CompareExchange(ref this._watchedContext, gameContext, null) is not null)
        {
            return;
        }

        gameContext.PlugInManager.PlugInConfigurationChanged += this.OnPlugInConfigurationChanged;
        gameContext.PlugInManager.PlugInActivated += this.OnPlugInSwitched;
        gameContext.PlugInManager.PlugInDeactivated += this.OnPlugInSwitched;
    }

    private void OnPlugInConfigurationChanged(object? sender, PlugInConfigurationChangedEventArgs e)
    {
        if (e.PlugInType == typeof(MuHelperFeaturePlugIn))
        {
            this.PushLivePolicy();
        }
    }

    private void OnPlugInSwitched(object? sender, PlugInEventArgs e)
    {
        if (e.PlugInType == typeof(MuHelperFeaturePlugIn))
        {
            this.PushLivePolicy();
        }
    }

    private void PushLivePolicy()
    {
        if (this._watchedContext is not { } gameContext)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await gameContext.ForEachPlayerAsync(async player =>
                {
                    if (player.SelectedCharacter is null || player.CurrentMap is null)
                    {
                        return;
                    }

                    if (player.SelectedCharacter.MuHelperConfiguration is null
                        && player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>() is not null)
                    {
                        var defaultBlob = MuHelperFeaturePolicy.BuildNewCharacterBlob(player);
                        player.MuHelperSettings = MuHelperFeaturePolicy.WrapForPlayer(MuHelperSettingsSerializer.TryDeserialize(defaultBlob), player);
                        await player.InvokeViewPlugInAsync<IMuHelperConfigurationUpdatePlugIn>(p => p.UpdateMuHelperConfigurationAsync(defaultBlob)).ConfigureAwait(false);
                    }

                    var vipLevel = UltimateAutoPlayPlugIn.GetVipLevel(player);
                    var json = SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext, await ClosedForPlayer.HiddenAsync(player).ConfigureAwait(false), vipLevel);
                    await player.InvokeViewPlugInAsync<IHnmoSeasonNineClientViewPlugIn>(p => p.ShowSeasonNineClientStateAsync(json)).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                gameContext.LoggerFactory.CreateLogger(nameof(MuHelperSettingsInitializationPlugIn)).LogWarning(ex, "Could not push updated MU Helper policy to online players.");
            }
        });
    }
}
