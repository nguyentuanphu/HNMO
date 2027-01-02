// <copyright file="NewCoinsGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.RegularExpressions;
using HNMO.GameLogic.CashShop;

/// <summary>
/// Every place in the server which writes coins is known here, with the reason why it asks
/// <see cref="CashShopFeaturePlugIn.GivesNewCoins"/> or why it needn't. A new place fails this test until somebody decides.
/// </summary>
[TestFixture]
public sealed partial class NewCoinsGuardTests
{
    private const string Asks = "new coins: asks GivesNewCoins";
    private const string GranterAsks = "new coins: only through MissionCoinGranter.GrantRewardAsync, which asks GivesNewCoins";
    private const string Passes = "the writer itself; its callers are listed";
    private const string Moves = "coins change hands, are paid for something or come back";
    private const string Owed = "already owed or paid for before";
    private const string Host = "the host gives them by hand; that page and operation are locked";

    private const string Off = "its plug-in is off while the shop closes, see FeaturePolicyMap.StaysWhileClosing";
    private const string Start = "only called at the start of the server, which asks GivesNewCoins (Startup/Program.cs)";

    private static readonly Dictionary<string, (int Count, string Why)> Known = new()
    {
        ["GameLogic/CashShop/CashShopBalanceReceipt.cs"] = (1, Passes),
        ["GameLogic/CashShop/CashShopCoinExtensions.cs"] = (5, Passes),
        ["GameLogic/CashShop/CashShopPurchaseReceipt.cs"] = (1, Passes),
        ["GameLogic/CashShop/GoblinPointsDeliveryPlugIn.cs"] = (1, Moves),
        ["GameLogic/CashShop/GoblinPointsForPlayTimePlugIn.cs"] = (3, Off),
        ["GameLogic/PlayerActions/ItemConsumeActions/GoblinGoldCoinConsumeHandlerPlugIn.cs"] = (1, Asks),
        ["GameLogic/PlayerShopCurrencies/AccountCoinShopCurrencyExchange.cs"] = (1, Moves),
        ["GameLogic/PlayerShopCurrencies/PlayerStorePendingSaleReconciler.cs"] = (1, Owed),
        ["GameLogic/PlugIns/CombiningLeftovers/CombiningLeftoversPlugIn.cs"] = (1, Asks),
        ["GameLogic/PlugIns/Escrow/EscrowContractsPlugIn.cs"] = (2, Moves),
        ["GameLogic/PlugIns/GameplayRules/MonsterAiPlugIn.cs"] = (1, Asks),
        ["GameLogic/PlugIns/GiftBox/GiftBoxCollection.cs"] = (2, Asks),
        ["GameLogic/PlugIns/GiftCodes/GiftCodeRewards.cs"] = (1, Owed),
        ["GameLogic/PlugIns/GiftCodes/GiftCodesPlugIn.cs"] = (1, Owed),
        ["GameLogic/PlugIns/ItemAuction/ItemAuctionPlugIn.cs"] = (2, Moves),
        ["GameLogic/PlugIns/ItemMarket/MarketPlugIn.cs"] = (1, Moves),
        ["GameLogic/PlugIns/ItemMarket/MarketReconciler.cs"] = (2, Moves),
        ["GameLogic/PlugIns/LuckyNumber/LuckyNumberPlugIn.cs"] = (1, Asks),
        ["GameLogic/PlugIns/Missions/MissionCoinGranter.cs"] = (1, Asks),
        ["GameLogic/PlugIns/Missions/MissionsPlugIn.cs"] = (3, GranterAsks),
        ["GameLogic/PlugIns/TopUpMilestones/TopUpMilestonesPlugIn.cs"] = (1, Owed),
        ["GameLogic/PlugIns/Vip/VipDailyCoins.cs"] = (2, Asks),
        ["GameLogic/PlugIns/Vip/VipWallet.cs"] = (4, Moves),
        ["GameLogic/PlugIns/WorldBosses/WorldBossesPlugIn.cs"] = (1, Asks),
        ["GameLogic/Seasons/SeasonSharedAccounts.cs"] = (3, Passes),
        ["Persistence/EntityFramework/PlayerContext.cs"] = (1, Passes),
        ["Persistence/EntityFramework/PostgresMissedWelcomeCoins.cs"] = (1, Start),
        ["Persistence/EntityFramework/PostgresSharedAccountStore.cs"] = (1, Passes),
        ["Persistence/IPlayerContext.cs"] = (1, Passes),
        ["Persistence/InMemory/PlayerInMemoryContext.cs"] = (1, Passes),
        ["Persistence/SharedAccountPersistence.cs"] = (1, Passes),
        ["Persistence/SharedAccounts.cs"] = (1, Passes),
        ["Web/AdminPanel.Operations/CashShopOperations.cs"] = (1, Host),
        ["Web/AdminPanel.Operations/Services/BankTopUpService.cs"] = (3, Owed),
        ["Web/AdminPanel.Operations/Services/CashShopCoinService.cs"] = (1, Passes),
        ["Web/AdminPanel.Operations/Services/WelcomeCoins.cs"] = (1, Asks),
        ["Web/AdminPanel/API/CashShopController.cs"] = (1, Host),
        ["Web/AdminPanel/API/WebsiteGiftCodesController.cs"] = (1, Owed),
        ["Web/AdminPanel/API/WebsiteJewelBankController.cs"] = (1, Moves),
        ["Web/AdminPanel/API/WebsiteMarketController.cs"] = (2, Moves),
        ["Web/AdminPanel/API/WebsiteSharedAccountAuth.cs"] = (2, Passes),
        ["Web/AdminPanel/API/WebsiteTopUpMilestonesController.cs"] = (4, Owed),
        ["Web/AdminPanel/API/WebsiteVipController.cs"] = (1, Asks),
        ["Web/AdminPanel/Pages/CashShopCoins.razor.cs"] = (1, Host),
        ["Web/AdminPanel/Services/WebsiteTestBankConfirmation.cs"] = (1, Host),
    };

