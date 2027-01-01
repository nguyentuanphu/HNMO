// <copyright file="ResetCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// Action to reset a character.
/// </summary>
public class ResetCharacterAction
{
    private readonly Player _player;
    private readonly NonPlayerCharacter? _npc;
    private readonly LogoutAction _logoutAction = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ResetCharacterAction"/> class.
    /// </summary>
    /// <param name="player">Player to reset.</param>
    /// <param name="npc">NPC which the player talks to to initiate the reset action.</param>
    public ResetCharacterAction(Player player, NonPlayerCharacter? npc = null)
    {
        this._player = player;
        this._npc = npc;
    }

    /// <summary>
    /// Reset specific character.
    /// </summary>
    public async ValueTask ResetCharacterAsync()
    {
        if (HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn.Get(this._player.GameContext) is { } options)
        {
            // HNMO's reset options are on: their tiers, VIP advantages and daily limits count.
            var beforeResets = this._player.Attributes?[Stats.Resets] ?? 0;
            await options.ResetAsync(this._player, this._npc).ConfigureAwait(false);
            if ((this._player.Attributes?[Stats.Resets] ?? 0) > beforeResets)
            {
                HNMO.GameLogic.Engagement.EngagementPlugIn.Get(this._player.GameContext)?.RecordReset(this._player);
            }

            return;
        }

        var resetFeature = this._player.GameContext.FeaturePlugIns.GetPlugIn<ResetFeaturePlugIn>();
        if (resetFeature is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.ResetNotEnabled)).ConfigureAwait(false);
            return;
        }

        if (this._player.PlayerState.CurrentState != PlayerState.EnteredWorld && this._npc is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.CantResetWithOpenedWindows)).ConfigureAwait(false);
            return;
        }

        if (this._player.Attributes is null || this._player.SelectedCharacter is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnteredTheGame)).ConfigureAwait(false);
            return;
        }

        var configuration = resetFeature.Configuration;
        if (configuration is null)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.ResetNotConfigured)).ConfigureAwait(false);
            return;
        }

        var resetProgression = ResetProgressionCalculator.Calculate(
            this.GetResetCount(),
            (int)this._player.Attributes[Stats.PointsPerReset],
            configuration,
            this._player.GameContext.Configuration.MaximumInventoryMoney);

        var requiredLevel = ResetLevel.Limit(configuration.RequiredLevel, this._player.GameContext.Configuration.MaximumLevel);
        if (this._player.Level < requiredLevel)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.RequiredLevelForReset), requiredLevel).ConfigureAwait(false);
            return;
        }

        if (configuration.ResetLimit > 0 && resetProgression.NextResetCount > configuration.ResetLimit)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.MaximumResetsReached), configuration.ResetLimit).ConfigureAwait(false);
            return;
        }

        if (!await this.TryConsumeResetCostsAsync(configuration, resetProgression).ConfigureAwait(false))
        {
            return;
        }

        this._player.Attributes[Stats.Resets] = resetProgression.NextResetCount;
        this._player.Attributes[Stats.Level] = configuration.LevelAfterReset;
        this._player.SelectedCharacter.Experience = ResetApplier.ExperienceOfLevel(this._player.GameContext.ExperienceTable, configuration.LevelAfterReset);
        this.UpdateStats(configuration, resetProgression);
        this._player.Inventory?.AsInventoryStorage?.RefreshEquippedPowerUps();
        HNMO.GameLogic.Engagement.EngagementPlugIn.Get(this._player.GameContext)?.RecordReset(this._player);
        var homeGate = configuration.MoveHome ? await this.GetHomeGateAsync().ConfigureAwait(false) : null;
        if (configuration.LogOut)
        {
            if (homeGate is { } gate)
            {
                this.SavePositionAt(gate.Gate, gate.Map);
            }

            await this._logoutAction.LogoutAsync(this._player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        }
        else
        {
            await this.UpdateClientStatsAsync(configuration).ConfigureAwait(false);
            if (homeGate is { } gate)
            {
                await this._player.WarpToAsync(gate.Gate).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask ShowMessageAsync(string messageKey, params object?[] args)
    {
        var message = this._player.GetLocalizedMessage(messageKey, args);

        if (this._npc is null)
        {
            await this._player.ShowBlueMessageAsync(message).ConfigureAwait(false);
            return;
        }

        await this._player.InvokeViewPlugInAsync<IShowMessageOfObjectPlugIn>(p => p.ShowMessageOfObjectAsync(message, this._npc)).ConfigureAwait(false);
    }

    private int GetResetCount()
    {
        return (int)this._player.Attributes![Stats.Resets];
    }

    private async ValueTask<bool> TryConsumeResetCostsAsync(ResetConfiguration configuration, ResetProgression resetProgression)
    {
        var requiredItems = await this.GetRequiredItemsToConsumeAsync(configuration, resetProgression.RequiredItemAmount).ConfigureAwait(false);
        if (requiredItems is null)
        {
            return false;
        }

        if (this._player.Money < resetProgression.RequiredZen)
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnoughMoneyForReset), resetProgression.RequiredZen).ConfigureAwait(false);
            return false;
        }

        if (resetProgression.RequiredZen > 0 && !this._player.TryRemoveMoney(resetProgression.RequiredZen))
        {
            await this.ShowMessageAsync(nameof(PlayerMessage.NotEnoughMoneyForReset), resetProgression.RequiredZen).ConfigureAwait(false);
            return false;
        }

        await ItemCosts.TakeAsync(this._player, requiredItems).ConfigureAwait(false);

        return true;
    }

    private async ValueTask<IList<ItemCostPieces>?> GetRequiredItemsToConsumeAsync(ResetConfiguration configuration, int requiredItemAmount)
    {
        if (requiredItemAmount <= 0 || configuration.RequiredResetItem is null)
        {
            return [];
        }

        if (this._player.Inventory is null)
        {
            return null;
        }

        var requiredDefinition = configuration.RequiredResetItem;
        Func<Item, bool> isRequiredItem = item => item.Definition is { } definition
                                                  && definition.Group == requiredDefinition.Group
                                                  && definition.Number == requiredDefinition.Number;
        var requiredItems = ItemCosts.PickFromBag(this._player, isRequiredItem, requiredItemAmount);
        if (requiredItems is null)
        {
            await ItemCosts.TellLockedAsync(this._player, isRequiredItem).ConfigureAwait(false);
            await this.ShowMessageAsync(
                nameof(PlayerMessage.NotEnoughItemsForReset),
                requiredItemAmount,
                configuration.RequiredResetItem.Name).ConfigureAwait(false);
            return null;
        }

        return requiredItems;
    }

    private void UpdateStats(ResetConfiguration configuration, ResetProgression resetProgression)
    {
        if (configuration.ResetStats)
        {
            this._player.SelectedCharacter!.CharacterClass!.StatAttributes
                .Where(s => s.IncreasableByPlayer)
                .ForEach(s => this._player.Attributes![s.Attribute] = s.BaseValue);
            this._player.SelectedCharacter.UsedFruitPoints = 0;
        }

        if (configuration.ReplacePointsPerReset)
        {
            this._player.SelectedCharacter!.LevelUpPoints = resetProgression.TotalPointsAfterReset;
        }
        else
        {
            this._player.SelectedCharacter!.LevelUpPoints += resetProgression.PointsForReset;
        }
    }

    private async ValueTask<(ExitGate Gate, GameMap Map)?> GetHomeGateAsync()
    {
        var homeMapDef = this._player.SelectedCharacter!.CharacterClass!.HomeMap;
        if (homeMapDef is { }
            && await this._player.GameContext.GetMapAsync((ushort)homeMapDef.Number).ConfigureAwait(false) is { SafeZoneSpawnGate: { } spawnGate } homeMap)
        {
            return (spawnGate, homeMap);
        }

        return null;
    }

    private void SavePositionAt(ExitGate gate, GameMap map)
    {
        var point = gate.GetRandomWalkablePoint(map.Terrain);
        this._player.SelectedCharacter!.PositionX = point.X;
        this._player.SelectedCharacter.PositionY = point.Y;
        this._player.SelectedCharacter.CurrentMap = gate.Map;
        this._player.Rotation = gate.Direction;
    }

    private async ValueTask UpdateClientStatsAsync(ResetConfiguration configuration)
    {
        if (configuration.ResetStats)
        {
            await this._player.InvokeViewPlugInAsync<IUpdateCharacterBaseStatsPlugIn>(p => p.UpdateCharacterBaseStatsAsync()).ConfigureAwait(false);
        }

        await this._player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(p => p.UpdateLevelAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(p => p.UpdateCharacterStatsAsync()).ConfigureAwait(false);
    }
}
