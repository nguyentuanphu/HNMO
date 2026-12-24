// <copyright file="CastleSiegeContext.Registration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;

/// <content>The registration of guilds, and their marks.</content>
public partial class CastleSiegeContext
{
    /// <summary>The number of the guardsman who registers the guilds.</summary>
    private const short RegistrationGuardsman = 214;

    private const byte SignOfLordGroup = 14;
    private const short SignOfLordNumber = 21;

    /// <summary>Gets the registered guilds.</summary>
    /// <returns>The guilds, in the order of their registration.</returns>
    public ValueTask<IReadOnlyList<CastleSiegeGuildRegistration>> GetRegistrationsAsync() => this._storage.LoadRegistrationsAsync();

    /// <summary>Registers the guild of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the order of the checks, and that nothing is answered without the guardsman.</remarks>
    public async ValueTask RegisterAsync(Player player)
    {
        if (player.OpenedNpc?.Definition.Number != RegistrationGuardsman)
        {
            return;
        }

        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var result = await this.FindRefusalAsync(player, member).ConfigureAwait(false);
        if (result == CastleSiegeRegistrationResult.Success)
        {
            await this.TakeTurnAsync(async () => result = await this._storage.ChangeRegistrationsAsync((storage, all) =>
            {
                if (all.Any(x => x.GuildId == member!.GuildId))
                {
                    return new ValueTask<CastleSiegeRegistrationResult>(CastleSiegeRegistrationResult.AlreadyRegistered);
                }

                var registration = storage.CreateNew<CastleSiegeGuildRegistration>();
                (registration.GuildId, registration.GuildName, registration.RegistrationOrder) = (member!.GuildId, member.GuildName, (all.Count == 0 ? 0 : all[^1].RegistrationOrder) + 1);
                return new(CastleSiegeRegistrationResult.Success);
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowRegistrationResultAsync(result, member?.GuildName ?? string.Empty));
    }

    /// <summary>Takes the registration of a guild back.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isGivingUp">Whether the guild gives up, as the client says.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: without giving up it fails; the marks are lost; and nothing is answered without the guardsman.</remarks>
    public async ValueTask UnregisterAsync(Player player, bool isGivingUp)
    {
        if (player.OpenedNpc?.Definition.Number != RegistrationGuardsman)
        {
            return;
        }

        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var result = member is not { IsAllianceMaster: true } || !isGivingUp ? CastleSiegeUnregistrationResult.Failed
            : this.State != CastleSiegeState.RegisterGuild ? CastleSiegeUnregistrationResult.WrongState
            : CastleSiegeUnregistrationResult.Success;
        if (result == CastleSiegeUnregistrationResult.Success)
        {
            await this.TakeTurnAsync(async () => result = await this._storage.ChangeRegistrationsAsync(async (storage, all) =>
            {
                if (all.FirstOrDefault(x => x.GuildId == member!.GuildId) is not { } registration)
                {
                    return CastleSiegeUnregistrationResult.NotRegistered;
                }

                await storage.DeleteAsync(registration).ConfigureAwait(false);
                return CastleSiegeUnregistrationResult.Success;
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowUnregistrationResultAsync(result, isGivingUp, member?.GuildName ?? string.Empty));
    }

    /// <summary>Shows a player whether its alliance is registered.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the place is the one in the order of the registration; without a guild it can't be found out.</remarks>
    public async ValueTask ShowRegistrationAsync(Player player)
    {
        var (result, name, marks, rank) = (CastleSiegeRegistrationStateResult.Unavailable, string.Empty, 0, 0);
        if (await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is { } member)
        {
            var all = (await this.GetRegistrationsAsync().ConfigureAwait(false)).ToList();
            var index = all.FindIndex(x => x.GuildId == member.AllianceMasterId);
            (result, name, marks, rank) = index < 0
                ? (CastleSiegeRegistrationStateResult.NotRegistered, member.GuildName, 0, 0)
                : (CastleSiegeRegistrationStateResult.Registered, all[index].GuildName, all[index].Marks, Math.Min(index + 1, byte.MaxValue));
        }

        player.Show<ICastleSiegeRegistrationStatePlugIn>(x => x.ShowRegistrationStateAsync(result, name, marks, false, (byte)rank));
    }

    /// <summary>Hands in a mark for the registered guild.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item in the bag.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: one piece counts as one mark, also of a stack; and all guilds of the alliance can help. If storing the mark fails, the piece is lost.</remarks>
    public ValueTask RegisterMarkAsync(Player player, byte slot) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var (result, name, marks) = (CastleSiegeMarkRegistrationResult.Failed, member?.GuildName ?? string.Empty, 0);
        if (member is not null && this.State == CastleSiegeState.RegisterMark)
        {
            await this.TakeTurnAsync(async () => result = await this._storage.ChangeRegistrationsAsync(async (_, all) =>
            {
                if (all.FirstOrDefault(x => x.GuildId == member.AllianceMasterId) is not { } registration)
                {
                    return CastleSiegeMarkRegistrationResult.GuildNotRegistered;
                }

                (name, marks) = (registration.GuildName, registration.Marks);
                if (player.Inventory?.GetItem(slot) is not { } item || !this.IsSignOfLord(item))
                {
                    return CastleSiegeMarkRegistrationResult.IncorrectItem;
                }

                if (!await TakePieceAsync(player, item).ConfigureAwait(false))
                {
                    return CastleSiegeMarkRegistrationResult.Failed;
                }

                marks = ++registration.Marks;
                return CastleSiegeMarkRegistrationResult.Success;
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        if (result == CastleSiegeMarkRegistrationResult.Success)
        {
            await player.SaveProgressAsync().ConfigureAwait(false);
        }

        player.Show<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(result, name, marks));
    });

    private static async ValueTask<bool> TakePieceAsync(Player player, Item item)
    {
        if (item.Durability > 1)
        {
            var isTaken = await player.TryUseUpAsync(item, 1).ConfigureAwait(false);
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
            return isTaken;
        }

        var slot = item.ItemSlot;
        if (!await player.TryUseUpAsync(item).ConfigureAwait(false))
        {
            return false;
        }

        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        return true;
    }

    private async ValueTask<CastleSiegeRegistrationResult> FindRefusalAsync(Player player, CastleSiegeMember? member)
    {
        if (member is null)
        {
            return player.GuildStatus is null ? CastleSiegeRegistrationResult.NoGuild : CastleSiegeRegistrationResult.InvalidGuild;
        }

        if (this.State != CastleSiegeState.RegisterGuild)
        {
            return CastleSiegeRegistrationResult.NotRegistrationPeriod;
        }

        if (member.AllianceMasterId == this.OwnerGuildId)
        {
            return CastleSiegeRegistrationResult.IsDefender;
        }

        if (!member.IsAllianceMaster)
        {
            return CastleSiegeRegistrationResult.InvalidGuild;
        }

        if (player.Attributes is not { } attributes || attributes[Stats.Level] + attributes[Stats.MasterLevel] < this.Configuration!.RegisterMinLevel)
        {
            return CastleSiegeRegistrationResult.LevelInsufficient;
        }

        var members = await ((IGameServerContext)player.GameContext).GuildServer.GetGuildListAsync(player.GuildStatus!.GuildId).ConfigureAwait(false);
        return members.Count < this.Configuration.RegisterMinMembers ? CastleSiegeRegistrationResult.NotEnoughMembers : CastleSiegeRegistrationResult.Success;
    }

    private bool IsSignOfLord(Item item)
        => item.Level == this.Configuration!.SignOfLordItemLevel
            && (this.Configuration.SignOfLordItemDefinition is { } sign ? item.Definition == sign : item.Definition is { Group: SignOfLordGroup, Number: SignOfLordNumber });
}
