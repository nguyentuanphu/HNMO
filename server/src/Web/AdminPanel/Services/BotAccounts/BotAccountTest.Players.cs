// <copyright file="BotAccountTest.Players.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <content>
/// The parts in which players do something together, and the shop, the jewels and the quests.
/// </content>
public sealed partial class BotAccountTest
{
    private const uint StorePrice = 100_000;

    private IReadOnlyList<QuestDefinition> _quests = [];

    private string GuildName => this._players[0].Account!.CharacterName[..8];

    private static GuildMemberRole? ToRole(GuildPosition? position) => position switch
    {
        null => null,
        GuildPosition.GuildMaster => GuildMemberRole.GuildMaster,
        _ => GuildMemberRole.NormalMember,
    };

    private static GuildPosition? ToPosition(GuildMemberRole? role) => role switch
    {
        null => null,
        GuildMemberRole.GuildMaster => GuildPosition.GuildMaster,
        _ => GuildPosition.NormalMember,
    };

    private async Task<(string English, string Vietnamese)?> MakePartyAsync(CancellationToken cancellationToken)
    {
        var (first, second, third) = (this._players[0].Client!, this._players[1].Client!, this._players[2].Client!);
        await first.InviteToPartyAsync(second, this._players[1].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        await first.InviteToPartyAsync(third, this._players[2].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        await second.WaitForPartyAsync(3, cancellationToken).ConfigureAwait(false);

        await third.LeavePartyAsync(this._players[2].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        await first.WaitForPartyAsync(2, cancellationToken).ConfigureAwait(false);
        await second.LeavePartyAsync(this._players[1].Account!.CharacterName, cancellationToken).ConfigureAwait(false);

        // One alone is no party.
        await first.WaitForPartyAsync(0, cancellationToken).ConfigureAwait(false);
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> UseJewelAsync(CancellationToken cancellationToken)
    {
        var client = this._players[1].Client!;
        var (weapon, jewels) = (Find(client, 0, 0), CountJewels(client));
        await client.UseJewelAsync(Find(client, 14, 13), weapon, cancellationToken).ConfigureAwait(false);
        Require(Find(client, 0, 0).Level == weapon.Level + 1, "The item didn't get its level.", "Món đồ không lên cấp.");
        Require(CountJewels(client) == jewels - 1, "Not exactly one jewel was used.", "Không trừ đúng một viên ngọc.");
        return Nothing;

        static int CountJewels(BotAccountClient client) => client.GetItems().Where(i => i is { Group: 14, Number: 13 }).Sum(i => Math.Max((int)i.Durability, 1));
    }

    private async Task<(string English, string Vietnamese)?> UseStoreAsync(CancellationToken cancellationToken)
    {
        var (seller, sellerName) = (this._players[0].Client!, this._players[0].Account!.CharacterName);
        BotAccountClient[] buyers = [this._players[1].Client!, this._players[2].Client!];
        var money = seller.Money;
        var offers = await seller.OpenStoreAsync([(Find(seller, 14, 17), StorePrice), (Find(seller, 14, 18), 2 * StorePrice)], cancellationToken).ConfigureAwait(false);
        foreach (var buyer in buyers)
        {
            await buyer.LookIntoStoreAsync(sellerName, offers.Count, cancellationToken).ConfigureAwait(false);
        }

        // Both want the same item at the same moment. Only one may get it, and only that one pays.
        var before = buyers.Select(b => (b.Money, Items: b.GetItems().Count)).ToList();
        var results = await Task.WhenAll(buyers.Select(b => b.TryBuyAsync(sellerName, offers[0].Slot, cancellationToken))).ConfigureAwait(false);
        Require(results.Count(r => r) == 1, $"{results.Count(r => r)} of the two buyers got the item.", $"Có {results.Count(r => r)} trong hai người mua được món đồ.");
        for (var i = 0; i < buyers.Length; i++)
        {
            var (price, count) = results[i] ? (StorePrice, 1) : (0, 0);
            Require(
                buyers[i].Money == before[i].Money - price && buyers[i].GetItems().Count == before[i].Items + count,
                "A buyer doesn't have the right items or zen.",
                "Một người mua không có đúng đồ hoặc zen.");
        }

        // The other one takes the last item; then the store closes by itself.
        Require(
            await buyers[Array.IndexOf(results, false)].TryBuyAsync(sellerName, offers[1].Slot, cancellationToken).ConfigureAwait(false),
            "The server refused to sell the second item.",
            "Server không bán món thứ hai.");
        Require(
            seller.Money == money + (3 * StorePrice) && !seller.GetItems().Any(i => offers.Any(o => o.Slot == i.Slot)),
            "The seller doesn't have the right items or zen.",
            "Người bán không có đúng đồ hoặc zen.");
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> UseCashShopAsync(CancellationToken cancellationToken)
    {
        var client = this._players[2].Client!;
        var offer = this._configuration.CashShopConfiguration?.Packages
            .Where(p => p is { IsForSale: true, IsBundle: false, CoinType: CashShopCoinType.WCoinC })
            .SelectMany(p => p.Products.Select(product => (Package: p, Product: product)))
            .Where(o => o.Product is { Price: > 0 and <= BotAccountStore.StartCoins, ItemDefinition: { IsActive: true, Width: 1, Height: 1 } } && o.Product.Duration == TimeSpan.Zero)
            .OrderBy(o => o.Product.Price)
            .ThenBy(o => o.Package.PackageSequence)
            .Cast<(CashShopPackage Package, CashShopProduct Product)?>()
            .FirstOrDefault();
        if (offer is not { } found || !await client.TryOpenShopAsync(cancellationToken).ConfigureAwait(false))
        {
            return ("The cash shop is off or sells nothing for WCoinC, so there was nothing to test.", "Cửa hàng đang tắt hoặc không bán gì bằng WCoinC nên không có gì để thử.");
        }

        var (coins, items) = (client.Coins, client.GetItems());
        await client.BuyInShopAsync(found.Package.PackageSequence, found.Product.PriceSequence, cancellationToken).ConfigureAwait(false);
        Require(client.Coins == coins - found.Product.Price, "The cash shop didn't take the right price.", "Cửa hàng trừ coin không đúng giá.");
        var definition = found.Product.ItemDefinition!;
        Require(
            client.GetItems().Except(items).Any(i => i.Group == definition.Group && i.Number == definition.Number),
            "The bought item isn't in the bag.",
            "Món vừa mua không có trong túi.");
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> MakeGuildAsync(CancellationToken cancellationToken)
    {
        var (master, member) = (this._players[0].Client!, this._players[1].Client!);
        if (!await master.TryMakeGuildAsync(this.GuildName, cancellationToken).ConfigureAwait(false))
        {
            return ("The server didn't allow a new guild, for example because your settings ask for a higher level, so there was nothing to test.", "Server không cho lập hội, ví dụ do cài đặt đòi cấp cao hơn, nên không có gì để thử.");
        }

        await member.JoinGuildAsync(master, this._players[0].Account!.CharacterName, cancellationToken).ConfigureAwait(false);
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> LeaveGuildAsync(CancellationToken cancellationToken)
    {
        foreach (var player in this._players.Where(p => p.Client?.GuildRole is not null).OrderBy(p => p.Client!.GuildRole == GuildMemberRole.GuildMaster))
        {
            await player.Client!.LeaveGuildAsync(player.Account!.CharacterName, player.Account.Password, cancellationToken).ConfigureAwait(false);
        }

        Require(!await this._store.HasGuildAsync(this.GuildName).ConfigureAwait(false), "The guild is still saved after its master ended it.", "Hội vẫn còn trong dữ liệu sau khi chủ hội giải tán.");
        return Nothing;
    }

    private async Task<(string English, string Vietnamese)?> DoQuestsAsync(CancellationToken cancellationToken)
    {
        if (this._quests.Count == 0)
        {
            return ("This season doesn't have the first quests of a class, so there was nothing to test.", "Season này không có nhiệm vụ đầu của nhân vật nên không có gì để thử.");
        }

        var (client, before) = (this._players[^1].Client!, this._players[^1].Look());
        foreach (var quest in this._quests)
        {
            await client.DoQuestAsync(BotAccountStore.QuestGiver, (byte)quest.Number, cancellationToken).ConfigureAwait(false);
        }

        var rewards = this._quests.SelectMany(q => q.Rewards).ToList();
        var points = rewards.Where(r => r.RewardType == QuestRewardType.LevelUpPoints).Sum(r => r.Value);
        Require(client.Points == before.Points + points, "The points of the quests aren't right.", "Số điểm thưởng nhiệm vụ không đúng.");
        Require(
            rewards.All(r => r.RewardType != QuestRewardType.CharacterEvolutionFirstToSecond) || client.NewClass == this._quests[0].QualifiedCharacter!.NextGenerationClass!.Number,
            "The character didn't get its next class.",
            "Nhân vật không lên được lớp tiếp theo.");
        Require(before.Bag.All(i => client.GetItems().All(j => j != i)), "The quest items are still there.", "Đồ nhiệm vụ vẫn còn.");
        return Nothing;
    }
}
