// <copyright file="ResetStatsAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Action to reset a character's stats back to base values and refund the invested points.
/// </summary>
public class ResetStatsAction
{
    private readonly Player _player;
    private readonly NonPlayerCharacter? _npc;
    private readonly LogoutAction _logoutAction = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ResetStatsAction"/> class.
    /// </summary>
    /// <param name="player">Player to reset stats for.</param>
    /// <param name="npc">Optional NPC through which the stat reset was requested.</param>
    public ResetStatsAction(Player player, NonPlayerCharacter? npc = null)
    {
        this._player = player;
        this._npc = npc;
    }

    /// <summary>
    /// Resets the character stats to base values and refunds invested points.
    /// </summary>
    public async ValueTask ResetStatsAsync()
    {
        var statResetFeature = this._player.GameContext.FeaturePlugIns.GetPlugIn<StatResetFeaturePlugIn>();
        if (statResetFeature is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.StatResetNotEnabled)).ConfigureAwait(false);
            return;
        }

        var validState = this._npc is null
            ? this._player.PlayerState.CurrentState == PlayerState.EnteredWorld
            : this._player.PlayerState.CurrentState == PlayerState.NpcDialogOpened
              && ReferenceEquals(this._player.OpenedNpc, this._npc);
        if (!validState)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.CantResetStatsWithOpenedWindows)).ConfigureAwait(false);
            return;
        }

        if (this._player.Attributes is null || this._player.SelectedCharacter is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnteredTheGame)).ConfigureAwait(false);
            return;
        }

        var configuration = statResetFeature.Configuration;
        if (configuration is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.StatResetNotConfigured)).ConfigureAwait(false);
            return;
        }

        if (!this._player.IsAtSafezone())
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.CantResetStatsNotInSafezone)).ConfigureAwait(false);
            return;
        }

        var requiredLevel = ResetLevel.Limit(configuration.RequiredLevel, this._player.GameContext.Configuration.MaximumLevel);
        if (this._player.Level < requiredLevel)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.RequiredLevelForStatReset), requiredLevel).ConfigureAwait(false);
            return;
        }

        if (!await this.TryConsumeCostsAsync(configuration).ConfigureAwait(false))
        {
            return;
        }

        this.ResetAttributes();
        this._player.Inventory?.AsInventoryStorage?.RefreshEquippedPowerUps();

        if (this._npc is not null && ReferenceEquals(this._player.OpenedNpc, this._npc))
        {
            this._player.OpenedNpc = null;
            if (!configuration.LogOut
                && await this._player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false))
            {
                await this._player.InvokeViewPlugInAsync<INpcDialogClosedPlugIn>(p => p.DialogClosedAsync(this._npc.Definition)).ConfigureAwait(false);
            }
        }

        if (configuration.MoveHome)
        {
            await this.MoveHomeAsync().ConfigureAwait(false);
        }

        if (configuration.LogOut)
        {
            await this._logoutAction.LogoutAsync(this._player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        }
        else
        {
            await this.UpdateClientStatsAsync().ConfigureAwait(false);
        }
    }

    private void ResetAttributes()
    {
        var selectedCharacter = this._player.SelectedCharacter!;
        var investedPoints = 0;

        foreach (var statDef in selectedCharacter.CharacterClass!.StatAttributes.Where(s => s.IncreasableByPlayer))
        {
            if (statDef.Attribute is not { } attribute)
            {
                continue;
            }

            var currentValue = (int)this._player.Attributes![attribute];
            var baseValue = (int)statDef.BaseValue;
            investedPoints += Math.Max(0, currentValue - baseValue);
            this._player.Attributes[attribute] = baseValue;
        }

        investedPoints = Math.Max(0, investedPoints - Math.Max(0, selectedCharacter.UsedFruitPoints));
        selectedCharacter.UsedFruitPoints = 0;
        selectedCharacter.LevelUpPoints += investedPoints;
    }

    private async ValueTask<bool> TryConsumeCostsAsync(StatResetConfiguration configuration)
    {
        if (this._player.Money < configuration.RequiredMoney)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnoughMoneyForStatReset), configuration.RequiredMoney).ConfigureAwait(false);
            return false;
        }

        List<ItemCostPieces>? requiredItem = null;
        if (configuration.RequiredResetItem is { } requiredDefinition)
        {
            if (this._player.Inventory is null)
            {
                return false;
            }

            Func<Item, bool> isRequiredItem = item => item.Definition is { } definition
                                                      && definition.Group == requiredDefinition.Group
                                                      && definition.Number == requiredDefinition.Number;
            requiredItem = ItemCosts.PickFromBag(this._player, isRequiredItem, 1);
            if (requiredItem is null)
            {
                await ItemCosts.TellLockedAsync(this._player, isRequiredItem).ConfigureAwait(false);
                await this.ShowMessageAsync(nameof(PlayerMessage.NotEnoughItemsForStatReset), 1, requiredDefinition.Name).ConfigureAwait(false);
                return false;
            }
        }

        if (configuration.RequiredMoney > 0 && !this._player.TryRemoveMoney(configuration.RequiredMoney))
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnoughMoneyForStatReset), configuration.RequiredMoney).ConfigureAwait(false);
            return false;
        }

        if (requiredItem is not null)
        {
            await ItemCosts.TakeAsync(this._player, requiredItem).ConfigureAwait(false);
        }

        return true;
    }

    private async ValueTask MoveHomeAsync()
    {
        var homeMapDef = this._player.SelectedCharacter!.CharacterClass!.HomeMap;
        if (homeMapDef is { }
            && await this._player.GameContext.GetMapAsync((ushort)homeMapDef.Number).ConfigureAwait(false) is { SafeZoneSpawnGate: { } spawnGate })
        {
            await this._player.WarpToAsync(spawnGate).ConfigureAwait(false);
        }
    }

    private async ValueTask UpdateClientStatsAsync()
    {
        await this._player.InvokeViewPlugInAsync<IUpdateCharacterBaseStatsPlugIn>(p => p.UpdateCharacterBaseStatsAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(p => p.UpdateCharacterStatsAsync()).ConfigureAwait(false);
    }

    private async ValueTask ShowMessageAsync(string messageKey, params object?[] args)
    {
        var message = this._player.GetLocalizedMessage(messageKey, args);
        await this._player.ShowBlueMessageAsync(message).ConfigureAwait(false);
    }
}
