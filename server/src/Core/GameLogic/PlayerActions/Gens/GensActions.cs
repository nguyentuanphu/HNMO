// <copyright file="GensActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Gens;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Gens;
using HNMO.GameLogic.Views.Inventory;

/// <summary>What a player does at the NPCs of the gens. Without the gens in the game nothing happens.</summary>
public class GensActions
{
    /// <summary>Joins a gens.</summary>
    /// <param name="player">The player, who talks to the NPC of the gens. Nothing happens at any other one.</param>
    /// <param name="gens">The gens.</param>
    /// <returns>The task.</returns>
    public ValueTask JoinAsync(Player player, GensType gens) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var npc = GetGensOfNpc(player);
        if (npc == GensType.None || npc != gens || await GensRegister.JoinAsync(player, gens).ConfigureAwait(false) is not { } result)
        {
            return;
        }

        player.Show<IGensViewPlugIn>(x => x.ShowJoinResultAsync(result, gens));
        if (result == GensJoinResult.Success)
        {
            await GensRegister.ShowAsync(player).ConfigureAwait(false);
        }
    });

    /// <summary>Leaves the gens.</summary>
    /// <param name="player">The player, who talks to an NPC of the gens.</param>
    /// <returns>The task.</returns>
    public ValueTask LeaveAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var npc = GetGensOfNpc(player);
        if (npc == GensType.None)
        {
            return;
        }

        var gens = GensRegister.GetGens(player);
        var result = gens == GensType.None ? GensLeaveResult.NotJoined
            : gens != npc ? GensLeaveResult.DifferentGensNpc
            : player.IsGuildMaster ? GensLeaveResult.GuildMaster
            : GensLeaveResult.Success;
        if (result == GensLeaveResult.Success)
        {
            await GensRegister.LeaveAsync(player).ConfigureAwait(false);
        }

        player.Show<IGensViewPlugIn>(x => x.ShowLeaveResultAsync(result));
        if (result == GensLeaveResult.Success)
        {
            await GensRegister.ShowAsync(player).ConfigureAwait(false);
        }
    });

    /// <summary>Shows a player its values.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask ShowInfoAsync(Player player)
    {
        if (GensRegister.GetSettings(player.GameContext) is not null)
        {
            player.Show<IGensViewPlugIn>(x => x.ShowGensInfoAsync());
        }

        return default;
    }

    /// <summary>Gives a player the reward of this month.</summary>
    /// <param name="player">The player, who talks to the NPC of the gens for which it asks. Nothing happens at any other one.</param>
    /// <param name="gens">The gens for which it asks.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestRewardAsync(Player player, GensType gens) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var npc = GetGensOfNpc(player);
        if (npc == GensType.None || npc != gens || GensRegister.GetSettings(player.GameContext) is not { } settings)
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        GensRewardResult result;
        IReadOnlyList<Item> items = [];
        if (player.GensMember is not { Gens: not GensType.None } member)
        {
            result = GensRewardResult.NotJoined;
        }
        else if (member.Gens != gens)
        {
            result = GensRewardResult.DifferentGensNpc;
        }
        else if (now.Day < settings.RewardStartDay || now.Day > settings.RewardEndDay)
        {
            result = GensRewardResult.OutsideRewardPeriod;
        }
        else if (member.RewardClaimedAt is { } last && (last.Year, last.Month) == (now.Year, now.Month))
        {
            result = GensRewardResult.AlreadyClaimed;
        }
        else if (settings.Rewards.FirstOrDefault(x => x.Rank == member.Rank) is not { } reward || GetItems(player, reward) is not { Count: > 0 } found)
        {
            result = GensRewardResult.NotEligible;
        }
        else if (player.Inventory is not Storage inventory || !inventory.HasSpaceFor(found))
        {
            result = GensRewardResult.InventoryFull;
        }
        else
        {
            (result, items) = (GensRewardResult.Success, found);
        }

        if (result == GensRewardResult.Success && player.HasOfferedItems)
        {
            player.ShowMessage(() => player.GetText("Close trade or crafting before claiming your Gens reward.", "Hãy đóng giao dịch hoặc ghép đồ trước khi nhận thưởng Gens."));
            return;
        }

        if (result == GensRewardResult.Success)
        {
            // The claim and the items come into the same save. Roll back if adding any item fails.
            var previousClaimedAt = player.GensMember!.RewardClaimedAt;
            player.GensMember.RewardClaimedAt = now;
            if (!await GiveAsync(player, items).ConfigureAwait(false))
            {
                player.GensMember.RewardClaimedAt = previousClaimedAt;
                result = GensRewardResult.InventoryFull;
            }
            else
            {
                await player.SaveProgressAsync().ConfigureAwait(false);
            }
        }

        player.Show<IGensViewPlugIn>(x => x.ShowRewardResultAsync(result));
    });

    private static GensType GetGensOfNpc(Player player)
        => player.OpenedNpc is { } npc && GensRegister.GetSettings(player.GameContext) is { } settings ? settings.GetGensOfNpc(npc.Definition.Number) : GensType.None;

    private static IReadOnlyList<Item> GetItems(Player player, GensRankReward reward)
        => player.GameContext.Configuration.Items.FirstOrDefault(x => x.Group == reward.ItemGroup && x.Number == reward.ItemNumber) is { IsActive: true } kind
            ? [.. Enumerable.Repeat(new TemporaryItem { Definition = kind, Durability = kind.Durability }, Math.Max(0, reward.Count))]
            : [];

    /// <summary>Gives the items, rolling back all inserted items if any insertion fails.</summary>
    private static async ValueTask<bool> GiveAsync(Player player, IEnumerable<Item> items)
    {
        var added = new List<Item>();
        foreach (var values in items)
        {
            var item = player.CreateStoredItem(values);
            if (!await player.Inventory!.AddItemAsync(item).ConfigureAwait(false))
            {
                foreach (var rollbackItem in added)
                {
                    await player.Inventory.RemoveItemAsync(rollbackItem).ConfigureAwait(false);
                }

                return false;
            }

            added.Add(item);
        }

        foreach (var item in added)
        {
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
            ItemExpirySender.QueueItemExpiry(player, item);
        }

        return true;
    }
}
