// <copyright file="CastleSiegeContext.Economy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Threading;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;

/// <content>The taxes, the treasury of the owner, and the hunting zone.</content>
public partial class CastleSiegeContext
{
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
    /// <remarks>Unconfirmed: it goes into the treasury like the taxes.</remarks>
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

    /// <summary>Shows the taxes and the treasury to the owner.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the assistant of the guild master may see them too, and others see nothing but the refusal.</remarks>
    public async ValueTask ShowTaxesAsync(Player player)
    {
        if (this._data is { } data && await this.IsOwnerOfficerAsync(player).ConfigureAwait(false))
        {
            var money = data.TributeMoney + Interlocked.Read(ref this._openTribute);
            player.Show<ICastleSiegeTaxInfoPlugIn>(x => x.ShowTaxInfoAsync(CastleSiegeRequestResult.Success, data.TaxChaos, data.TaxStore, money));
        }
        else
        {
            player.Show<ICastleSiegeTaxInfoPlugIn>(x => x.ShowTaxInfoAsync(CastleSiegeRequestResult.NotAuthorized, 0, 0, 0));
        }
    }

    /// <summary>Changes a tax.</summary>
    /// <param name="player">The player.</param>
    /// <param name="type">The kind of tax.</param>
    /// <param name="value">The rate, or the price for the hunting zone.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: only the guild master of the owner may do it; everybody who has to pay learns the new rate, but not the price.</remarks>
    public async ValueTask ChangeTaxAsync(Player player, CastleSiegeTaxType type, uint value)
    {
        var result = !await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeRequestResult.NotAuthorized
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
            if (!await this.IsOfOwnerAsync(other).ConfigureAwait(false))
            {
                other.Show<ICastleSiegeTaxChangeResultPlugIn>(x => x.ShowTaxRateUpdateAsync(type, (byte)value));
            }
        }
    }

    /// <summary>Gives the guild master of the owner money of the treasury.</summary>
    /// <param name="player">The player.</param>
    /// <param name="amount">The amount.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: what was taken today is only known until the program ends, because the data have no place for it; and with a failure
    /// the amount 0 is shown.
    /// </remarks>
    public ValueTask WithdrawAsync(Player player, uint amount) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var result = CastleSiegeRequestResult.NotAuthorized;
        if (await this.IsOwnerMasterAsync(player).ConfigureAwait(false))
        {
            result = CastleSiegeRequestResult.Failed;
            await this.TakeTurnAsync(async () =>
            {
                await this.StoreTributeAsync().ConfigureAwait(false);
                if (amount == 0 || amount > this.GetRemainingWithdrawal() || !await this.TryChangeTributeAsync(-amount).ConfigureAwait(false))
                {
                    return;
                }

                if (player.TryAddMoney((int)amount))
                {
                    this._shared.Withdrawn = (this._gameContext.Clock.UtcNow.Date, CastleSiegeRules.MaximumDailyWithdrawal - this.GetRemainingWithdrawal() + amount);
                    result = CastleSiegeRequestResult.Success;
                }
                else
                {
                    await this.TryChangeTributeAsync(amount).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }

        if (result == CastleSiegeRequestResult.Success)
        {
            await player.SaveProgressAsync().ConfigureAwait(false);
        }

        player.Show<ICastleSiegeTributeWithdrawResultPlugIn>(x => x.ShowTributeWithdrawResultAsync(result, result == CastleSiegeRequestResult.Success ? amount : 0));
    });

    /// <summary>Gets what can still be taken out of the treasury today. The day begins at midnight UTC.</summary>
    /// <returns>The amount.</returns>
    public long GetRemainingWithdrawal()
        => CastleSiegeRules.MaximumDailyWithdrawal - (this._shared.Withdrawn.Day == this._gameContext.Clock.UtcNow.Date ? this._shared.Withdrawn.Amount : 0);

    /// <summary>Opens the hunting zone for guests, or closes it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isPublic">Whether guests can enter.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: only the guild master of the owner may do it.</remarks>
    public async ValueTask OpenHuntZoneAsync(Player player, bool isPublic)
    {
        var result = await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeRequestResult.Success : CastleSiegeRequestResult.NotAuthorized;
        if (result == CastleSiegeRequestResult.Success)
        {
            await this.ChangeDataAsync(data => data.IsHuntZoneEnabled = isPublic).ConfigureAwait(false);
        }

        player.Show<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEntranceSettingResultAsync(result, isPublic));
    }

    /// <summary>Shows what the guard of the hunting zone says.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Missing: the number of the guard, so nobody calls it yet.</remarks>
    public async ValueTask ShowHuntZoneGuardAsync(Player player)
    {
        var access = await this.IsOwnerMasterAsync(player).ConfigureAwait(false) ? CastleSiegeHuntZoneAccessType.OwnerGuildMaster
            : await this.IsOfOwnerAsync(player).ConfigureAwait(false) ? CastleSiegeHuntZoneAccessType.OwnerAllianceMember
            : CastleSiegeHuntZoneAccessType.Guest;
        var (isPublic, price) = (this._data?.IsHuntZoneEnabled is true, this._data?.TaxHunt ?? 0);
        player.Show<ICastleSiegeHuntZoneGuardInfoPlugIn>(x => x.ShowHuntZoneGuardInfoAsync(access, isPublic, price, CastleSiegeRules.MaximumHuntZonePrice, CastleSiegeRules.HuntZonePriceStep));
    }

    /// <summary>Brings a player to the hunting zone.</summary>
    /// <param name="player">The player, who talks to its guard.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: the player arrives at the spawn gate of the map, or else at any gate of it. Missing: the number of the guard, so any
    /// NPC on the map of the castle will do.
    /// </remarks>
    public async ValueTask EnterHuntZoneAsync(Player player)
    {
        var result = await this.TryEnterHuntZoneAsync(player).ConfigureAwait(false);
        player.Show<ICastleSiegeHuntZoneResultPlugIn>(x => x.ShowEnterResultAsync(result));
    }

    private async ValueTask<bool> TryEnterHuntZoneAsync(Player player)
    {
        if (player.OpenedNpc is null
            || !IsOn(player, this.Configuration?.CastleSiegeMapDefinition)
            || this.Configuration?.LandOfTrialsMapDefinition is not { } map
            || (map.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? map.ExitGates.FirstOrDefault()) is not { } gate
            || (this._data?.IsHuntZoneEnabled is not true && !await this.IsOfOwnerAsync(player).ConfigureAwait(false))
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return false;
        }

        if (player.GameContext.WarpRules.GetRefusal(player, map) is { } refusal)
        {
            player.ShowMessage(refusal);
            return false;
        }

        var price = await this.GetHuntZonePriceAsync(player).ConfigureAwait(false);
        if (!player.TryRemoveMoney(price))
        {
            player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.NotEnoughMoneyToEnter, map.Name));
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
        => this.OwnerGuildId is null || await this.IsOfOwnerAsync(player).ConfigureAwait(false) ? 0 : Math.Clamp(this._data!.TaxHunt, 0, CastleSiegeRules.MaximumHuntZonePrice);

    private async ValueTask<bool> IsOfOwnerAsync(Player player)
        => this.OwnerGuildId is { } owner && (await CastleSiegeMember.FindAsync(player).ConfigureAwait(false))?.AllianceMasterId == owner;

    private async ValueTask<bool> IsOwnerMasterAsync(Player player)
        => player.IsGuildMaster && await this.IsOwnerAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);

    private async ValueTask<bool> IsOwnerOfficerAsync(Player player)
        => player.GuildStatus is { Position: GuildPosition.GuildMaster or GuildPosition.AssistantMaster } status && await this.IsOwnerAsync(status.GuildId).ConfigureAwait(false);

    /// <summary>Counts a tax. It's stored with the next second.</summary>
    private void AddTribute(long amount) => Interlocked.Add(ref this._openTribute, amount);

    /// <remarks>Only the one who has the turn may call it.</remarks>
    private async ValueTask StoreTributeAsync()
    {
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
