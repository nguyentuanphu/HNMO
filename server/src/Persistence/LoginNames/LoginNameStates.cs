// <copyright file="LoginNameStates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

using static HNMO.Persistence.LoginNames.LoginNameCase;

/// <summary>
/// Every saved state which has login names, in <c>hnmo-state.json</c> and in <c>hnmo.player_feature_state</c>. A new
/// state belongs here too, also when it has none: a test compares this with the states in the code and with their data.
/// </summary>
public static class LoginNameStates
{
    /// <summary>Gets the states with login names.</summary>
    public static IReadOnlyList<LoginNameState> All { get; } =
    [
        new("accountSafety", Keys("Accounts", Lower), Log("Accounts.*.Trades[].PartnerLogin")),
        new("accountSafety.account", Log("Trades[].PartnerLogin")) { RowKey = Tries("{}") },
        new("accountSafety.login") { RowKey = Tries("{}|*") },
        new("accounts.lastLogin") { RowKey = Key("{}", Lower) },
        new("accounts.purgedTombstones", new LoginNamePlace("loginName", AsIs, LoginNameUse.Reserved)) { RowKey = Key("{}", Lower) with { Use = LoginNameUse.Reserved } },
        new("accounts.softDelete", new LoginNamePlace("loginName", AsIs, LoginNameUse.Reserved)) { RowKey = Key("{}", Lower) with { Use = LoginNameUse.Reserved } },
        new("activityLog.entry", Log("account"), Log("partnerAccount")),
        new("antiCheatAudit", Log("[].Account")),
        new("antiCheatPlayFlags", Own("[].Account")),
        new("arena", Keys("Players", Lower), Own("Players.*.Login")),
        new("bankTopUpPaid", Own("[].Login")),
        new("bankTopUpParked", Typed("[].SuggestedLogin"), Typed("[].ResolvedLogin")),
        new("bankTopUpReceipts", Own("[].Login", Lower)),
        new("bankTopUpUnverified", Typed("[].Login", Lower)),
        new("bankTopUps", Own("[].Login", Lower)),
        new("bugReports", Own("Reports[].Login"), Keys("AutoAccountCounts", Lower), Own("AutoGroups[].Accounts[]", Lower)),
        new("combiningLeftovers", Log("Log[].LoginName"), Reference("Owed.*[].Reference")),
        new(
            "community",
            Own("PaidDiscordUsers.*", Lower),
            Keys("CodeAccounts", Lower, "*|{}"),
            Keys("Accounts", Lower),
            Own("Accounts.*.Login"),
            Own("Entries.*.Login"),
            Reference("Owed.*[].Reference")),
        new("community.account", Own("Login")) { RowKey = Key("{}", Lower) },
        new("community.entry", Own("Login")),
        new("community.owed", Reference("[].Reference")),
        new("duplicateItems", Log("Cases[].Items[].AccountLogin")),
        new("economy.dailySnapshot", Log("topHolders[].accountLogin"), Log("accountSamples[].accountLogin"), Log("anomalies[].accountLogin")),
        new(
            "escrow",
            [
                Own("Contracts[].SellerLogin"),
                Own("Contracts[].AcceptedByLogin"),
                Own("Contracts[].Items[].HeldByLogin"),
                Own("Contracts[].BoundGoodsReturnedTo"),
                Own("Contracts[].BoundPayoutReleasedTo"),
                Own("Contracts[].BoundPayoutClaimedBy"),
                Own("Contracts[].DirectVnd.DisputeOpenedBy"),
                Own("Contracts[].TargetBuyer") with { Use = LoginNameUse.OwnedOrCharacter },
                Own("Contracts[].CompletedAttemptScope", AsIs, "*:{}:*"),
                Own("Contracts[].CompletedCreateScope", AsIs, "{}:*"),
                Own("Contracts[].LapsedBuyers.*"),
                Own("Contracts[].DirectVnd.LapsedReservations[].BuyerLogin"),
                Own("Contracts[].LatePayments[].BuyerLogin"),
        Own("PendingPayments[].BuyerLogin"),
                .. Goods("OwedDeliveries[]"),
                .. Goods("StuckBoundItems[]"),
                .. Goods("FrozenBoundDeliveries[]"),
                Keys("Reputations"),
                Own("Reputations.*.LoginName"),
                Keys("TradeCreditAccounts"),
                Own("TradeCreditAccounts.*.LoginName"),
                Own("ItemTradeCooldowns[].LoginName"),
                Own("TradeCreditLedger[].AccountLogin"),
                Own("TradeCreditCashOuts[].AccountLogin"),
            ]),
        new(
            "giftCodes",
            Own("PendingCoins[].Login"),
            Reference("PendingCoins[].Reference"),
            Reference("UsedBatchCodes.*"),
            Reference("Owed.*[].Reference"),
            Own("Claims.*[]", Lower, "a:{}"),
            Typed("WrongTries.{}", Lower),
            Log("Log[].Login"),
            Log("Log[].Reference")),
        new("giftCodes.claims", Own("[]", Lower, "a:{}")),
        new("giftCodes.owed", Reference("[].Reference")),
        new("giftCodes.wrongTries") { RowKey = Tries("{}") },
        new("gm.permissions", Own("AccountLogin")),
        new("gmManager", Own("Assignments.*.AccountLogin"), Log("Audits[].Account")),
        new(
            "itemMarket",
            [
                Own("Listings[].SellerLogin"),
                Own("Listings[].Item.HeldByLogin"),
                Own("PendingPurchases[].BuyerLogin"),
                Own("PendingPurchases[].Listing.SellerLogin"),
                Own("PendingPurchases[].Listing.Item.HeldByLogin"),
                .. MarketGoods("PendingDeliveries[]"),
                .. MarketGoods("StuckBoundDeliveries[]"),
                Own("PendingZen[].SellerLogin"),
                Own("PendingCoinPayouts[].SellerLogin"),
                Own("AccessPaid[]"),
                Own("BuyerAccessPaid[]"),
                .. MarketGoods("BoundAlerts[].Delivery"),
                Own("BoundAlerts[].FrozenPayout.SellerLogin"),
                Own("BoundAlerts[].BuyerLogin"),
                Own("BoundAlerts[].SellerLogin"),
                Own("BoundAlerts[].ItemReturnedTo"),
                Own("BoundAlerts[].PayoutReleasedTo"),
                Own("BoundAlerts[].PayoutClaimedBy"),

                // A log, but the market still finds the seller of an old delivery in it.
                Typed("AuditLog[].ActorLogin"),
                Typed("AuditLog[].CounterpartyLogin"),
            ]),
        new("itemStacks.account") { RowKey = Key("{}") },
        new("jewelBank", Keys("Accounts"), Own("PendingWithdrawals[].LoginName"), Log("Log[].LoginName")),
        new("liveViewAlerts", Own("[].LoginName")),
        new("liveViewHistory", Own("LoginName", Lower)) { RowKey = Key("{}|*", Lower) },
        new("luckyNumber", Keys("OwedByAccount"), Own("Rounds[].Picks[].LoginName"), Own("Rounds[].Winners[].LoginName")),
        new("marriage", Own("Couples[].PartnerALogin"), Own("Couples[].PartnerBLogin")),
        new("missions", Keys("Accounts"), Own("Accounts.*.InvitedBy"), Reference("Accounts.*.Owed[].Reference"), Own("Characters.*.Account")),
        new("missions.account", Own("InvitedBy"), Reference("Owed[].Reference")) { RowKey = Key("{}") },
        new("missions.char", Own("Account")),
        new("moderation.ban", Own("targetKey", Lower, "acct:{}"), Own("targetDisplay") with { OnlyWhen = ("targetKey", "acct:") }),
        new("mountChain", Keys("Accounts"), Keys("Pending")),
        new("multiVault.account") { RowKey = Key("{}") },
        new("multiVault.storage") { RowKey = Key("{}:*") },
        new("onboarding", Keys("Accounts"), Own("Characters.*.Account"), Own("Owed.*[].Login")),
        new("onboarding.account") { RowKey = Key("{}") },
        new("onboarding.char", Own("Account")),
        new("onboarding.claim") { RowKey = Key("*|{}", Lower) },
        new("onboarding.owed", Own("[].Login")),
        new("playerInspect.hideEquipment.account") { HasHashedRowKey = true },
        new("playerInspect.hideEquipment.char") { HasHashedRowKey = true },
        new("playerStore.pendingSale", Own("buyerLogin"), Own("sellerLogin")),
        new("resets", Own("Characters.*.Login"), Log("Log[].Login")),
        new("resets.char", Own("Login")),
        new("s6Events", Keys("XMasGiftsOfDayByAccount"), Own("OwedRewards[].LoginName"), Log("LmsHistory[].LoginName")),
        new("s9Events", Own("OwedRewards[].LoginName")),
        new("storage.overflow.corrupt") { RowKey = Key("{}|*", Lower) },
        new("storage.overflow.items") { RowKey = Key("{}|*", Lower) },
        new("storage.overflow.notices", Own("[].AccountLogin")),
        new("topRaces", Own("Runs.*.Entries.*.Login"), Own("History[].Tables[].Lines[].Login")),
        new("topRaces.run", Own("Entries.*.Login")),
        new("topUpMilestones", Keys("Accounts", Lower), Reference("Accounts.*.Owed[].Reference")),
        new("unpaidCoinGrants", Own("[].LoginName"), Reference("[].Reference")),
        new(
            "vip",
            Keys("memberships", Upper),
            Own("memberships.*.loginName", Upper),
            Keys("dailyClaims", Upper),
            Keys("dailyClaimUtc", Upper),
            Keys("dailyClaimZones", Upper),
            Keys("ownedGrants", Upper),
            Keys("walletReferences", Upper),
            Own("payments.*.loginName", Upper),
            Own("walletIntents.*.plan.loginName", Upper),
            Own("walletIntents.*.membership.loginName", Upper),
            Own("removalIntents.*.loginName", Upper),
            Log("audit[].loginName")),
        new("websiteTracker.optOut") { HasHashedRowKey = true },
        new(
            "worldBosses",
            Own("Alive[].Damage.*.Login"),
            Own("Week.*.*.Login"),
            Own("Owed.*[].Login"),
            Own("PendingWeeks[].Winners.*[].Login"),
            Own("PendingWeeks[].CastleSiegeMembers[].Login"),
            Own("LastWeek.Winners.*[].Login"),
            Own("LastWeek.CastleSiegeMembers[].Login")),
        new("worldBosses.owed", Own("[].Login")),
    ];

