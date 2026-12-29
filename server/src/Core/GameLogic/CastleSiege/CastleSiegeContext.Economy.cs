// <copyright file="CastleSiegeContext.Economy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Threading;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <content>The taxes, the treasury of the owner, and the hunting zone.</content>
public partial class CastleSiegeContext
{
    /// <summary>The number of the guard of the hunting zone.</summary>
    internal const short HuntZoneGuard = 220;

    private static readonly TimeSpan TributeInterval = TimeSpan.FromSeconds(30);

    private int HuntZonePrice => Math.Clamp(this._data?.TaxHunt ?? 0, 0, CastleSiegeRules.MaximumHuntZonePrice);

    /// <summary>Gets the taxes which a player has to pay.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The taxes; <c>null</c> if nobody owns the castle, or if the alliance of the player does.</returns>
    public async ValueTask<CastleSiegeTaxes?> GetTaxesAsync(Player player)
        => this._data is { } data && this.OwnerGuildId is not null && !await this.IsOfOwnerAsync(player).ConfigureAwait(false)
            ? new(data.TaxStore, data.TaxChaos, this.AddTribute)
            : null;

    /// <summary>Takes the price for the hunting zone from a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if the player doesn't have it.</returns>
    /// <remarks>It goes into the treasury like the taxes.</remarks>
    public async ValueTask<bool> TryPayHuntZoneAsync(Player player)
    {
        var price = await this.GetHuntZonePriceAsync(player).ConfigureAwait(false);
        if (!player.TryRemoveMoney(price))
        {
            return false;
        }

        this.AddTribute(price);
        return true;
    }