    /// <summary>The places in the source are exactly the known ones.</summary>
    [Test]
    public void EveryPlaceWhichWritesCoinsIsKnown()
    {
        var root = FindSource();
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Name: Path.GetRelativePath(root, file).Replace('\\', '/'), File: file))
            .Where(f => !f.Name.Contains("/obj/") && !f.Name.Contains("/bin/") && !f.Name.Contains("/Migrations/"))
            .Select(f => (f.Name, Count: File.ReadLines(f.File).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)).Sum(line => Writers().Count(line))))
            .Where(f => f.Count > 0)
            .Select(f => $"{f.Name} {f.Count}")
            .ToList();
        Assert.That(found, Is.EquivalentTo(Known.Select(k => $"{k.Key} {k.Value.Count}")), "Does the new place make coins which nobody had before? Then ask CashShopFeaturePlugIn.GivesNewCoins there. Then list it here with the reason.");
    }

    /// <summary>A place listed as asking does so, itself or through the reward method and its question.</summary>
    [Test]
    public void WhoIsListedAsAskingAsks()
    {
        var root = FindSource();
        foreach (var (name, _) in Known.Where(k => k.Value.Why == Asks))
        {
            Assert.That(File.ReadAllText(Path.Combine(root, name)), Does.Contain("GivesNewCoins").Or.Contain("CoinRewardsAllowed").Or.Contain("coinRewardsAllowed"), name);
        }
    }

    [GeneratedRegex("""CreateNew<CashShopCoinGrant>\(|INSERT INTO data\."CashShopCoinGrant"|MissionCoinGranter\.(GrantAsync|GrantOnceAsync|Owe)\(|CreatePendingCoinGrant\(|[Cc]oin(s|Service)\.GrantAsync\(|\.GrantCoinsAsync\(|\.EnqueueAndApplyKeyedDailyGrant\w*\(|TryAddCashShopCoins\(|TryAdjustAccountCoinsAsync\(|\.AddCoinsAsync\(|\.(WCoinC|WCoinP|GoblinPoints) \+= """)]
    private static partial Regex Writers();

    private static string FindSource()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "src", "HNMO.sln")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder?.FullName ?? throw new InvalidOperationException("The source wasn't found."), "src");
    }
}
