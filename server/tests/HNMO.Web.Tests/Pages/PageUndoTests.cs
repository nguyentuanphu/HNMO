// <copyright file="PageUndoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.CatchupCap;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using AccountSafetyPage = HNMO.Web.AdminPanel.Pages.AccountSafety;
using ActivityLogPage = HNMO.Web.AdminPanel.Pages.ActivityLog;

/// <summary>"Undo the last save" on the pages which save the settings of plug-ins: exactly the settings from before come back, and no other plug-in changes.</summary>
[TestFixture]
[NonParallelizable]
public sealed class PageUndoTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Starts without states of other tests.</summary>
    [SetUp]
    public void SetUp() => ResetStores();

    /// <summary>Leaves no states behind.</summary>
    [TearDown]
    public void TearDown() => ResetStores();

    /// <summary>The account safety page.</summary>
    [Test]
    public void AccountSafety()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, AccountSafetyPlugIn, AccountSafetyConfiguration>(file => new() { FileName = file, TradesShown = 33 });
        AddServers(page.Context.Services);
        page.Context.Services.AddSingleton(Mock.Of<ILoginServer>());
        var cut = page.Render<AccountSafetyPage>("#safety-trades-shown");
        cut.Find("#safety-trades-shown").Change("44");
        SaveAndUndo(page, cut, "#safety-save");
    }

    /// <summary>The activity log page, in both languages.</summary>
    /// <param name="language">The language.</param>
    /// <param name="undo">The text of the button.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void ActivityLog(string language, string undo)
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, ActivityLogPlugIn, ActivityLogConfiguration>(file => new() { FileName = file, MinValuableDropLevel = 6 }, language);
        var cut = page.Render<ActivityLogPage>("#al-min-level");
        cut.Find("#al-min-level").Change("9");
        SaveAndUndo(page, cut, "#al-save", undo);
    }

    /// <summary>The anti-cheat page.</summary>
    [Test]
    public void AntiCheat()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, AntiCheatPlugIn, AntiCheatConfiguration>(file => new() { FileName = file, Enabled = true, StrikesBeforeDisconnect = 11 });
        var cut = page.Render<AntiCheat>("#acStrikeLimit");
        cut.Find("#acStrikeLimit").Change("22");
        SaveAndUndo(page, cut, "#anti-cheat-save");
    }

    /// <summary>The big window of the autoplay page.</summary>
    [Test]
    public void AutoPlayWindow()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, UltimateAutoPlayPlugIn, UltimateAutoPlayConfiguration>(_ => new() { ExtrasTown = UltimateFeatureMode.HigherVip });
        var cut = page.Render<AutoPlay>("#uap-mode-extras");
        cut.Find("#uap-mode-extras").Change("1");
        SaveAndUndo(page, cut, "#uap-admin-save");
    }

    /// <summary>The helper on the autoplay page has its own save button, but the same undo.</summary>
    [Test]
    public void AutoPlayHelper()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, MuHelperFeaturePlugIn, MuHelperConfiguration>(_ => new() { CostPerStage = [3, 9] });
        var cut = page.Render<AutoPlay>("#muh-price-1");
        cut.Find("#muh-price-1").Change("77");
        SaveAndUndo(page, cut, "#autoplay-mu-helper-save");
    }

    /// <summary>The banned words page; closing its notice is a save as well.</summary>
    /// <param name="closesNotice">Whether the notice is closed instead of a change of the fields.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void BannedWords(bool closesNotice)
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, BannedWordsPlugIn, BannedWordsConfiguration>(_ => new() { EnglishWords = ["mine"], Migrated = true, MigrationNoticeDismissed = false });
        var cut = page.Render<BannedWords>("#bw-dismiss-notice");
        if (!closesNotice)
        {
            cut.Find("#bw-chat").Change(false);
        }

        SaveAndUndo(page, cut, closesNotice ? "#bw-dismiss-notice" : "#bw-save");
    }

    /// <summary>The bots page has undo only: its settings point to maps of this season.</summary>
    [Test]
    public void Bots()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, BotFeaturePlugIn, BotConfiguration>(_ => new() { Enabled = true, NumberOfAccounts = 12 });
        var cut = page.Render<BotsSettings>("#bots-accounts");
        cut.Find("#bots-accounts").Change("7");
        SaveAndUndo(page, cut, "#bots-save", isUndoOnly: true);
    }

    /// <summary>The catch-up page.</summary>
    [Test]
    public void CatchupCap()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, CatchupCapPlugIn, CatchupCapConfiguration>(file => new() { FileName = file, LevelsPerDay = 11 });
        var cut = page.Render<CatchupCap>("#cu-lvl-day");
        cut.Find("#cu-lvl-day").Change("22");
        SaveAndUndo(page, cut, "#cu-save");
    }

    /// <summary>The custom ranks page.</summary>
    [Test]
    public void CustomRanks()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, CustomRanksPlugIn, CustomRankConfiguration>(file => new() { FileName = file });
        var cut = page.Render<CustomRanks>("#crChat");
        cut.Find("#crChat").Change(false);
        SaveAndUndo(page, cut, "#custom-ranks-save");
    }

    /// <summary>The duplicate items page saves only the switch.</summary>
    [Test]
    public void DuplicateItems()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, DuplicateItemsPlugIn, DuplicateItemsConfiguration>(file => new() { FileName = file, ScanIntervalMinutes = 77 });
        var cut = page.Render<DuplicateItems>("#duplicate-active");
        cut.Find("#duplicate-active").Change(false);
        SaveAndUndo(page, cut, "#duplicate-save");
    }

    /// <summary>When the duplicate items can't be read, the page says so, and not that there are none.</summary>
    [Test]
    public void DuplicateItemsWhichCantBeReadAreNotShownAsNone()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, DuplicateItemsPlugIn, DuplicateItemsConfiguration>(file => new() { FileName = file });
        page.Context.Services.AddSingleton(new Mock<IPersistenceContextProvider>(MockBehavior.Strict).Object);
        page.Context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.AdminPageTitle>(); // it reads the host's name from there
        var cut = page.Render<DuplicateItems>("#duplicate-load-failed");
        Assert.That(cut.FindAll("#duplicate-none"), Is.Empty);
        Assert.That(cut.FindAll("#duplicate-save"), Is.Empty);
    }

    /// <summary>The economy page.</summary>
    [Test]
    public void Economy()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, EconomyDashboardPlugIn, EconomyConfiguration>(file => new() { FileName = file, AnomalyJumpPercentThreshold = 66 });
        page.Context.Services.AddSingleton(services => new EconomyDashboardOperations(
            services.GetRequiredService<IPersistenceContextProvider>(),
            services.GetRequiredService<IDataSource<GameConfiguration>>(),
            services.GetRequiredService<AdminOperationExecutor>(),
            TimeProvider.System));
        var cut = page.Render<EconomyDashboard>("#ed-pct");
        cut.Find("#ed-pct").Change("88");
        SaveAndUndo(page, cut, "#ed-save");
    }

    /// <summary>The event alerts page; the keys and the Discord address aren't lost.</summary>
    [Test]
    public void EventAlerts()
    {
        using var page = CreateEventAlertsPage();
        var cut = page.Render<EventAlerts>("#eaLead");
        cut.Find("#eaLead").Change("12");
        SaveAndUndo(page, cut, "#event-alerts-save");
    }

    /// <summary>The keys for browser messages belong together: "Back to default" keeps both and the Discord address.</summary>
    [Test]
    public void EventAlertsKeepTheirKeysAtDefault()
    {
        using var page = CreateEventAlertsPage();
        var before = page.Saved;
        var cut = page.Render<EventAlerts>("#settings-defaults");
        cut.Find("#settings-defaults").Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => page.Saved.LeadTimeMinutes == new EventAlertsConfiguration().LeadTimeMinutes, Timeout);
        var after = page.Saved;
        Assert.That(before.VapidPublicKey, Is.Not.Empty);
        Assert.That(
            (after.VapidPublicKey, after.VapidPrivateKey, after.DiscordWebhookUrl, after.FileName),
            Is.EqualTo((before.VapidPublicKey, before.VapidPrivateKey, before.DiscordWebhookUrl, before.FileName)));
    }

    /// <summary>The settings of the gift codes page; the codes themselves are no settings.</summary>
    [Test]
    public void GiftCodes()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, GiftCodesPlugIn, GiftCodesConfiguration>(file => new() { FileName = file, WrongTriesLimit = 6 });
        var cut = page.Render<GiftCodes>("#gift-codes-tries");
        cut.Find("#gift-codes-tries").Change("8");
        SaveAndUndo(page, cut, "#gift-codes-save-settings");
    }

    /// <summary>The page for shops of players who are away.</summary>
    [Test]
    public void OffTrade()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, OfflineTradePlugIn, OfflineTradeConfiguration>(_ => new() { MaxDurationHours = 30, AllowedMapNumbers = [0, 3] });
        AddServers(page.Context.Services);
        var cut = page.Render<OffTrade>("#ot-hours");
        cut.Find("#ot-hours").Change("12");
        SaveAndUndo(page, cut, "#ot-save");
    }

    /// <summary>The rankings page.</summary>
    [Test]
    public void Rankings()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, PlayerRankingPlugIn, PlayerRankingConfiguration>(_ => new() { TopCount = 25 });
        var cut = page.Render<RankingsSettings>("#rk-topcount");
        cut.Find("#rk-topcount").Change("50");
        SaveAndUndo(page, cut, "#rk-save");
    }

    /// <summary>The rates page.</summary>
    [Test]
    public void RateTuning()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, RateTuningPlugIn, RateTuningConfiguration>(_ => new() { Enabled = true, SoulSuccessRatePercent = 61 });
        var cut = page.Render<RateTuning>("#rtBroadcast");
        cut.Find("#rtBroadcast").Change(false);
        SaveAndUndo(page, cut, "#rate-tuning-save");
    }

    /// <summary>The page for old records.</summary>
    [Test]
    public void StateRetention()
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, HnmoStateRetentionPlugIn, HnmoStateRetentionConfiguration>(file => new() { FileName = file, ArchiveFinishedDataAfterDays = 31 });
        var cut = page.Render<StateRetention>("#sr-days");
        cut.Find("#sr-days").Change("45");
        SaveAndUndo(page, cut, "#sr-save");
    }

    /// <summary>The Chaos Machine on the page for vaults, Chaos Machine and event rewards.</summary>
    [Test]
    public void ChaosRates()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, ChaosRatesPlugIn, ChaosRatesConfiguration>(_ => new() { Enabled = true, ServerWideMultiplier = 1.25 });
        AddRewards(page.Context.Services);
        var cut = page.Render<VaultChaosRewards>("#vcr-chaos-mult");
        cut.Find("#vcr-chaos-mult").Change("1.5");
        SaveAndUndo(page, cut, "#vcr-chaos-save");
    }

    /// <summary>The vaults on the page for vaults, Chaos Machine and event rewards.</summary>
    [Test]
    public void Vaults()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, MultiVaultPlugIn, MultiVaultConfiguration>(file => new() { FileName = file, VipExtraVaults = 4 });
        AddRewards(page.Context.Services);
        var cut = page.Render<VaultChaosRewards>("#vcr-v-vip");
        cut.Find("#vcr-v-vip").Change("5");
        SaveAndUndo(page, cut, "#vcr-vault-save");
    }

    /// <summary>The VIP page.</summary>
    [Test]
    public void Vip()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, VipPlugIn, VipConfiguration>(_ => new() { Enabled = true });
        using (var context = page.Persistence.CreateNewContext(page.Game))
        {
            foreach (var definition in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
            {
                page.Game.Attributes.Add(context.CreateNew<AttributeDefinition>(definition.Id, definition.Designation, definition.Description));
            }
        }

        page.Context.Services.AddSingleton(services => new VipAdminOperations(
            services.GetRequiredService<IPersistenceContextProvider>(),
            services.GetRequiredService<IDataSource<GameConfiguration>>(),
            Mock.Of<ILoginServer>(),
            services.GetRequiredService<AdminOperationExecutor>(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<VipAdminOperations>.Instance,
            TimeProvider.System,
            VipStateStore.CreateInMemory()));
        var cut = page.Render<VipManager>("#vip-badge");
        cut.Find("#vip-badge").Change(false);
        SaveAndUndo(page, cut, "#vip-save");
    }

    /// <summary>The look of the website has undo only: its plug-in also holds the way to the admin panel and the sign-in.</summary>
    [Test]
    public void Website()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, WebsitePlugIn, WebsiteConfiguration>(_ => new() { Theme = WebsiteTheme.Azure, AdminPath = "secret-path", GoogleClientId = "client-1" });
        page.Context.Services.AddSingleton(new WebsiteThemePictures(null));
        var cut = page.Render<WebsiteAppearance>("#wa-theme-jade");
        cut.Find("#wa-theme-jade").Change(true);
        SaveAndUndo(page, cut, "#wa-save", isUndoOnly: true);
    }

    /// <summary>The bank page; the stored token of the bank service isn't on the page and isn't lost.</summary>
    [Test]
    public void BankTopUps()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, BankTopUpPlugIn, BankTopUpConfiguration>(_ => new()
        {
            AccountName = "NGUYEN VAN A",
            Accounts = [new() { Bin = "970407", Number = "1903" }],
            VndPerCoin = 100,
            CassoSecureToken = WebhookSecretProtection.ProtectedPrefix + "kept",
        });
        page.Context.Services.AddSingleton(services => new BankTopUpService(
            new CashShopCoinService(services.GetRequiredService<IPersistenceContextProvider>(), services.GetRequiredService<IDataSource<GameConfiguration>>()),
            NullLogger<BankTopUpService>.Instance,
            BankTopUpPendingStore.Open(page.File)));
        var cut = page.Render<BankTopUps>("#bank-rate");
        cut.Find("#bank-rate").Change("200");
        SaveAndUndo(page, cut, "#bank-save");
    }

    /// <summary>The bank page says which coins the season still owes, and nothing when there are none.</summary>
    [Test]
    public void BankTopUpsShowsOwedCoins()
    {
        var now = new DateTime(2026, 12, 25, 6, 0, 0, DateTimeKind.Utc);
        var owed = new UnpaidCoinGrantStore(null);
        UnpaidCoinGrantStore.CurrentForTests = owed;
        try
        {
            using var page = new EasyPageHarness<IFeaturePlugIn, BankTopUpPlugIn, BankTopUpConfiguration>(_ => new());
            page.Context.Services.AddSingleton(services => new BankTopUpService(
                new CashShopCoinService(services.GetRequiredService<IPersistenceContextProvider>(), services.GetRequiredService<IDataSource<GameConfiguration>>()),
                NullLogger<BankTopUpService>.Instance,
                BankTopUpPendingStore.Open(page.File)));
            Assert.That(page.Render<BankTopUps>("#bank-rate").FindAll("#owed-coins"), Is.Empty);

            owed.Add(new CoinGrant("player1", CashShopCoinType.WCoinC, 50, "reward", "r1"), "test", now);
            owed.Add(new CoinGrant("player2", CashShopCoinType.WCoinP, 70, "reward", "r2"), "test", now);
            owed.KeepWithoutAccount("r2", now);
            var text = page.Render<BankTopUps>("#owed-coins").Find("#owed-coins").TextContent;
            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain(": 2."));
                Assert.That(text, Does.Contain("player1: 50 WCoinC (it couldn't be saved)").Or.Contain("player1: 50 WCoinC (không lưu được)"));
                Assert.That(text, Does.Contain("player2: 70 WCoinP (there is no account with this name)").Or.Contain("player2: 70 WCoinP (không có tài khoản tên này)"));
            });
        }
        finally
        {
            UnpaidCoinGrantStore.CurrentForTests = null;
        }
    }

    /// <summary>A feature which is off by its own hidden setting, for example after copying from another season, is shown as off.</summary>
    [Test]
    public void AHiddenSwitchIsShown()
    {
        using (var ranks = new EasyPageHarness<IPlayerStateChangedPlugIn, CustomRanksPlugIn, CustomRankConfiguration>(file => new() { FileName = file, Enabled = false }))
        {
            Assert.That(ranks.Render<CustomRanks>("#crEnabled").Find("#crEnabled").HasAttribute("checked"), Is.False);
        }

        using var alerts = new EasyPageHarness<IPlayerStateChangedPlugIn, EventAlertsPlugIn, EventAlertsConfiguration>(file => new() { FileName = file, Enabled = false });
        Assert.That(alerts.Render<EventAlerts>("#eaEnabled").Find("#eaEnabled").HasAttribute("checked"), Is.False);
    }

    private static void ResetStores()
    {
        EconomyStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
    }

    private static void AddServers(IServiceCollection services)
    {
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns(new List<IManageableServer>());
        services.AddSingleton(servers.Object);
    }

    private static void AddRewards(IServiceCollection services) => services.AddSingleton(provider => new EventRewardsOperations(
        provider.GetRequiredService<IPersistenceContextProvider>(),
        provider.GetRequiredService<IDataSource<GameConfiguration>>(),
        provider.GetRequiredService<AdminOperationExecutor>()));

    private static EasyPageHarness<IPlayerStateChangedPlugIn, EventAlertsPlugIn, EventAlertsConfiguration> CreateEventAlertsPage() => new(file =>
    {
        var (publicKey, privateKey) = EventAlertStore.Open(file).RegenerateVapidKeys();
        return new()
        {
            FileName = file,
            LeadTimeMinutes = 9,
            VapidPublicKey = publicKey,
            VapidPrivateKey = privateKey,
            DiscordWebhookUrl = WebhookSecretProtection.ProtectedPrefix + "kept",
        };
    });

    /// <summary>Saves what was changed on the page, undoes it, and compares everything with the time before.</summary>
    private static void SaveAndUndo<TPoint, TPlugIn, TConfiguration, TPage>(
        EasyPageHarness<TPoint, TPlugIn, TConfiguration> page,
        IRenderedComponent<TPage> cut,
        string saveButton,
        string undoText = "Undo the last save",
        bool isUndoOnly = false)
        where TPoint : class
        where TPlugIn : class, TPoint
        where TConfiguration : class
        where TPage : class, IComponent
    {
        PlugInConfiguration other;
        using (var context = page.Persistence.CreateNewContext(page.Game))
        {
            other = context.CreateNew<PlugInConfiguration>();
            (other.TypeId, other.IsActive, other.CustomConfiguration) = (Guid.NewGuid(), true, "{\"Mine\":1}");
            page.Game.PlugInConfigurations.Add(other);
        }

        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty, "nothing was saved yet");

        // The button appears when the whole save is done.
        cut.Find(saveButton).Click();
        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(undoText));
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.Not.EqualTo(before), "the change was saved");
        Assert.That(cut.FindAll("#settings-defaults, #settings-copy"), Has.Count.EqualTo(isUndoOnly ? 0 : 2));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
        Assert.That((other.IsActive, other.CustomConfiguration), Is.EqualTo((true, "{\"Mine\":1}")), "another plug-in stays as it is");
        Assert.That(page.Toasts.Invocations.Select(i => i.Method.Name), Has.None.EqualTo("ShowError"));
    }
}
