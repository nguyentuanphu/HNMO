// <copyright file="CastleSiegeContext.Registration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <content>The registration of guilds, and their marks.</content>
public partial class CastleSiegeContext
{
    private const byte SignOfLordGroup = 14;
    private const short SignOfLordNumber = 21;

    /// <summary>Gets the registered guilds.</summary>
    /// <returns>The guilds, in the order of their registration.</returns>
    public ValueTask<IReadOnlyList<CastleSiegeGuildRegistration>> GetRegistrationsAsync() => this._storage.LoadRegistrationsAsync();

    /// <summary>Registers the guild of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask RegisterAsync(Player player)
    {
        if (!IsAtGuardsman(player))
        {
            player.ShowMessage(() => PlayerMessage.CastleSiegeTalkToGuardsman);
            player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowRegistrationResultAsync(CastleSiegeRegistrationResult.Failed, string.Empty));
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

                if (member!.GuildId == this.OwnerGuildId)
                {
                    return new(CastleSiegeRegistrationResult.IsDefender);
                }

                var registration = storage.CreateNew<CastleSiegeGuildRegistration>();
                (registration.GuildId, registration.GuildName, registration.RegistrationOrder) = (member.GuildId, member.GuildName, (all.Count == 0 ? 0 : all[^1].RegistrationOrder) + 1);
                return new(CastleSiegeRegistrationResult.Success);
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        // The name of the guild isn't told before its right is known.
        var name = result is CastleSiegeRegistrationResult.NotRegistrationPeriod or CastleSiegeRegistrationResult.InvalidGuild ? string.Empty : member?.GuildName ?? string.Empty;
        player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowRegistrationResultAsync(result, name));
    }

    /// <summary>Takes the registration of a guild back.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isGivingUp">What the client says about giving up.</param>
    /// <returns>The task.</returns>
    /// <remarks>The marks are lost, and the player is told so before deletion. What the client says about giving up is only sent back.</remarks>
    public async ValueTask UnregisterAsync(Player player, bool isGivingUp)
    {
        if (!IsAtGuardsman(player))
        {
            player.ShowMessage(() => PlayerMessage.CastleSiegeTalkToGuardsman);
            player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult.Failed, isGivingUp, string.Empty));
            return;
        }

        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var result = this.State != CastleSiegeState.RegisterGuild ? CastleSiegeUnregistrationResult.WrongState
            : member is not { IsAllianceMaster: true } ? CastleSiegeUnregistrationResult.Failed
            : CastleSiegeUnregistrationResult.Success;
        if (result == CastleSiegeUnregistrationResult.Success)
        {
            await this.TakeTurnAsync(async () => result = await this._storage.ChangeRegistrationsAsync(async (storage, all) =>
            {
                if (all.FirstOrDefault(x => x.GuildId == member!.GuildId) is not { } registration)
                {
                    return CastleSiegeUnregistrationResult.NotRegistered;
                }

                if (registration.Marks > 0)
                {
                    var lostMarks = registration.Marks;
                    player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.CastleSiegeUnregisterLosesMarks, lostMarks));
                }

                await storage.DeleteAsync(registration).ConfigureAwait(false);
                return CastleSiegeUnregistrationResult.Success;
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }

        var name = result is CastleSiegeUnregistrationResult.WrongState or CastleSiegeUnregistrationResult.Failed ? string.Empty : member?.GuildName ?? string.Empty;
        player.Show<ICastleSiegeRegistrationResultPlugIn>(x => x.ShowUnregistrationResultAsync(result, isGivingUp, name));
    }

    /// <summary>Shows a player whether its alliance is registered.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>It's the registration of the leading guild. The shown rank is its order number, so it doesn't move up when others give up.</remarks>
    public async ValueTask ShowRegistrationAsync(Player player)
    {
        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var registration = member is null ? null : (await this.GetRegistrationsAsync().ConfigureAwait(false)).FirstOrDefault(x => x.GuildId == member.AllianceMasterId);
        var result = registration is null ? CastleSiegeRegistrationStateResult.NotRegistered : CastleSiegeRegistrationStateResult.Registered;
        var (name, marks, rank) = registration is null ? (member?.GuildName ?? string.Empty, 0, 0) : (registration.GuildName, registration.Marks, Math.Clamp(registration.RegistrationOrder, 0, byte.MaxValue));
        player.Show<ICastleSiegeRegistrationStatePlugIn>(x => x.ShowRegistrationStateAsync(result, name, marks, false, (byte)rank));
    }

    /// <summary>Hands in a mark for the registered guild.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item in the bag.</param>
    /// <returns>The task.</returns>
    /// <remarks>Only the master of the registered guild can do it. The mark is stored first, so nobody loses a piece for nothing.</remarks>
    public ValueTask RegisterMarkAsync(Player player, byte slot) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (!IsAtGuardsmanOrCastleSenior(player))
        {
            player.ShowMessage(() => PlayerMessage.CastleSiegeTalkToGuardsman);
            player.Show<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult.Failed, string.Empty, 0));
            return;
        }

        var member = await CastleSiegeMember.FindAsync(player).ConfigureAwait(false);
        var (result, marks) = (CastleSiegeMarkRegistrationResult.Failed, 0);
        var isEmptySenior = IsEmptyCastleSeniorWindow(player);
        if (this.State == CastleSiegeState.RegisterMark && !IsBusyWithItems(player))
        {
            var item = player.Inventory?.GetItem(slot);
            await this.TakeTurnAsync(async () =>
            {
                result = await this.ChangeMarksAsync(member, x =>
                {
                    marks = x.Marks;
                    var safety = PlugIns.AccountSafety.AccountSafetyPlugIn.Find(player.GameContext);
                    if (item is null || !this.IsSignOfLord(item) || (safety is not null && safety.IsItemLocked(player, item)))
                    {
                        return CastleSiegeMarkRegistrationResult.IncorrectItem;
                    }

                    marks = ++x.Marks;
                    return CastleSiegeMarkRegistrationResult.Success;
                }).ConfigureAwait(false);
                if (result == CastleSiegeMarkRegistrationResult.Success && !await TakePieceAsync(player, item!).ConfigureAwait(false))
                {
                    result = await this.ChangeMarksAsync(member, x =>
                    {
                        marks = --x.Marks;
                        return CastleSiegeMarkRegistrationResult.Failed;
                    }).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

            if (result == CastleSiegeMarkRegistrationResult.Success && isEmptySenior && player.OpenedNpc is { } seniorNpc)
            {
                player.TryBackUp(seniorNpc);
            }
        }

        player.Show<ICastleSiegeMarkRegistrationResultPlugIn>(x => x.ShowMarkRegistrationResultAsync(result, member?.GuildName ?? string.Empty, marks));
    });

    private static bool IsAtGuardsman(Player player) => player.OpenedNpc?.Definition.NpcWindow == NpcWindow.CastleSiegeGuardsman;

    private static bool IsAtGuardsmanOrCastleSenior(Player player) => player.OpenedNpc?.Definition.NpcWindow is NpcWindow.CastleSiegeGuardsman or NpcWindow.CastleSeniorNPC;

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

    private ValueTask<CastleSiegeMarkRegistrationResult> ChangeMarksAsync(CastleSiegeMember? member, Func<CastleSiegeGuildRegistration, CastleSiegeMarkRegistrationResult> change)
        => this._storage.ChangeRegistrationsAsync((_, all) => new ValueTask<CastleSiegeMarkRegistrationResult>(
            member is { Position: GuildPosition.GuildMaster } && all.FirstOrDefault(x => x.GuildId == member.GuildId) is { } registration
                ? change(registration)
                : CastleSiegeMarkRegistrationResult.GuildNotRegistered));

    private async ValueTask<CastleSiegeRegistrationResult> FindRefusalAsync(Player player, CastleSiegeMember? member)
    {
        if (this.State != CastleSiegeState.RegisterGuild)
        {
            return CastleSiegeRegistrationResult.NotRegistrationPeriod;
        }

        if (player.GuildStatus is null)
        {
            return CastleSiegeRegistrationResult.NoGuild;
        }

        if (member is not { IsAllianceMaster: true })
        {
            return CastleSiegeRegistrationResult.InvalidGuild;
        }

        if (player.Attributes is not { } attributes || attributes[Stats.Level] + attributes[Stats.MasterLevel] < this.Configuration!.RegisterMinLevel)
        {
            return CastleSiegeRegistrationResult.LevelInsufficient;
        }

        var members = await ((IGameServerContext)player.GameContext).GuildServer.GetGuildListAsync(player.GuildStatus.GuildId).ConfigureAwait(false);
        return members.Count < this.Configuration.RegisterMinMembers ? CastleSiegeRegistrationResult.NotEnoughMembers : CastleSiegeRegistrationResult.Success;
    }

    private bool IsSignOfLord(Item item)
        => item.Level == this.Configuration!.SignOfLordItemLevel
            && (this.Configuration.SignOfLordItemDefinition is { } sign ? item.Definition == sign : item.Definition is { Group: SignOfLordGroup, Number: SignOfLordNumber });
}