    /// <summary>Gets the states somebody looked at which have no login name.</summary>
    public static IReadOnlySet<string> WithoutLoginNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "absentGuildMasters", "autoplay.dailyUsage", "autoplay.humanLoopPrefs", "autoplay.savedLootFilters", "bankEscrowPaid", "bankTopUpTaken", "bootstrap.nameDuplicates", "bot_store_daily_purchases", "bot_store_sold_items", "catchupCap", "customRanks", "customRanks.character", "engagement.dailyPkPairs", "engagement.dailyProgress", "engagement.passClaim", "engagement.passPoints", "engagement.weeklyPayout", "engagement.weeklyScore", "engagement.weeklySnapshot", "eventAlerts",
        "event_daily_entries", "giftBox.activity", "giftBox.coinsHeld", "giftBox.letter", "giftBox.send", "guilds", "guilds.guild", "guilds.owed", "guilds.today", "holidayRuntime", "host.setupChecklist",
        "hostFeaturePauses", "hostPhoneReach", "hostWindow", "itemDefinitionsMeta", "liveViewConfig", "moderation.salt", "moneyGates", "monster.kills", "news", "news.post",
        "offlineWhispers", "offlineWhispers.queue", "partyOptions", "playerRanking", "playerRanking.character", "playerStore.pendingLock", "qol", "s9.muun", "seasonPlan",
        "server.rates", "serverRates", "stateRetention", "talismans", "talismans.character", "timetable", "topRaces.owed", "topRaces.seen",
        "websiteHallOfFame.month", "websiteMail", "websiteStripeTestCheckout", "websiteTestTopUp", "websiteTestTopUpOrders",
    };

    /// <summary>Finds a state.</summary>
    /// <param name="key">The section or feature.</param>
    /// <returns>The state, or <c>null</c>, if it has no login names.</returns>
    public static LoginNameState? Find(string key) => All.FirstOrDefault(s => s.Key == key);

    private static LoginNamePlace Own(string path, LoginNameCase nameCase = AsIs, string format = "{}") => new(path, nameCase, Format: format);

    private static LoginNamePlace Keys(string path, LoginNameCase nameCase = AsIs, string format = "{}") => new(path + ".{}", nameCase, Format: format);

    /// <summary>A name somebody typed: maybe nobody has it, so it doesn't stop another account from getting it.</summary>
    private static LoginNamePlace Typed(string path, LoginNameCase nameCase = AsIs) => new(path, nameCase, LoginNameUse.Disposable);

    private static LoginNamePlace Reference(string path) => new(path, Use: LoginNameUse.Reference);

    private static LoginNamePlace Log(string path) => new(path, Use: LoginNameUse.History);

    private static LoginNamePlace Key(string format, LoginNameCase nameCase = AsIs) => new(string.Empty, nameCase, Format: format);

    /// <summary>Also names which nobody has: somebody tried to sign in with them.</summary>
    private static LoginNamePlace Tries(string format) => new(string.Empty, Lower, LoginNameUse.Disposable, format);

    private static LoginNamePlace[] Goods(string path) => [Own(path + ".RecipientLogin"), Own(path + ".Items[].HeldByLogin")];

    private static LoginNamePlace[] MarketGoods(string path) => [Own(path + ".RecipientLogin"), Own(path + ".SellerLogin"), Own(path + ".Item.HeldByLogin")];
}
