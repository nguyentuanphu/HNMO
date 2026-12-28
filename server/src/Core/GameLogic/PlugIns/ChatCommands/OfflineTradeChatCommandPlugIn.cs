// <copyright file="OfflineTradeChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Disconnects the client while keeping its open personal store alive as an <c>/offtrade</c> session.</summary>
[Guid("2D71F48B-E3A9-4920-B4E1-6A9C38F0D1B4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OfflineTradeChatCommandPlugIn_Name), Description = nameof(PlugInResources.OfflineTradeChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class OfflineTradeChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/offtrade";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Command).ConfigureAwait(false)
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Store).ConfigureAwait(false))
        {
            player.ShowMessage(() => PlayerMessage.OfflineTradeDeniedNotAllowed);
            return;
        }

        var plugIn = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<OfflineTradePlugIn>();
        var isPlugInActive = plugIn is not null;
        var config = plugIn?.Configuration;
        var loginName = player.Account?.LoginName ?? string.Empty;
        var manager = player.GameContext.OfflinePlayerManager;

        var shopStorage = player.ShopStorage;
        var usesNonZenCurrency = shopStorage?.Items.Any(item => ShopPrice.Of(item) is { IsMoney: false }) ?? false;
        var level = (int)(player.Attributes?[Stats.Level] ?? player.SelectedCharacter?.LevelUpPoints ?? 0);

        var decision = OfflineTradeEngine.EvaluateStart(
            config,
            isPlugInActive,
            player.SelectedCharacter is not null && player.CurrentMap is not null,
            player.IsAlive,
            player.CurrentMiniGame is not null,
            !string.IsNullOrEmpty(loginName) && manager.IsActive(loginName),
            shopStorage?.StoreOpen == true,
            shopStorage?.Items.Count ?? 0,
            player.IsInSafezone,
            (short)(player.CurrentMap?.Definition.Number ?? 0),
            level,
            usesNonZenCurrency,
            player.Money);

        if (!decision.Allowed)
        {
            if (decision.Reason == OfflineTradeDenialReason.NotEnoughZen)
            {
                var feeMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    player.GetText(() => PlayerMessage.OfflineTradeDeniedNotEnoughZen),
                    decision.FeeZen);
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(
                    x => x.ShowMessageAsync(feeMessage, MessageType.BlueNormal)).ConfigureAwait(false);
            }
            else
            {
                player.ShowMessage(() => GetDenialMessage(decision.Reason));
            }

            return;
        }

        if (decision.FeeZen > 0 && !player.TryRemoveMoney(decision.FeeZen))
        {
            var feeMessage = string.Format(
                CultureInfo.InvariantCulture,
                player.GetText(() => PlayerMessage.OfflineTradeDeniedNotEnoughZen),
                decision.FeeZen);
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(
                x => x.ShowMessageAsync(feeMessage, MessageType.BlueNormal)).ConfigureAwait(false);
            return;
        }

        player.RunInBackground(async () =>
        {
            await Task.Yield();
            var startedMessage = player.GetText(() => PlayerMessage.OfflineTradeStarted);
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(startedMessage, MessageType.BlueNormal)).ConfigureAwait(false);
            if (!await manager.StartOffTradeAsync(player, loginName, decision).ConfigureAwait(false))
            {
                if (decision.FeeZen > 0)
                {
                    player.TryAddMoney(decision.FeeZen);
                }

                player.ShowMessage(() => PlayerMessage.OfflineTradeFailed);
            }
        });
    }

    private static string GetDenialMessage(OfflineTradeDenialReason reason) => reason switch
    {
        OfflineTradeDenialReason.Disabled => PlayerMessage.OfflineTradeDeniedDisabled,
        OfflineTradeDenialReason.NoCharacterSelected => PlayerMessage.OfflineTradeDeniedNotAllowed,
        OfflineTradeDenialReason.NotAlive => PlayerMessage.OfflineTradeDeniedNotAllowed,
        OfflineTradeDenialReason.InMiniGame => PlayerMessage.OfflineTradeDeniedInMiniGame,
        OfflineTradeDenialReason.AlreadyOffline => PlayerMessage.OfflineLevelingAlreadyActive,
        OfflineTradeDenialReason.StoreNotOpen => PlayerMessage.OfflineTradeDeniedStoreNotOpen,
        OfflineTradeDenialReason.StoreEmpty => PlayerMessage.OfflineTradeDeniedStoreEmpty,
        OfflineTradeDenialReason.NotInSafeZone => PlayerMessage.OfflineTradeDeniedNotInSafeZone,
        OfflineTradeDenialReason.MapNotAllowed => PlayerMessage.OfflineTradeDeniedNotAllowed,
        OfflineTradeDenialReason.LevelTooLow => PlayerMessage.OfflineTradeDeniedLevelTooLow,
        OfflineTradeDenialReason.CoinCurrenciesNotAllowed => PlayerMessage.OfflineTradeDeniedCoinCurrenciesNotAllowed,
        OfflineTradeDenialReason.NotEnoughZen => PlayerMessage.OfflineTradeDeniedNotEnoughZen,
        _ => PlayerMessage.OfflineTradeFailed,
    };
}