    /// <summary>Determines whether a guild owns the castle.</summary>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns><c>true</c> if it does.</returns>
    public async ValueTask<bool> IsOwnerAsync(uint guildId)
        => this.OwnerGuildId is { } owner
            && this._gameContext is IGameServerContext { GuildServer: { } guilds }
            && await guilds.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false) == owner;

    /// <summary>Shows a player the taxes. Only the master of the owner sees the treasury.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowTaxesAsync(Player player)
    {
        var (result, chaos, store, money) = (CastleSiegeRequestResult.Failed, (byte)0, (byte)0, 0L);
        if (this._data is { IsOccupied: true } data)
        {
            var isMaster = await this.IsOwnerMasterAsync(player).ConfigureAwait(false);
            (result, chaos, store) = (isMaster ? CastleSiegeRequestResult.Success : CastleSiegeRequestResult.NotAuthorized, data.TaxChaos, data.TaxStore);
            money = isMaster ? data.TributeMoney + Interlocked.Read(ref this._openTribute) : 0;
        }

        player.Show<ICastleSiegeTaxInfoPlugIn>(x => x.ShowTaxInfoAsync(result, chaos, store, money));
    }

    /// <summary>Tells a player the rates, with which its client calculates the prices.</summary>
    /// <param name="player">The player.</param>
    public void ShowTaxRates(Player player)
    {
        var (chaos, store) = (this._data?.TaxChaos ?? 0, this._data?.TaxStore ?? 0);
        player.Show<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxRateUpdateAsync(CastleSiegeTaxType.ChaosMachine, chaos));
        player.Show<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxRateUpdateAsync(CastleSiegeTaxType.Store, store));
    }

    /// <summary>Changes a tax.</summary>
    /// <param name="player">The player.</param>
    /// <param name="type">The kind of tax.</param>
    /// <param name="value">The rate, or the price for the hunting zone.</param>
    /// <returns>The task.</returns>
    /// <remarks>Everybody learns a new rate, but not the price.</remarks>
    public async ValueTask ChangeTaxAsync(Player player, CastleSiegeTaxType type, uint value)
    {
        var result = this.IsEventRunning ? CastleSiegeRequestResult.Failed
            : !await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeRequestResult.NotAuthorized
            : CastleSiegeRules.IsTaxValid(type, value) ? CastleSiegeRequestResult.Success
            : CastleSiegeRequestResult.Failed;
        if (result == CastleSiegeRequestResult.Success)
        {
            await this.ChangeDataAsync(data =>
            {
                switch (type)
                {
                    case CastleSiegeTaxType.ChaosMachine:
                        data.TaxChaos = (byte)value;
                        break;
                    case CastleSiegeTaxType.Store:
                        data.TaxStore = (byte)value;
                        break;
                    default:
                        data.TaxHunt = (int)value;
                        break;
                }
            }).ConfigureAwait(false);
        }

        player.Show<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxChangeResultAsync(result, type, value));
        if (result != CastleSiegeRequestResult.Success || type == CastleSiegeTaxType.HuntingZoneEntranceFee)
        {
            return;
        }

        foreach (var other in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            other.Show<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxRateUpdateAsync(type, (byte)value));
        }
    }

    /// <summary>Gives the guild master of the owner money of the treasury.</summary>
    /// <param name="player">The player.</param>
    /// <param name="amount">The amount.</param>
    /// <returns>The task.</returns>
    /// <remarks>If it can't be stored, both have what they had before. With a failure the amount 0 is shown.</remarks>
    public ValueTask WithdrawAsync(Player player, uint amount) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var result = CastleSiegeRequestResult.NotAuthorized;
        var isEmptySenior = IsEmptyCastleSeniorWindow(player);
        var isBusyWithMoney = !isEmptySenior && (player.BackupInventory is not null || player.HasOfferedItems);
        if (isBusyWithMoney)
        {
            result = CastleSiegeRequestResult.Failed;
        }
        else if (await this.IsOwnerMasterAsync(player).ConfigureAwait(false))
        {
            await this.TakeTurnAsync(async () => result = await this.TryWithdrawAsync(player, amount, allowEmptySenior: isEmptySenior).ConfigureAwait(false) ? CastleSiegeRequestResult.Success : CastleSiegeRequestResult.Failed).ConfigureAwait(false);
            if (result == CastleSiegeRequestResult.Success && isEmptySenior && player.OpenedNpc is { } seniorNpc)
            {
                player.TryBackUp(seniorNpc);
            }
        }

        player.Show<ICastleSiegeTributeWithdrawResultPlugIn>(x => x.ShowTributeWithdrawResultAsync(result, result == CastleSiegeRequestResult.Success ? amount : 0));
    });

    /// <summary>Opens the hunting zone for guests, or closes it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isPublic">Whether guests can enter.</param>
    /// <returns>The task.</returns>
    public async ValueTask OpenHuntZoneAsync(Player player, bool isPublic)
    {
        var result = this.IsEventRunning ? CastleSiegeRequestResult.Failed
            : await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeRequestResult.Success
            : CastleSiegeRequestResult.NotAuthorized;
        if (result == CastleSiegeRequestResult.Success)
        {
            await this.ChangeDataAsync(data => data.IsHuntZoneEnabled = isPublic).ConfigureAwait(false);
        }

        player.Show<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEntranceSettingResultAsync(result, isPublic));
    }

    /// <summary>Shows what the guard of the hunting zone says.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>The alliance of the owner enters for nothing, but the master still sees the price.</remarks>
    public async ValueTask ShowHuntZoneGuardAsync(Player player)
    {
        var access = this.OwnerGuildId is null ? CastleSiegeHuntZoneAccessType.Failed
            : await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeHuntZoneAccessType.OwnerGuildMaster
            : await this.IsOfOwnerAsync(player).ConfigureAwait(false) ? CastleSiegeHuntZoneAccessType.OwnerAllianceMember
            : CastleSiegeHuntZoneAccessType.Guest;
        var (isPublic, price) = (this._data?.IsHuntZoneEnabled is true, access is CastleSiegeHuntZoneAccessType.Guest or CastleSiegeHuntZoneAccessType.OwnerGuildMaster ? this.HuntZonePrice : 0);
        player.Show<ICastleSiegeHuntZoneGuardInfoPlugIn>(x => x.ShowHuntZoneGuardInfoAsync(access, isPublic, price, CastleSiegeRules.MaximumHuntZonePrice, CastleSiegeRules.HuntZonePriceStep));
    }

    /// <summary>Brings a player to the hunting zone.</summary>
    /// <param name="player">The player, who talks to its guard.</param>
    /// <returns>The task.</returns>
    public async ValueTask EnterHuntZoneAsync(Player player)
    {
        var result = await this.TryEnterHuntZoneAsync(player).ConfigureAwait(false);
        player.Show<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEnterResultAsync(result));
    }

    /// <summary>Determines whether a player belongs to the guild of the castle or to its alliance.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    internal async ValueTask<bool> IsOfOwnerAllianceAsync(Player player)
    {
        if (this.OwnerGuildId is not { } owner
            || this._gameContext is not IGameServerContext { GuildServer: { } guilds }
            || await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is not { } member)
        {
            return false;
        }

        return member.GuildId == owner
            || member.AllianceMasterId == owner
            || (await guilds.GetGuildIdAsync(owner).ConfigureAwait(false) is not 0 and var id
                && await guilds.GetPersistentAllianceMasterGuildIdAsync(id).ConfigureAwait(false) == member.AllianceMasterId);
    }

    private async ValueTask<bool> TryEnterHuntZoneAsync(Player player)
    {
        if (player.OpenedNpc?.Definition.Number != HuntZoneGuard
            || this.OwnerGuildId is null
            || !IsOn(player, this.Configuration?.CastleSiegeMapDefinition)
            || this.Configuration?.LandOfTrialsMapDefinition is not { } map
            || map.ExitGates.FirstOrDefault() is not { } gate
            || (this._data?.IsHuntZoneEnabled is not true && !await this.IsOfOwnerAsync(player).ConfigureAwait(false))
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return false;
        }

        if (player.GameContext.WarpRules.GetRefusal(player, map) is { } refusal)
        {
            player.ShowMessage(() => refusal);
            return false;
        }

        var price = await this.GetHuntZonePriceAsync(player).ConfigureAwait(false);
        if (!player.TryRemoveMoney(price))
        {
            player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.NotEnoughMoneyToEnter, map.Name));
            return false;
        }

        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            player.TryAddMoney(price);
            return false;
        }

        this.AddTribute(price);
        return true;
    }

    private async ValueTask<int> GetHuntZonePriceAsync(Player player)
        => this.OwnerGuildId is null || await this.IsOfOwnerAsync(player).ConfigureAwait(false) ? 0 : this.HuntZonePrice;

    private async ValueTask<bool> IsOfOwnerAsync(Player player)
        => this.OwnerGuildId is { } owner && (await CastleSiegeMember.FindAsync(player).ConfigureAwait(false))?.AllianceMasterId == owner;

    private async ValueTask<bool> IsOwnerMasterAsync(Player player)
        => player.IsGuildMaster && await this.IsOwnerAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);

    private async ValueTask<bool> IsOwnerOfficerAsync(Player player)
        => player.GuildStatus is { Position: GuildPosition.GuildMaster or GuildPosition.AssistantMaster } status && await this.IsOwnerAsync(status.GuildId).ConfigureAwait(false);

    /// <summary>Counts a tax. It's stored now and then.</summary>
    private void AddTribute(long amount) => Interlocked.Add(ref this._openTribute, amount);

    /// <remarks>Only the one who has the turn may call it.</remarks>
    private async ValueTask StoreTributeAsync()
    {
        this._nextTributeStore = this._gameContext.Clock.UtcNow + TributeInterval;
        var amount = Interlocked.Exchange(ref this._openTribute, 0);
        if (amount == 0)
        {
            return;
        }

        var isStored = false;
        try
        {
            isStored = await this.TryChangeTributeAsync(amount).ConfigureAwait(false);
        }
        finally
        {
            if (!isStored)
            {
                this.AddTribute(amount);
            }
        }
    }

    private async ValueTask<bool> TryWithdrawAsync(Player player, uint amount, bool allowEmptySenior = false)
    {
        if (player.SavesDisabled || (!allowEmptySenior && player.HasOfferedItems) || amount is 0 or > int.MaxValue)
        {
            return false;
        }

        await this.StoreTributeAsync().ConfigureAwait(false);
        using var tributeContext = this._gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(DataModel.Entities.CastleSiegeData), false, this._gameContext.Configuration);
        var data = (await tributeContext.GetAsync<DataModel.Entities.CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
        if (data is null || data.TributeMoney < amount)
        {
            return false;
        }

        if (!player.TryAddMoney((int)amount))
        {
            return false;
        }

        var priorTribute = data.TributeMoney;
        data.TributeMoney -= amount;
        bool? committed;
        try
        {
            committed = await player.LeaveIfUnknownAsync(await player.PersistenceContext.SavePairAtomicallyAsync(tributeContext).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (NotSupportedException)
        {
            committed = await tributeContext.SaveChangesAsync().ConfigureAwait(false)
                && await player.SaveProgressAsync().ConfigureAwait(false);
            if (committed is false)
            {
                data.TributeMoney = priorTribute;
                await tributeContext.SaveChangesAsync().ConfigureAwait(false);
            }
        }
        catch (Persistence.PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "Castle siege tribute withdrawal rejected by conflict; rolling back.");
            committed = false;
        }
#pragma warning disable CA1031 // Unknown commit state must disconnect without saving again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Castle siege tribute withdrawal encountered indeterminate save error; disconnecting player.");
            committed = await player.LeaveIfUnknownAsync(null).ConfigureAwait(false);
        }

        if (committed is not true)
        {
            if (committed is false)
            {
                data.TributeMoney = priorTribute;
                player.TryRemoveMoney((int)amount);
            }

            return false;
        }

        this._data = data;
        return true;
    }

    private async ValueTask ShowTaxRatesAsync()
    {
        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            this.ShowTaxRates(player);
        }
    }

    private async ValueTask<bool> TryChangeTributeAsync(long amount)
    {
        var isPossible = false;
        this._data = await this._storage.ChangeAsync((_, data) =>
        {
            isPossible = data.TributeMoney + amount >= 0;
            data.TributeMoney += isPossible ? amount : 0;
            return default;
        }).ConfigureAwait(false);
        return isPossible;
    }
}
