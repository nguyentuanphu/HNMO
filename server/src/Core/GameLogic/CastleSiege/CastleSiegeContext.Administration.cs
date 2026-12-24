// <copyright file="CastleSiegeContext.Administration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Persistence;

/// <content>What the administration can do.</content>
public partial class CastleSiegeContext
{
    /// <summary>Goes to a state with the next second.</summary>
    /// <param name="state">The state.</param>
    internal void ForceState(CastleSiegeState state) => this._shared.Force(state);

    /// <summary>Describes the siege and the castle.</summary>
    /// <returns>The description.</returns>
    internal async ValueTask<CastleSiegeAdministrationSnapshot> CreateSnapshotAsync()
    {
        var guilds = (this._gameContext as IGameServerContext)?.GuildServer;
        var registrations = await this.GetRegistrationsAsync().ConfigureAwait(false);
        var names = guilds is null || registrations.Count == 0 ? null : await guilds.GetPersistentGuildNamesAsync([.. registrations.Select(x => x.GuildId)]).ConfigureAwait(false);
        var ownerName = guilds is not null && this.OwnerGuildId is { } owner ? await guilds.GetPersistentGuildNameAsync(owner).ConfigureAwait(false) : null;
        var (data, period) = (this._data, this.Period);
        return new(
            period.State,
            ToUtc(period.Start),
            ToUtc(period.End),
            this.OwnerGuildId is not null,
            this.OwnerGuildId,
            ownerName,
            data?.TaxChaos ?? 0,
            data?.TaxStore ?? 0,
            data?.TaxHunt ?? 0,
            (data?.TributeMoney ?? 0) + Interlocked.Read(ref this._openTribute),
            [.. registrations.Select(x => new CastleSiegeRegistrationSnapshot(x.GuildId, names?.GetValueOrDefault(x.GuildId) ?? x.GuildName, x.Marks, x.RegistrationOrder, names?.ContainsKey(x.GuildId) is false))],
            [.. this.Configuration!.NpcDefinitions.Where(x => x.MonsterDefinition is not null).OrderBy(x => x.MonsterDefinition!.Number).ThenBy(x => x.InstanceId).Select(this.Describe)]);

        DateTime ToUtc(DateTime time) => CastleSiegePeriod.ToUtc(time, this.TimeZone);
    }

