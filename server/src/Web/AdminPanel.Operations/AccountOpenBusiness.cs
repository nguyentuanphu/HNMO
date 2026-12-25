// <copyright file="AccountOpenBusiness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;

/// <summary>
/// What an account still has open in the state files of the seasons and of the Shared Host. Only what somebody else, a
/// payment or the host still waits for counts: the account's own rewards which nobody collected go with it. Sales of the
/// personal store and coin changes are in the databases, where <see cref="HNMO.Persistence.IFinalAccountDeletion"/> looks.
/// </summary>
internal static class AccountOpenBusiness
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>What can be open.</summary>
    internal enum Kind
    {
        /// <summary>A trade contract, or real money of one which wasn't paid out or sent back.</summary>
        Escrow,

        /// <summary>A request to pay trade credit out as real money.</summary>
        CashOut,

        /// <summary>Trade credit, which can be paid out as real money.</summary>
        TradeCredit,

        /// <summary>An offer, a purchase or a payout on the market.</summary>
        Market,

        /// <summary>A VIP purchase or removal.</summary>
        Vip,

        /// <summary>A top-up which waits for its transfer or for the host.</summary>
        TopUp,

        /// <summary>A state file which can't be read, so nobody knows.</summary>
        Unreadable,
    }

    /// <summary>Finds the first open thing.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="stateFile">The state file; <c>null</c> for the default.</param>
    /// <returns>What is open and the season; <c>null</c> as the season for the Shared Host.</returns>
    public static (Kind Kind, string? Season)? Find(string loginName, DateTime nowUtc, string? stateFile = null)
    {
        var file = stateFile ?? HnmoStateStore.StateFileName;
        if (FindIn(HnmoStateStore.ResolveSharedStateFilePath(file), sections => FindTopUp(sections, loginName, nowUtc)) is { } shared)
        {
            return (shared, null);
        }

        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            if (FindIn(HnmoStateStore.ResolveRealmStateFilePath(file, season.Key), sections => FindInSeason(sections, loginName)) is { } found)
            {
                return (found, season.Key);
            }
        }

        return null;
    }

    private static Kind? FindIn(string? path, Func<IReadOnlyDictionary<string, JsonElement>, Kind?> find)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return HnmoStateStore.TryReadSections(path, out var hasError) is { } sections ? find(sections) : hasError ? Kind.Unreadable : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Kind.Unreadable;
        }
    }

    private static Kind? FindInSeason(IReadOnlyDictionary<string, JsonElement> sections, string loginName)
    {
        bool IsMine(string? login) => string.Equals(login, loginName, StringComparison.OrdinalIgnoreCase);

        if (Read<EscrowStoreData>(sections, "escrow") is { } escrow)
        {
            if (escrow.Contracts.Any(c => c.LatePayments.Any(p => IsMine(p.BuyerLogin) && p.RefundedAtUtc is null)
                || ((IsMine(c.SellerLogin) || IsMine(c.AcceptedByLogin)) && IsOpen(c))))
            {
                return Kind.Escrow;
            }

            if (escrow.TradeCreditCashOuts.Any(r => IsMine(r.AccountLogin) && r.PaidAtUtc is null && r.RefusedAtUtc is null))
            {
                return Kind.CashOut;
            }

            if (escrow.TradeCreditAccounts.Any(a => (IsMine(a.Key) || IsMine(a.Value.LoginName)) && (a.Value.SpendableUnits > 0 || a.Value.LockedCashOutUnits > 0)))
            {
                return Kind.TradeCredit;
            }
        }

        if (Read<MarketStoreData>(sections, "itemMarket") is { } market
            && (market.Listings.Any(l => IsMine(l.SellerLogin))
                || market.PendingPurchases.Any(p => IsMine(p.BuyerLogin) || IsMine(p.Listing.SellerLogin))
                || market.PendingCoinPayouts.Any(p => IsMine(p.SellerLogin))
                || market.BoundAlerts.Any(a => (IsMine(a.BuyerLogin) || IsMine(a.SellerLogin)) && a.SettledAtUtc is null)))
        {
            return Kind.Market;
        }

        return Read<VipState>(sections, "vip") is { } vip
            && (vip.WalletIntents.Any(i => IsMine(i.Value.Plan.LoginName) && !vip.Payments.ContainsKey(i.Key) && !vip.WalletRefusals.ContainsKey(i.Key))
                || vip.RemovalIntents.Any(i => IsMine(i.Value.LoginName) && !vip.RemovedOperations.Contains(i.Key)))
            ? Kind.Vip
            : null;
    }

    // An ended contract can still have real money to pay out or to send back, or a decision of the host.
    private static bool IsOpen(EscrowContract contract)
        => contract.Status is not (EscrowContractStatus.Completed or EscrowContractStatus.Cancelled or EscrowContractStatus.Expired)
            || contract.HostVnd?.PayoutStatus is "Queued" or "Disputed" or "RefundOwed"
            || (contract.BoundAlertAtUtc is not null && contract.BoundAlertSettledAtUtc is null);

    private static Kind? FindTopUp(IReadOnlyDictionary<string, JsonElement> sections, string loginName, DateTime nowUtc)
    {
        bool IsMine(string? login) => string.Equals(login, loginName, StringComparison.OrdinalIgnoreCase);
        var isOpen = new[] { "bankTopUps", "bankTopUpUnverified" }.Any(s => Read<List<BankTopUpPending>>(sections, s)?.Any(p => IsMine(p.Login) && p.IsOpen(nowUtc)) is true)
            || Read<List<BankTopUpParkedTransfer>>(sections, "bankTopUpParked")?.Any(p => IsMine(p.SuggestedLogin) && p.Status == BankTopUpParkedStatus.NeedsReview) is true;
        return isOpen ? Kind.TopUp : null;
    }

    private static T? Read<T>(IReadOnlyDictionary<string, JsonElement> sections, string key)
        where T : class
        => sections.TryGetValue(key, out var section) ? section.Deserialize<T>(Options) : null;
}
