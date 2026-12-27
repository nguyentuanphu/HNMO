// <copyright file="Group5CorePlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GameLogic.Tests.PlugIns;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Persistence;
using NUnit.Framework;
using WebsiteBrandRes = HNMO.GameLogic.Properties.WebsiteBrand;
using WebsiteServerPageRes = HNMO.GameLogic.Properties.WebsiteServerPage;
using WebsiteThemeRes = HNMO.GameLogic.Properties.WebsiteTheme;

/// <summary>Unit tests for Group 5 core plug-ins, BankTopUp, VietQR, Website/Brand, SaveFolder, Hub gates, and OfflineTrade.</summary>
[TestFixture]
public class Group5CorePlugInsTests
{
    [Test]
    public void GameNamePlugIn_HasExpectedGuidDefaultsAndHubFeature()
    {
        var plugIn = new GameNamePlugIn();
        Assert.That(typeof(GameNamePlugIn).GUID, Is.EqualTo(Guid.Parse("5B7E2C1A-9D43-4F6E-8A21-3C0F7D9B4E62")));
        Assert.That(FeaturePolicyMap.GetFeatureId(typeof(GameNamePlugIn).GUID), Is.EqualTo("whitelabel-classic:whitelabel-client"));

        var cfg = (GameNameConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(cfg.Name, Is.EqualTo("HenryN Mu Online"));
        Assert.That(cfg.ZaloLink, Is.Empty);
        Assert.That(cfg.DiscordLink, Is.Empty);
        Assert.That(cfg.FacebookLink, Is.Empty);
        Assert.That(cfg.ShortDescription, Is.Empty);
        Assert.That(cfg.WebsiteLink, Is.Empty);
        Assert.That(cfg.LogoUrl, Is.Empty);
        Assert.That(cfg.AccentColor, Is.Empty);
        Assert.That(cfg.BackgroundColor, Is.Empty);
        Assert.That(cfg.PanelColor, Is.Empty);
        Assert.That(cfg.TextColor, Is.Empty);
    }

    [Test]
    public void WebsiteBrand_SanitizesUnsafeUrlsPathsAndColors()
    {
        var cfg = new GameNameConfiguration
        {
            Name = "   " + new string('A', 75),
            ShortDescription = " " + new string('B', 250) + " ",
            WebsiteLink = "https://example.org/play",
            DiscordLink = "https://user:pass@discord.gg/bad",
            ZaloLink = "http://insecure.zalo.me/abc",
            FacebookLink = "javascript:alert(1)",
            LogoUrl = "//evil.example.com/logo.png",
            AccentColor = "#1a2B3c",
            BackgroundColor = "#FFF",
            PanelColor = "#12345G",
            TextColor = "  #ABCDEF ",
        };

        var brand = WebsiteBrand.FromConfiguration(cfg);
        Assert.That(brand.Name, Is.EqualTo(new string('A', 60)));
        Assert.That(brand.ShortDescription, Is.EqualTo(new string('B', 200)));
        Assert.That(brand.WebsiteLink, Is.EqualTo("https://example.org/play"));
        Assert.That(brand.DiscordLink, Is.Empty);
        Assert.That(brand.ZaloLink, Is.Empty);
        Assert.That(brand.FacebookLink, Is.Empty);
        Assert.That(brand.LogoUrl, Is.Empty);
        Assert.That(brand.AccentColor, Is.EqualTo("#1a2B3c"));
        Assert.That(brand.BackgroundColor, Is.Empty);
        Assert.That(brand.PanelColor, Is.Empty);
        Assert.That(brand.TextColor, Is.EqualTo("#ABCDEF"));

        var validLogoRelative = WebsiteBrand.FromConfiguration(new GameNameConfiguration
        {
            Name = "  ",
            LogoUrl = "/images/brand.png",
            WebsiteLink = "https://mu.example.org/has\\backslash",
        });
        Assert.That(validLogoRelative.Name, Is.EqualTo(WebsiteBrand.DefaultName));
        Assert.That(validLogoRelative.LogoUrl, Is.EqualTo("/images/brand.png"));
        Assert.That(validLogoRelative.WebsiteLink, Is.Empty);
    }

    [Test]
    public void WebsitePlugIn_HasExpectedDefaultsRandomAdminPathAndLocalizedResources()
    {
        var plugIn = new WebsitePlugIn();
        Assert.That(typeof(WebsitePlugIn).GUID, Is.EqualTo(Guid.Parse("7A3E9C51-2D84-4B6F-9E07-51C8D2A4F6B3")));

        var propDefaults = new WebsiteConfiguration();
        Assert.That(propDefaults.AdminPath, Is.EqualTo("adminpanel"));
        Assert.That(propDefaults.Theme, Is.EqualTo(WebsiteTheme.Classic));
        Assert.That(propDefaults.ItemGuideEnabled, Is.True);
        Assert.That(propDefaults.RequireWebsiteLogin, Is.False);
        Assert.That(propDefaults.TrackerEnabled, Is.False);
        Assert.That(propDefaults.TrackerShowCharacterNames, Is.False);
        Assert.That(propDefaults.ClassGuideEnabled, Is.True);
        Assert.That(propDefaults.CombatGuideEnabled, Is.True);
        Assert.That(propDefaults.EventGuideEnabled, Is.True);
        Assert.That(propDefaults.PublishBannedCharacters, Is.False);

        var c1 = (WebsiteConfiguration)plugIn.CreateDefaultConfig();
        var c2 = (WebsiteConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(c1.AdminPath, Does.Match(@"^admin-[abcdefghijkmnpqrstuvwxyz23456789]{16}$"));
        Assert.That(c2.AdminPath, Is.Not.EqualTo(c1.AdminPath));

        var viCulture = CultureInfo.GetCultureInfo("vi");
        Assert.That(WebsiteThemeLabels.GetDisplayName(WebsiteTheme.Violet, CultureInfo.InvariantCulture), Is.EqualTo("Violet"));
        Assert.That(WebsiteThemeLabels.GetDisplayName(WebsiteTheme.Violet, viCulture), Does.Contain("Violet"));
        Assert.That(WebsiteBrandRes.Caption, Is.Not.EqualTo(WebsiteBrandRes.ResourceManager.GetString(nameof(WebsiteBrandRes.Caption), viCulture)));
        Assert.That(WebsiteThemeRes.Caption, Is.Not.EqualTo(WebsiteThemeRes.ResourceManager.GetString(nameof(WebsiteThemeRes.Caption), viCulture)));
        Assert.That(WebsiteServerPageRes.Description, Is.Not.EqualTo(WebsiteServerPageRes.ResourceManager.GetString(nameof(WebsiteServerPageRes.Description), viCulture)));
        Assert.That(WebsiteBrandLabels.AccentCaption, Is.Not.Empty);
        Assert.That(WebsiteThemeLabels.GlobalDescription, Is.Not.Empty);
        Assert.That(WebsiteServerPageLabels.ContentRoadmapEn, Is.Not.Empty);
    }

    [Test]
    public void FeaturePolicyMap_Gates22PlugInsAndUnbindsWeakly()
    {
        Assert.That(FeaturePolicyMap.Mappings, Has.Count.EqualTo(22));

        var gate = new TestFeatureGate("whitelabel-classic:whitelabel-client");
        Assert.That(FeaturePolicyMap.IsPlugInAllowed(typeof(WebsitePlugIn).GUID, gate), Is.True);
        Assert.That(FeaturePolicyMap.IsPlugInAllowed(typeof(GameNamePlugIn).GUID, gate), Is.True);
        Assert.That(FeaturePolicyMap.IsPlugInAllowed(typeof(BankTopUpPlugIn).GUID, gate), Is.False);

        var manager = new PlugInManager(null, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, new EmptyServiceProvider(), null);
        manager.RegisterPlugIn<IFeaturePlugIn, GameNamePlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, BankTopUpPlugIn>();
        manager.ActivatePlugIn<GameNamePlugIn>();
        manager.ActivatePlugIn<BankTopUpPlugIn>();
        using var sub = FeaturePolicyMap.Bind(manager, gate);
        var features = new FeaturePlugInContainer(manager);
        Assert.That(features.GetPlugIn<GameNamePlugIn>(), Is.Not.Null);
        Assert.That(features.GetPlugIn<BankTopUpPlugIn>(), Is.Null);

        sub.Dispose();
        sub.Dispose();
        Assert.That(features.GetPlugIn<BankTopUpPlugIn>(), Is.Not.Null);
    }

    [Test]
    public void HnmoSaveFolder_ResolvesRealmsAndMigratesLegacyIdempotently()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-save-test-" + Guid.NewGuid().ToString("N"));
        var legacyDir = Path.Combine(tempRoot, "server");
        Directory.CreateDirectory(legacyDir);

        try
        {
            var resolvedDefault = HnmoSaveFolder.ResolveStatePath("hnmo-state.json", null, tempRoot);
            var resolvedS9 = HnmoSaveFolder.ResolveStatePath("save/hnmo-state.json", "s9", tempRoot);
            var rootedCustom = Path.Combine(tempRoot, "custom.json");

            Assert.That(resolvedDefault, Is.EqualTo(Path.Combine(tempRoot, "save", "hnmo-state.json")));
            Assert.That(resolvedS9, Is.EqualTo(Path.Combine(tempRoot, "save", "s9", "hnmo-state.json")));
            Assert.That(HnmoSaveFolder.ResolveStatePath(rootedCustom, "arena", tempRoot), Is.EqualTo(rootedCustom));

            var saveFolder = new HnmoSaveFolder(Path.Combine(tempRoot, "save"), [legacyDir], tempRoot);
            Assert.That(saveFolder.MapPath("hnmo-state.json"), Is.EqualTo(resolvedDefault));
            Assert.That(HnmoSaveFolder.WorldsFileName, Is.EqualTo("hnmo-worlds.json"));
            Assert.That(HnmoSaveFolder.ArchivesDirectoryName, Is.EqualTo("archives"));

            var badLegacy = Path.Combine(legacyDir, "hnmo-state.json");
            File.WriteAllText(badLegacy, "{ not valid json");
            Assert.Catch<System.Text.Json.JsonException>(() => saveFolder.MoveOldStateFiles(null, DateTime.UtcNow));
            Assert.That(File.Exists(saveFolder.MarkerPath(null)), Is.False);

            File.WriteAllText(badLegacy, """{"legacySection":{"count":7},"existing":{"val":"old"}}""");
            Directory.CreateDirectory(Path.GetDirectoryName(resolvedDefault)!);
            File.WriteAllText(resolvedDefault, """{"existing":{"val":"keep"}}""");

            var archived = saveFolder.MoveOldStateFiles(null, new DateTime(2026, 12, 28, 7, 0, 0, DateTimeKind.Utc));
            Assert.That(archived, Has.Count.EqualTo(1));
            Assert.That(File.Exists(saveFolder.MarkerPath(null)), Is.True);
            Assert.That(File.Exists(Path.Combine(tempRoot, "save", "old", "server", "hnmo-state.json")), Is.True);
            Assert.That(saveFolder.MoveOldStateFiles(null, DateTime.UtcNow), Is.Empty);

            var merged = JsonNode.Parse(File.ReadAllText(resolvedDefault))!.AsObject();
            Assert.That(merged["legacySection"]?["count"]?.GetValue<int>(), Is.EqualTo(7));
            Assert.That(merged["existing"]?["val"]?.GetValue<string>(), Is.EqualTo("keep"));

            var retention = new HnmoStateRetentionPlugIn
            {
                Configuration = new HnmoStateRetentionConfiguration { FileName = resolvedDefault, ArchiveFinishedDataAfterDays = 45 },
            };
            Assert.That(typeof(HnmoStateRetentionPlugIn).GUID, Is.EqualTo(Guid.Parse("C4A7E219-8B35-4F1D-9E60-2A8D4C7F109B")));
            var updated = retention.RecordPass(new DateTime(2026, 12, 28, 7, 1, 0, DateTimeKind.Utc), 12);
            Assert.That(updated.LastArchivedAtUtc, Is.EqualTo(new DateTime(2026, 12, 28, 7, 1, 0, DateTimeKind.Utc)));
            Assert.That(updated.LastArchivedCount, Is.EqualTo(12));
            Assert.That(updated.TotalArchivedCount, Is.EqualTo(12));
            Assert.That(retention.ReadMetadata().LastArchivedCount, Is.EqualTo(12));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public void VietQr_BuildsSpecCompliantEmvCoPayloadAndCrc16()
    {
        Assert.That(VietQr.Crc16CcittFalse(Encoding.ASCII.GetBytes("123456789")), Is.EqualTo((ushort)0x29B1));
        Assert.That(VietQr.SanitizeAscii("  Nguyễn   Văn   Đạt — VIP  "), Is.EqualTo("Nguyen Van Dat VIP"));
        Assert.That(VietnameseBanks.CodeOf("970407"), Is.EqualTo("TCB"));
        Assert.That(VietnameseBanks.CodeOf("970436"), Is.EqualTo("VCB"));
        Assert.That(VietnameseBanks.NameOf("970407"), Is.EqualTo("Techcombank"));

        var dynamicQr = VietQr.BuildPayload("970407", "19031234567890", 50_000m, "Nguyễn Văn Đạt", "HNMOAB23CD");
        Assert.That(dynamicQr, Does.StartWith("00020101021238"));
        Assert.That(dynamicQr, Does.Contain("0010A000000727"));
        Assert.That(dynamicQr, Does.Contain("0208QRIBFTTA"));
        Assert.That(dynamicQr, Does.Contain("53037045405500005802VN"));
        Assert.That(dynamicQr, Does.Contain("5914Nguyen Van Dat"));
        Assert.That(dynamicQr, Does.Contain("62140810HNMOAB23CD"));

        var crcPrefix = dynamicQr[..^4];
        var expectedCrc = VietQr.Crc16CcittFalse(Encoding.ASCII.GetBytes(crcPrefix)).ToString("X4", CultureInfo.InvariantCulture);
        Assert.That(dynamicQr[^4..], Is.EqualTo(expectedCrc));

        var staticQr = VietQr.BuildPayload("970436", "0011001234567", 0m);
        Assert.That(staticQr, Does.StartWith("00020101021138"));
        Assert.That(staticQr, Does.Not.Contain("54"));
    }

    [Test]
    public void BankTopUpPendingStore_EnforcesDedupTicketHashesLimitsCodesInAndTransitions()
    {
        var plugIn = new BankTopUpPlugIn();
        Assert.That(typeof(BankTopUpPlugIn).GUID, Is.EqualTo(Guid.Parse("C4F1A7D2-3B8E-4E59-9A16-7D2E5B3C8F41")));
        Assert.That(plugIn, Is.InstanceOf<IDisabledByDefault>());
        var cfg = (BankTopUpConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(cfg.VndPerCoin, Is.EqualTo(100));
        Assert.That(cfg.MinimumVnd, Is.EqualTo(10_000));
        Assert.That(cfg.CoinType, Is.EqualTo(CashShopCoinType.WCoinC));
        Assert.That(cfg.TransferPrefix, Is.EqualTo("HNMO"));

        var store = new BankTopUpPendingStore(new InMemoryHnmoStateStore(), "mem");
        var t0 = new DateTime(2026, 12, 28, 7, 0, 0, DateTimeKind.Utc);
        var account = new BankTopUpAccount { Bin = "970407", Number = " 19031234 " };

        var (first, refusal1) = store.Create("alice", 50_000, 500, account, "hnmo", "raw-secret-ticket-1", t0);
        Assert.That(refusal1, Is.EqualTo(BankTopUpPendingStore.CreateRefusal.None));
        Assert.That(first, Is.Not.Null);
        Assert.That(first!.Code, Does.Match(@"^HNMO[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{6}$"));
        Assert.That(first.ExpiresUtc, Is.EqualTo(t0 + TimeSpan.FromHours(24)));
        Assert.That(first.IsOpen(t0.AddHours(1)), Is.True);
        Assert.That(first.IsOpen(t0.AddHours(24)), Is.False);
        Assert.That(first.TicketHashes, Has.Count.EqualTo(1));
        Assert.That(first.TicketHashes[0], Is.EqualTo(BankTopUpPendingStore.HashTicket("raw-secret-ticket-1")));
        Assert.That(first.TicketHashes[0], Does.Not.Contain("raw-secret"));
        Assert.That(first.Reference, Is.EqualTo($"topup:pending:{first.Id}"));

        for (var i = 2; i <= 7; i++)
        {
            var (dedup, _) = store.Create("ALICE", 50_000, 500, account, "HNMO", $"raw-ticket-{i}", t0.AddMinutes(i));
            Assert.That(dedup?.Id, Is.EqualTo(first.Id));
        }

        Assert.That(first.TicketHashes, Has.Count.EqualTo(5));
        Assert.That(store.ForTickets(["raw-secret-ticket-1"]), Has.Count.EqualTo(1));

        Assert.That(store.Create("alice", 100_000, 1000, account, "HNMO", string.Empty, t0).TopUp, Is.Not.Null);
        Assert.That(store.Create("alice", 200_000, 2000, account, "HNMO", string.Empty, t0).TopUp, Is.Not.Null);
        var (fourth, refusal4) = store.Create("alice", 300_000, 3000, account, "HNMO", string.Empty, t0);
        Assert.That(fourth, Is.Null);
        Assert.That(refusal4, Is.EqualTo(BankTopUpPendingStore.CreateRefusal.TooManyForAccount));

        var extracted = BankTopUpPendingStore.CodesIn($"Chuyen tien hnmo.{first.Code[4..]} va HNMO-{first.Code[4..]} va hnmo_ZXCV23", "hnmo").ToList();
        Assert.That(extracted, Is.EqualTo(new[] { first.Code, "HNMOZXCV23" }));

        var rejected = store.Finish(first.Id, BankTopUpPendingStatus.Rejected, "admin", null, t0.AddMinutes(5));
        Assert.That(rejected, Is.EqualTo(BankTopUpPendingStatus.Rejected));

        var credited = store.Finish(first.Id, BankTopUpPendingStatus.Credited, "casso", 50_000, t0.AddMinutes(6), "casso-tx-1");
        Assert.That(credited, Is.EqualTo(BankTopUpPendingStatus.Credited));
        Assert.That(store.Finish(first.Id, BankTopUpPendingStatus.Rejected, "retry", null, t0.AddMinutes(7)), Is.Null);
        Assert.That(store.Find(first.Id)?.TransactionReference, Is.EqualTo("casso-tx-1"));

        store.RecordReceipt(new BankTopUpTransferReceipt { Reference = "casso-tx-1", Provider = "Casso", AmountVnd = 50_000, Code = first.Code, ReceivedUtc = t0.AddMinutes(6) });
        Assert.That(store.FindReceipt("other", "casso-tx-1")?.Provider, Is.EqualTo("Casso"));
        Assert.That(store.FindRecentCrossProviderMatch("SePay", 50_000, t0.AddMinutes(10), first.Code)?.Reference, Is.EqualTo("casso-tx-1"));

        var parked = store.ParkTransfer(new BankTopUpParkedTransfer { Provider = "SePay", TransactionReference = "sepay-99", AmountVnd = 50_000, Message = "no code", ReceivedUtc = t0.AddMinutes(11) });
        Assert.That(store.FindParked(parked.Id), Is.Not.Null);
        Assert.That(store.ResolveParked(parked.Id, "admin", "alice", 500, t0.AddMinutes(12)), Is.True);
        Assert.That(store.DismissParked(parked.Id, "admin", t0.AddMinutes(13)), Is.False);
    }

    [Test]
    public void OfflineTradeEngine_MatchesExact13VectorOrderAndExpiryRules()
    {
        Assert.That(typeof(OfflineTradePlugIn).GUID, Is.EqualTo(Guid.Parse("6C9D4A10-8F3B-4B7E-A2D5-91E40C8A7F12")));
        Assert.That(typeof(OfflineTradeChatCommandPlugIn).GUID, Is.EqualTo(Guid.Parse("2D71F48B-E3A9-4920-B4E1-6A9C38F0D1B4")));
        Assert.That(new OfflineTradePlugIn(), Is.InstanceOf<IDisabledByDefault>());

        var cfg = new OfflineTradeConfiguration
        {
            SafeZoneOnly = true,
            MinimumLevel = 6,
            AllowCoinCurrencies = false,
            OpenFeeZen = 50_000,
            MaxDurationHours = 48,
            StopWhenSoldOut = true,
            AllowedMapNumbers = [0, 2, 3, 79],
        };

        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, false, false, false, false, false, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.Disabled));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, false, true, false, false, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.NoCharacterSelected));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, false, true, false, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.NotAlive));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, true, true, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.InMiniGame));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, true, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.AlreadyOffline));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, false, 0, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.StoreNotOpen));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 0, true, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.StoreEmpty));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 2, false, 0, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.NotInSafeZone));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 4, 1, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.MapNotAllowed));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 0, 5, false, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.LevelTooLow));
        Assert.That(OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 0, 100, true, 0).Reason, Is.EqualTo(OfflineTradeDenialReason.CoinCurrenciesNotAllowed));

        var zenDenied = OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 3, true, 0, 80, false, 49_999);
        Assert.That(zenDenied.Allowed, Is.False);
        Assert.That(zenDenied.Reason, Is.EqualTo(OfflineTradeDenialReason.NotEnoughZen));
        Assert.That(zenDenied.FeeZen, Is.EqualTo(50_000));

        cfg.AllowCoinCurrencies = true;
        var ok = OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 3, true, 0, 80, true, 50_000);
        Assert.That(ok.Allowed, Is.True);
        Assert.That(ok.Reason, Is.EqualTo(OfflineTradeDenialReason.None));
        Assert.That(ok.FeeZen, Is.EqualTo(50_000));
        Assert.That(ok.MaxDurationHours, Is.EqualTo(48));
        Assert.That(ok.StopWhenSoldOut, Is.True);

        var start = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(47.99), 48), Is.False);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(48.0), 48), Is.True);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(999.0), 0), Is.False);
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class TestFeatureGate(params string[] allowed) : IHubFeatureGate
    {
        private readonly HashSet<string> _allowed = new(allowed, StringComparer.Ordinal);

        public bool IsAllowed(string feature) => this._allowed.Contains(feature);
    }

    private sealed class InMemoryHnmoStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = next;
            return next;
        }
    }
}