    /// <summary>Gives the castle to a guild.</summary>
    /// <param name="guildId">The guild.</param>
    /// <param name="guildName">Its name.</param>
    /// <returns>What was wrong.</returns>
    /// <remarks>If the guilds for the battle are already chosen, the new owner defends, and the former one doesn't take part.</remarks>
    internal async ValueTask<CastleSiegeAdministrationError> SetOwnerAsync(Guid guildId, string guildName)
    {
        var result = await this.ChangeIfAsync(
            () => this.IsEventRunning ? CastleSiegeAdministrationError.OwnerChangeDuringBattle : CastleSiegeAdministrationError.None,
            data => data is not { IsOccupied: true } || data.OwnerGuildId != guildId,
            async (storage, data) =>
            {
                CastleSiegeRules.SetOwner(data, guildId);
                if (this.State is CastleSiegeState.Notify or CastleSiegeState.Ready)
                {
                    await new CastleSiegeAttackerChoice(this._gameContext).ReplaceDefenderAsync(guildId, storage, data).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        if (result.HasChanged)
        {
            await this.ShowTaxRatesAsync().ConfigureAwait(false);
            foreach (var player in (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => IsOn(x, this.Configuration?.CastleSiegeMapDefinition)))
            {
                player.Show<ICastleSiegeOwnershipChangePlugIn>(x => x.ShowOwnershipChangeAsync(guildName));
            }
        }

        return result.Error;
    }

    /// <summary>Begins the week with its first state, without any guild.</summary>
    /// <returns>What was wrong.</returns>
    internal async ValueTask<CastleSiegeAdministrationError> ResetAsync()
    {
        var result = CastleSiegeAdministrationError.ResetDuringActiveSiege;
        await this.TakeTurnAsync(async () =>
        {
            if (this.State is CastleSiegeState.Ready or CastleSiegeState.Start or CastleSiegeState.End)
            {
                return;
            }

            await this.ForgetGuildsAsync().ConfigureAwait(false);
            this.ForceState(CastleSiegeState.Idle1);
            result = CastleSiegeAdministrationError.None;
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Changes the taxes.</summary>
    /// <param name="chaosTax">The tax at the chaos machine.</param>
    /// <param name="storeTax">The tax of merchants.</param>
    /// <param name="huntTax">The price for the hunting zone.</param>
    /// <returns>What was wrong.</returns>
    internal async ValueTask<CastleSiegeAdministrationError> SetTaxesAsync(byte chaosTax, byte storeTax, int huntTax)
    {
        var result = await this.ChangeIfAsync(
            () => this.IsEventRunning ? CastleSiegeAdministrationError.TaxChangeDuringBattle : CastleSiegeAdministrationError.None,
            _ => true,
            (_, data) =>
            {
                (data.TaxChaos, data.TaxStore, data.TaxHunt) = (chaosTax, storeTax, huntTax);
                return default;
            }).ConfigureAwait(false);
        if (result.HasChanged)
        {
            await this.ShowTaxRatesAsync().ConfigureAwait(false);
        }

        return result.Error;
    }

    /// <summary>Empties the treasury.</summary>
    /// <returns>What was wrong.</returns>
    internal async ValueTask<CastleSiegeAdministrationError> ClearTributeAsync() => (await this.ChangeIfAsync(
        () => this.IsEventRunning ? CastleSiegeAdministrationError.TributeClearDuringBattle : CastleSiegeAdministrationError.None,
        _ => true,
        (_, data) =>
        {
            data.TributeMoney = 0;
            return default;
        }).ConfigureAwait(false)).Error;

    /// <summary>Removes a registration.</summary>
    /// <param name="guildId">The guild.</param>
    /// <returns>What was wrong.</returns>
    internal async ValueTask<CastleSiegeAdministrationError> RemoveRegistrationAsync(Guid guildId)
    {
        var result = CastleSiegeAdministrationError.RegistrationChangeOutsideRegistration;
        await this.TakeTurnAsync(async () =>
        {
            if (this.State is not (CastleSiegeState.RegisterGuild or CastleSiegeState.RegisterMark))
            {
                return;
            }

            result = await this._storage.ChangeRegistrationsAsync(async (storage, all) =>
            {
                if (all.FirstOrDefault(x => x.GuildId == guildId) is not { } registration)
                {
                    return CastleSiegeAdministrationError.RegistrationMissing;
                }

                await storage.DeleteAsync(registration).ConfigureAwait(false);
                return CastleSiegeAdministrationError.None;
            }).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return result;
    }

    private CastleSiegeNpcAdministrationSnapshot Describe(CastleSiegeNpcDefinition definition)
    {
        var (number, instance) = (definition.MonsterDefinition!.Number, definition.InstanceId);
        var state = this.GetStructure(number, instance);
        var npc = this.LeadingBattle.Find(number, instance);
        var structure = npc as CastleSiegeStructure;
        var maximum = structure?.MaximumHealth ?? CastleSiegeRules.GetMaximumHealth(this.Configuration!, number, state?.LifeLevel ?? 0);
        var health = structure?.CurrentHealth ?? state?.CurrentHp ?? 0;
        return new(number, instance, state?.DefenseLevel ?? 0, state?.RegenLevel ?? 0, state?.LifeLevel ?? 0, health, maximum, npc is not null || health > 0, state is not null);
    }

    /// <summary>Changes the data, if nothing is wrong.</summary>
    private async ValueTask<(CastleSiegeAdministrationError Error, bool HasChanged)> ChangeIfAsync(Func<CastleSiegeAdministrationError> check, Func<CastleSiegeData?, bool> isNeeded, Func<IContext, CastleSiegeData, ValueTask> change)
    {
        var (error, hasChanged) = (CastleSiegeAdministrationError.None, false);
        await this.TakeTurnAsync(async () =>
        {
            error = check();
            hasChanged = error == CastleSiegeAdministrationError.None && isNeeded(this._data);
            if (hasChanged)
            {
                await this.StoreChangeAsync(change).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        return (error, hasChanged);
    }
}
