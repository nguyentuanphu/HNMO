// <copyright file="HostFeatureKeys.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

/// <summary>The keys of the functions which the HNMO Hub can switch for a host. They are part of the signed policy: never rename one.</summary>
public static class HostFeatureKeys
{
    /// <summary>The cash shop.</summary>
    public const string CashShop = "cash-shop";

    /// <summary>Buying coins with money.</summary>
    public const string CoinTopUp = "coin-top-up";

    /// <summary>The bank.</summary>
    public const string Bank = "bank";

    /// <summary>Trades with a held payment.</summary>
    public const string Escrow = "escrow";

    /// <summary>A web address which is reachable from the internet.</summary>
    public const string PublicWebAddress = "public-web-address";

    /// <summary>An own domain.</summary>
    public const string OwnDomain = "own-domain";

    /// <summary>Opening the ports of the router.</summary>
    public const string OpenPorts = "open-ports";

    /// <summary>Control from another device with HVR.</summary>
    public const string RemoteControl = "remote-control";

    /// <summary>The admin panel from another computer.</summary>
    public const string RemoteAdminPanel = "remote-admin-panel";

    /// <summary>The live view of a character.</summary>
    public const string LiveView = "live-view";

    /// <summary>The test bots for developers.</summary>
    public const string TestBots = "test-bots";

    /// <summary>API keys.</summary>
    public const string ApiKeys = "api-keys";

    /// <summary>The AI assistant.</summary>
    public const string Assistant = "assistant";

    /// <summary>Editing items, monsters, maps and rules.</summary>
    public const string GameDataEditing = "game-data-editing";

    /// <summary>Rankings, hall of fame and the public ban list on the website.</summary>
    public const string CommunityPages = "community-pages";

    /// <summary>The item auction.</summary>
    public const string ItemAuction = "item-auction";

    /// <summary>The market on the website.</summary>
    public const string WebMarket = "web-market";

    /// <summary>An own name and logo.</summary>
    public const string OwnBrand = "own-brand";

    /// <summary>The pages with the activity history.</summary>
    public const string ActivityHistory = "activity-history";

    /// <summary>The page which looks for duplicate items; blocking them always works.</summary>
    public const string DuplicateItemsPage = "duplicate-items-page";

    /// <summary>The charts.</summary>
    public const string Charts = "charts";

    /// <summary>Training on after leaving the game.</summary>
    public const string OfflineTraining = "offline-training";

    /// <summary>VIP.</summary>
    public const string Vip = "vip";

    /// <summary>The daily check-in.</summary>
    public const string DailyCheckIn = "daily-check-in";

    /// <summary>Quests which give coins.</summary>
    public const string CoinQuests = "coin-quests";

    /// <summary>Suspicion reports, automatic bans, detection levels and alerts; blocking cheats always works.</summary>
    public const string AdvancedAntiCheat = "advanced-anti-cheat";

    /// <summary>More than one season at once.</summary>
    public const string SeveralSeasons = "several-seasons";

    /// <summary>Playing through Tailscale.</summary>
    public const string Tailscale = "tailscale";

    /// <summary>Playing on a phone.</summary>
    public const string PhonePlay = "phone-play";

    /// <summary>The experience, drop and zen rates.</summary>
    public const string Rates = "rates";

    /// <summary>Own events.</summary>
    public const string OwnEvents = "own-events";

    /// <summary>Gifts.</summary>
    public const string Gifts = "gifts";

    /// <summary>Bots.</summary>
    public const string Bots = "bots";

    /// <summary>More admins and game masters.</summary>
    public const string AdminTeam = "admin-team";

    /// <summary>Castle Siege.</summary>
    public const string CastleSiege = "castle-siege";

    /// <summary>Guild war.</summary>
    public const string GuildWar = "guild-war";
}