/// <summary>Integration tests for Group 5 admin operations.</summary>
[TestFixture]
internal sealed class Group5AdminOperationsTests : GameContextTestBase
{
    [Test]
    public async Task CashShopCoinGrantsAdminOperation_AppliesPendingGrantsAndRefreshesOpenShopAsync()
    {
        var op = new CashShopCoinGrantsAdminOperationPlugIn();
        Assert.That(typeof(CashShopCoinGrantsAdminOperationPlugIn).GUID, Is.EqualTo(Guid.Parse("5C8E3A61-0B7F-4D92-A4E6-19F2C7B83D05")));
        Assert.That(op.Key, Is.EqualTo("cash_shop_apply_grants"));
        Assert.That(op.Operation.MinimumRole, Is.EqualTo("Operator"));
        Assert.That(op.Operation.ReadOnly, Is.False);
        Assert.That(op.Operation.Destructive, Is.False);
        Assert.That(op.Operation.Idempotent, Is.True);

        var player = new Player(this.Game, new PlayerViews());
        await this.EnterAsync(player, "CashHero").ConfigureAwait(false);
        player.Account!.LoginName = "alice";

        var grant = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.CashShopCoinGrant>();
        grant.AccountId = player.Account.GetId();
        grant.CoinType = CashShopCoinType.WCoinC;
        grant.Amount = 250;
        grant.Reference = "topup:pending:test-1";
        grant.Reason = "test";
        grant.CreatedAt = DateTime.UtcNow;
        grant.AppliedAt = null;

        var cashShop = new CashShopActions();
        await cashShop.OpenAsync(player).ConfigureAwait(false);

        var args = new JsonObject { ["loginName"] = "ALICE" };
        var preview = await op.PreviewAsync(this.Game, args, default).ConfigureAwait(false);
        Assert.That(preview["loginName"]?.GetValue<string>(), Is.EqualTo("alice"));
        Assert.That(preview["characterName"]?.GetValue<string>(), Is.EqualTo("CashHero"));

        var result = await op.ExecuteAsync(this.Game, args, preview, default).ConfigureAwait(false);
        Assert.That(result["loginName"]?.GetValue<string>(), Is.EqualTo("alice"));
        Assert.That(result["wCoinC"]?.GetValue<int>(), Is.EqualTo(250));
        Assert.That(player.Account.WCoinC, Is.EqualTo(250));

        Assert.ThrowsAsync<ArgumentException>(async () => await op.PreviewAsync(this.Game, new JsonObject { ["loginName"] = "missing" }, default).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentException>(async () => await op.PreviewAsync(this.Game, new JsonObject { ["loginName"] = "toolonglogin1" }, default).ConfigureAwait(false));
    }
}
