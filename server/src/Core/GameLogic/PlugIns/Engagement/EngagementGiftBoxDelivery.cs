// <copyright file="EngagementGiftBoxDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

using HNMO.DataModel.Configuration;

/// <summary>Splits rewards and delivers bound, no-expiry gift-box letters via <see cref="IHnmoStateStore"/>.</summary>
public static class EngagementGiftBoxDelivery
{
    private const string GiftBoxSectionKey = "giftBox";

    /// <summary>Splits a reward across active guild members: coins and Zen divide evenly with remainders to earliest members, and items go to the first member.</summary>
    /// <param name="reward">The guild reward bundle.</param>
    /// <param name="activeMembers">Active guild members ordered by earliest activity first.</param>
    /// <returns>Per-member reward allocations in order.</returns>
    public static IReadOnlyList<EngagementSplitAllocation> SplitGuildReward(
        EngagementRewardConfig reward,
        IReadOnlyList<EngagementGuildMemberRecord> activeMembers)
    {
        ArgumentNullException.ThrowIfNull(reward);
        if (activeMembers is null || activeMembers.Count == 0)
        {
            return [];
        }

        var count = activeMembers.Count;
        var baseZen = reward.Zen / count;
        var zenRemainder = reward.Zen % count;
        var baseCoins = reward.Coins / count;
        var coinRemainder = reward.Coins % count;
        var totalPieces = reward.Items.Where(i => i is not null && i.Count > 0).Sum(i => i.Count);

        var allocations = new List<EngagementSplitAllocation>(count);
        for (var i = 0; i < count; i++)
        {
            var member = activeMembers[i];
            var zenShare = baseZen + (i < zenRemainder ? 1 : 0);
            var coinShare = baseCoins + (i < coinRemainder ? 1 : 0);
            var itemShare = i == 0 ? totalPieces : 0;
            allocations.Add(new EngagementSplitAllocation(member.AccountHash, member.DeliveryAccountKey, zenShare, coinShare, reward.CoinType, itemShare));
        }

        return allocations;
    }

    /// <summary>Delivers a bound, no-expiry gift-box letter idempotently keyed by <paramref name="reference"/>.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="fileName">The state file key.</param>
    /// <param name="accountKey">Internal recipient account login key.</param>
    /// <param name="reference">Unique idempotent delivery reference.</param>
    /// <param name="title">Letter title.</param>
    /// <param name="message">Letter body text.</param>
    /// <param name="zen">Zen reward amount.</param>
    /// <param name="coins">Coin reward amount.</param>
    /// <param name="coinType">Coin currency type.</param>
    /// <param name="pieces">Item piece count.</param>
    /// <param name="sentAtUtc">UTC timestamp when sent.</param>
    /// <returns><c>true</c> if newly inserted or already present with the same reference.</returns>
    public static bool DeliverNoExpiryBoundLetter(
        IHnmoStateStore stateStore,
        string? fileName,
        string accountKey,
        string reference,
        string title,
        string message,
        int zen,
        int coins,
        CashShopCoinType coinType,
        int pieces,
        DateTime sentAtUtc)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        if (string.IsNullOrWhiteSpace(accountKey) || string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        stateStore.Update<GiftBoxStoreEnvelope>(fileName, GiftBoxSectionKey, current =>
        {
            var next = current ?? new();
            if (next.Letters.Any(l => string.Equals(l.Reference, reference, StringComparison.OrdinalIgnoreCase)))
            {
                return next;
            }

            next.Letters.Add(new GiftBoxNoticePlugIn.GiftBoxLetterRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                AccountKey = accountKey,
                Title = title,
                Message = message,
                SentAtUtc = DateTime.SpecifyKind(sentAtUtc, DateTimeKind.Utc),
                ExpiresAtUtc = null,
                Bound = true,
                Reference = reference,
                Collected = false,
                Pieces = Math.Max(0, pieces),
                Coins = Math.Max(0, coins),
                Zen = Math.Max(0, zen),
                CoinType = HnmoRewardHelper.ToCoinTypeName(coinType),
            });
            return next;
        });

        return true;
    }

    /// <summary>Reads all stored gift-box letters for verification or UI display.</summary>
    /// <param name="stateStore">The state store.</param>
    /// <param name="fileName">The state file key.</param>
    /// <returns>The stored letters.</returns>
    public static IReadOnlyList<GiftBoxNoticePlugIn.GiftBoxLetterRecord> ReadLetters(IHnmoStateStore stateStore, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        var state = stateStore.Read<GiftBoxStoreEnvelope>(fileName, GiftBoxSectionKey);
        return state?.Letters ?? [];
    }

    /// <summary>One member's share of a split guild reward.</summary>
    /// <param name="AccountHash">Hashed account identifier.</param>
    /// <param name="DeliveryAccountKey">Internal delivery account login key.</param>
    /// <param name="Zen">Allocated Zen amount.</param>
    /// <param name="Coins">Allocated coin amount.</param>
    /// <param name="CoinType">Coin currency type.</param>
    /// <param name="Pieces">Allocated item piece count (assigned only to the first member).</param>
    public sealed record EngagementSplitAllocation(
        string AccountHash,
        string DeliveryAccountKey,
        int Zen,
        int Coins,
        CashShopCoinType CoinType,
        int Pieces);

    private sealed class GiftBoxStoreEnvelope
    {
        public List<GiftBoxNoticePlugIn.GiftBoxLetterRecord> Letters { get; set; } = [];
    }
}
