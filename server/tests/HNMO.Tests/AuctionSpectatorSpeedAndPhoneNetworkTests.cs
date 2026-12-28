// <copyright file="AuctionSpectatorSpeedAndPhoneNetworkTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;
using NUnit.Framework;

/// <summary>
/// Behavioral tests for auction contracts, the auction chat command, spectator session management,
/// test-mode speed policy gaps, and phone-play network resolution.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AuctionSpectatorSpeedAndPhoneNetworkTests
{
    [SetUp]
    public void SetUp()
    {
        AuctionStoreRegistry.ResetForTests();
    }

    [TearDown]
    public void TearDown()
    {
        AuctionStoreRegistry.ResetForTests();
    }

    // -------------------------------------------------------------------------
    // 1. ItemAuctionContracts (AuctionMath, registries)
    // -------------------------------------------------------------------------

    /// <summary>Minimum bid uses StartPrice when there are no bids and enforces at least 1.</summary>
    [TestCase(0, 1)]
    [TestCase(-50, 1)]
    [TestCase(1, 1)]
    [TestCase(500, 500)]
    public void ComputeRequiredMinimumBid_NoBids_UsesAtLeastStartPrice(int startPrice, int expected)
    {
        var auction = new AuctionRecord { BidCount = 0, StartPrice = startPrice, CurrentBid = 0 };
        Assert.That(AuctionMath.ComputeRequiredMinimumBid(auction, 100, 10), Is.EqualTo(expected));
    }

    /// <summary>Minimum bid picks the larger of absolute step and rounded-up percentage step, clamping at int.MaxValue.</summary>
    [Test]
    public void ComputeRequiredMinimumBid_WithBids_ChoosesMaxStepAndClampsOverflow()
    {
        var absWins = new AuctionRecord { BidCount = 1, CurrentBid = 100 };
        Assert.That(AuctionMath.ComputeRequiredMinimumBid(absWins, minStepAbsolute: 50, minStepPercent: 10), Is.EqualTo(150));

        var pctWins = new AuctionRecord { BidCount = 2, CurrentBid = 1001 };
        // Ceiling(1001 * 0.10) = 101 > 50
        Assert.That(AuctionMath.ComputeRequiredMinimumBid(pctWins, minStepAbsolute: 50, minStepPercent: 10), Is.EqualTo(1102));

        var zeroSteps = new AuctionRecord { BidCount = 1, CurrentBid = 100 };
        Assert.That(AuctionMath.ComputeRequiredMinimumBid(zeroSteps, minStepAbsolute: 0, minStepPercent: 0), Is.EqualTo(101));

        var nearMax = new AuctionRecord { BidCount = 1, CurrentBid = int.MaxValue - 5 };
        Assert.That(AuctionMath.ComputeRequiredMinimumBid(nearMax, minStepAbsolute: 100, minStepPercent: 5), Is.EqualTo(int.MaxValue));

        Assert.Throws<ArgumentNullException>(() => AuctionMath.ComputeRequiredMinimumBid(null!, 1, 1));
    }

    /// <summary>Net proceeds clamps fee to [0, 50], treats NaN as 0%, floors fee, and returns at least 1.</summary>
    [TestCase(1000, 0, 1000)]
    [TestCase(1000, -10, 1000)]
    [TestCase(1000, 10, 900)]
    [TestCase(1000, 95, 500)]
    [TestCase(1000, double.NaN, 1000)]
    [TestCase(1000, double.PositiveInfinity, 500)]
    [TestCase(1000, double.NegativeInfinity, 1000)]
    [TestCase(99, 10, 90)] // floor(9.9) = 9
    [TestCase(1, 50, 1)]
    [TestCase(0, 10, 1)]
    public void ComputeNetProceeds_ClampsFeeAndHandlesNaN(int gross, double feePercent, int expected)
    {
        Assert.That(AuctionMath.ComputeNetProceeds(gross, feePercent), Is.EqualTo(expected));
    }

    /// <summary>AuctionAccountGuardRegistry checks all guards, stops on first match, and resets cleanly.</summary>
    [Test]
    public async Task AuctionAccountGuardRegistry_EvaluatesAndResetsAsync()
    {
        Assert.Throws<ArgumentNullException>(() => AuctionAccountGuardRegistry.Register(null!));
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("alice").ConfigureAwait(false), Is.False);

        var secondCalled = false;
        AuctionAccountGuardRegistry.Register((login, _) => Task.FromResult(login == "alice"));
        AuctionAccountGuardRegistry.Register((_, _) =>
        {
            secondCalled = true;
            return Task.FromResult(false);
        });

        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("alice").ConfigureAwait(false), Is.True);
        Assert.That(secondCalled, Is.False);

        AuctionAccountGuardRegistry.ResetForTests();
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("alice").ConfigureAwait(false), Is.False);
    }

    /// <summary>AuctionStoreRegistry stores the active store and wires its deletion guard.</summary>
    [Test]
    public async Task AuctionStoreRegistry_ConfigureAndResetAsync()
    {
        Assert.Throws<ArgumentNullException>(() => AuctionStoreRegistry.Configure(null!));
        Assert.That(AuctionStoreRegistry.Current, Is.Null);

        var store = new Mock<IAuctionStore>();
        store.Setup(s => s.HasOpenExposureForAccountAsync("bob", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        AuctionStoreRegistry.Configure(store.Object);

        Assert.That(AuctionStoreRegistry.Current, Is.SameAs(store.Object));
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("bob").ConfigureAwait(false), Is.True);

        AuctionStoreRegistry.ResetForTests();
        Assert.That(AuctionStoreRegistry.Current, Is.Null);
        Assert.That(await AuctionAccountGuardRegistry.HasOpenExposureAsync("bob").ConfigureAwait(false), Is.False);
    }

    // -------------------------------------------------------------------------
    // 2. AuctionChatCommandPlugIn
    // -------------------------------------------------------------------------

    /// <summary>When ItemAuctionPlugIn is missing, /auction reports disabled in English and Vietnamese.</summary>
    [TestCase("en", "Item Auction is currently disabled.")]
    [TestCase("vi", "Đấu giá vật phẩm hiện đang tắt.")]
    public async Task AuctionChatCommand_WhenPlugInDisabled_ReportsLocalizedMessageAsync(string lang, string expected)
    {
        var messages = new List<string>();
        var player = await CreateCommandPlayerAsync(lang, messages).ConfigureAwait(false);
        player.GameContext.PlugInManager.DeactivatePlugIn(typeof(ItemAuctionPlugIn));
        var command = new AuctionChatCommandPlugIn();

        await command.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);

        Assert.That(messages, Is.EqualTo(new[] { expected }));
    }

    /// <summary>Invalid sell, bid, cancel, and unknown actions return localized usage messages.</summary>
    [TestCase("en", "/auction sell badslot zen 100", "Usage: /auction sell")]
    [TestCase("en", "/auction sell 12 badcoin 100", "Usage: /auction sell")]
    [TestCase("vi", "/auction sell 12 badcoin 100", "Cú pháp: /auction sell")]
    [TestCase("en", "/auction bid abc notanumber", "Usage: /auction bid")]
    [TestCase("vi", "/auction bid abc notanumber", "Cú pháp: /auction bid")]
    [TestCase("en", "/auction cancel", "Usage: /auction cancel")]
    [TestCase("vi", "/auction cancel", "Cú pháp: /auction cancel")]
    [TestCase("en", "/auction unknown", "Usage: /auction list")]
    [TestCase("vi", "/auction unknown", "Cú pháp: /auction list")]
    public async Task AuctionChatCommand_InvalidArgs_ReportsUsageAsync(string lang, string rawCommand, string expectedPrefix)
    {
        var messages = new List<string>();
        var player = await CreateCommandPlayerAsync(lang, messages).ConfigureAwait(false);
        player.GameContext.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ItemAuctionPlugIn>();
        var command = new AuctionChatCommandPlugIn();

        await command.HandleCommandAsync(player, rawCommand).ConfigureAwait(false);

        Assert.That(messages, Has.Count.EqualTo(1));
        Assert.That(messages[0], Does.StartWith(expectedPrefix));
    }

    /// <summary>/auction list reports empty when none exist, and formats active items in English and Vietnamese.</summary>
    [TestCase("en", "No active auctions right now.", "Iron Sword", "next >=")]
    [TestCase("vi", "Hiện chưa có phiên đấu giá nào.", "Kiếm Sắt", "tiếp >=")]
    public async Task AuctionChatCommand_List_FormatsEmptyAndActiveAuctionsAsync(string lang, string emptyText, string expectedItemName, string expectedNextLabel)
    {
        var messages = new List<string>();
        var player = await CreateCommandPlayerAsync(lang, messages).ConfigureAwait(false);
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn { StoreOverride = store, Configuration = new AuctionConfiguration { MinBidStepAbsolute = 50, MinBidStepPercent = 10 } };
        AuctionStoreRegistry.Configure(store);
        player.GameContext.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ItemAuctionPlugIn>();
        player.GameContext.FeaturePlugIns.GetPlugIn<ItemAuctionPlugIn>()!.Configuration = plugIn.Configuration;
        player.GameContext.FeaturePlugIns.GetPlugIn<ItemAuctionPlugIn>()!.StoreOverride = store;

        var command = new AuctionChatCommandPlugIn();
        await command.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);
        Assert.That(messages, Is.EqualTo(new[] { emptyText }));

        messages.Clear();
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = "a1",
                SellerLogin = "seller1",
                SellerCharacter = "Seller",
                Item = new AuctionItemDto { NameEn = "Iron Sword", NameVi = "Kiếm Sắt", Serial = Guid.NewGuid(), StorageId = Guid.NewGuid() },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CurrentBid = 1000,
                BidCount = 0,
                CreatedAtUtc = DateTime.UtcNow,
                EndsAtUtc = DateTime.UtcNow.AddMinutes(30),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 5).ConfigureAwait(false);

        await command.HandleCommandAsync(player, "/auction list").ConfigureAwait(false);

        Assert.That(messages, Has.Count.EqualTo(1));
        Assert.That(messages[0], Does.Contain("[a1]"));
        Assert.That(messages[0], Does.Contain(expectedItemName));
        Assert.That(messages[0], Does.Contain(expectedNextLabel));
    }

    // -------------------------------------------------------------------------
    // 3. SpectatorWorldObserver (SpectatorSessionManager)
    // -------------------------------------------------------------------------

    /// <summary>TryExtractPacketHeader validates C1/C2 exact length and rejects encrypted or malformed frames.</summary>
    [Test]
    public void TryExtractPacketHeader_ValidatesFrameHeadersAndLengths()
    {
        Assert.That(SpectatorSessionManager.TryExtractPacketHeader([0xC1, 0x04, 0x12, 0x05], out var code1, out var sub1), Is.True);
        Assert.That((code1, sub1), Is.EqualTo(((byte)0x12, (byte?)0x05)));

        Assert.That(SpectatorSessionManager.TryExtractPacketHeader([0xC1, 0x03, 0x20], out var codeShort, out var subShort), Is.True);
        Assert.That((codeShort, subShort), Is.EqualTo(((byte)0x20, (byte?)null)));

        Assert.That(SpectatorSessionManager.TryExtractPacketHeader([0xC2, 0x00, 0x05, 0xF1, 0x01], out var code2, out var sub2), Is.True);
        Assert.That((code2, sub2), Is.EqualTo(((byte)0xF1, (byte?)0x01)));

        // Encrypted headers rejected.
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC3, 0x04, 0x12, 0x05], out _), Is.False);
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC4, 0x00, 0x05, 0xF1, 0x01], out _), Is.False);

        // Truncated or coalesced frames rejected.
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x05, 0x12, 0x05], out _), Is.False);
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x03, 0x12, 0x05], out _), Is.False);
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x02], out _), Is.False);
        Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC2, 0x00, 0x03], out _), Is.False);
    }

    /// <summary>TryJoin enforces feature gate, config disabled, invalid inputs, and all season keys.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void SpectatorSessionManager_EnforcesValidationAndSeasonRealms(string realm)
    {
        var denied = new SpectatorSessionManager(isFeatureAllowed: () => false);
        Assert.That(denied.TryJoin(realm, "viewer", "Hero").ErrorCode, Is.EqualTo(LiveErrorCodes.FeatureNotLicensed));

        var disabled = new SpectatorSessionManager(configProvider: () => new LiveViewConfig { Enabled = false }, isFeatureAllowed: () => true);
        Assert.That(disabled.TryJoin(realm, "viewer", "Hero").ErrorCode, Is.EqualTo(LiveErrorCodes.LiveViewDisabled));

        var mgr = new SpectatorSessionManager(maxPerCharacter: 2, maxPerRealm: 5, isFeatureAllowed: () => true);
        Assert.That(mgr.TryJoin("invalid", "viewer", "Hero").ErrorCode, Is.EqualTo(LiveErrorCodes.InvalidRequest));
        Assert.That(mgr.TryJoin(realm, " ", "Hero").ErrorCode, Is.EqualTo(LiveErrorCodes.InvalidRequest));
        Assert.That(mgr.TryJoin(realm, "viewer", string.Empty).ErrorCode, Is.EqualTo(LiveErrorCodes.InvalidRequest));

        var joined = mgr.TryJoin(realm, "viewer", "Hero");
        Assert.That(joined.Accepted, Is.True);
        Assert.That(mgr.CountForRealm(realm), Is.EqualTo(1));
        Assert.That(mgr.CountForCharacter(realm, "Hero"), Is.EqualTo(1));

        // Double dispose is idempotent.
        joined.Session!.Dispose();
        joined.Session.Dispose();
        Assert.That(joined.Session.IsClosed, Is.True);
        Assert.That(mgr.CountForRealm(realm), Is.EqualTo(0));
    }

    /// <summary>Expiration prunes old sessions, and concurrent joins respect the per-realm cap strictly.</summary>
    [Test]
    public void SpectatorSessionManager_ExpiresAndEnforcesLimitsConcurrently()
    {
        var t0 = new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);
        var mgr = new SpectatorSessionManager(
            maxPerCharacter: 2,
            maxPerRealm: 3,
            maxDuration: TimeSpan.FromMinutes(2),
            isFeatureAllowed: () => true);

        var s1 = mgr.TryJoin("s6", "v1", "Hero1", t0);
        Assert.That(s1.Accepted, Is.True);
        Assert.That(s1.Session!.IsExpired(t0.AddMinutes(1)), Is.False);
        Assert.That(s1.Session.IsExpired(t0.AddMinutes(2)), Is.True);
        Assert.That(mgr.PruneExpired(t0.AddMinutes(2)), Is.EqualTo(1));
        Assert.That(s1.Session.IsClosed, Is.True);

        var accepted = 0;
        Parallel.For(0, 16, i =>
        {
            if (mgr.TryJoin("s6", $"user{i}", $"Hero{i}", t0).Accepted)
            {
                Interlocked.Increment(ref accepted);
            }
        });

        Assert.That(accepted, Is.EqualTo(3));
        Assert.That(mgr.CountForRealm("s6", t0), Is.EqualTo(3));
    }

    // -------------------------------------------------------------------------
    // 4. TestModeSpeedPolicy (gaps beyond TestModeSpeedPolicyTests)
    // -------------------------------------------------------------------------

    /// <summary>RecordUse, HasUsedSpeedUp, and KeepUsed propagate across test accounts only when Test mode is on.</summary>
    [Test]
    public void TestModeSpeedController_RecordUseAndKeepUsedBehavior()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 28, 1, 0, 0, TimeSpan.Zero));
        var controller = new TestModeSpeedController(login => login == "customtest", clock);

        // Ignored when Test mode is off.
        controller.RecordUse("test0", 5, true, "en", "vi");
        Assert.That(controller.HasUsedSpeedUp("test0"), Is.False);

        controller.ConfigureTestMode(true);
        Assert.That(controller.HasUsedSpeedUp("test0"), Is.False);
        Assert.That(controller.HasUsedSpeedUp("test1"), Is.False);

        // KeepUsed does nothing before any use occurs.
        controller.KeepUsed(["former"]);
        Assert.That(controller.HasUsedSpeedUp("former"), Is.False);

        controller.RecordUse("test0", 10, true, "Used speed", "Đã dùng tăng tốc");
        Assert.Multiple(() =>
        {
            Assert.That(controller.HasUsedSpeedUp("test0"), Is.True);
            Assert.That(controller.HasUsedSpeedUp("test1"), Is.True);
            Assert.That(controller.HasUsedSpeedUp("customtest"), Is.True);
            Assert.That(controller.HasUsedSpeedUp("realplayer"), Is.False);
            Assert.That(controller.HasUsedSpeedUp(" "), Is.False);
        });

        controller.KeepUsed(["former"]);
        Assert.That(controller.HasUsedSpeedUp("former"), Is.True);
    }

    /// <summary>Blocked usage audit entries are deduplicated within 5 seconds and capped at MaxAuditEntries newest-first.</summary>
    [Test]
    public void TestModeSpeedController_DeduplicatesBlockedAuditAndCapsBuffer()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 28, 2, 0, 0, TimeSpan.Zero));
        var controller = new TestModeSpeedController(_ => false, clock);
        controller.ConfigureTestMode(true);

        // Deduplicated within 5 seconds.
        Assert.That(controller.EvaluatePlayer("real1", isOnHostComputer: true, logIfBlocked: true).BlockReason, Is.EqualTo("real_account"));
        clock.Advance(TimeSpan.FromSeconds(4));
        controller.EvaluatePlayer("real1", isOnHostComputer: true, logIfBlocked: true);
        Assert.That(controller.GetAuditEntries(), Has.Count.EqualTo(1));

        // Logged again after 5 seconds.
        clock.Advance(TimeSpan.FromSeconds(1));
        controller.EvaluatePlayer("real1", isOnHostComputer: true, logIfBlocked: true);
        Assert.That(controller.GetAuditEntries(), Has.Count.EqualTo(2));

        // Ring buffer caps at MaxAuditEntries (100) newest-first.
        for (var i = 0; i < 120; i++)
        {
            controller.RecordUse($"test{i}", 2, false, $"entry-{i}", $"muc-{i}");
        }

        var entries = controller.GetAuditEntries();
        Assert.That(entries, Has.Count.EqualTo(TestModeSpeedController.MaxAuditEntries));
        Assert.That(entries[0].Details, Is.EqualTo("entry-119"));
        Assert.That(entries[^1].Details, Is.EqualTo("entry-20"));
    }

    /// <summary>Seeded test login matching is case-sensitive, and concurrent updates/evaluations remain safe.</summary>
    [Test]
    public void TestModeSpeedController_SeededCaseSensitivityAndConcurrency()
    {
        var controller = new TestModeSpeedController(_ => false);
        controller.ConfigureTestMode(true);

        Assert.That(controller.IsEligibleTestAccount("test0"), Is.True);
        Assert.That(controller.IsEligibleTestAccount("TEST0"), Is.False);

        Parallel.For(0, 50, i =>
        {
            var mult = (i % 5 == 0) ? 1 : 2 + (i % 99);
            controller.TryUpdate(mult, i % 2 == 0, isHostCaller: true, actor: "host", out _);
            _ = controller.EvaluatePlayer("test0", isOnHostComputer: true);
            _ = controller.GetSnapshot();
        });

        Assert.That(TestModeSpeedController.IsValidMultiplier(controller.GetSnapshot().SpeedMultiplier), Is.True);
    }

    // -------------------------------------------------------------------------
    // 5. PhonePlayNetwork
    // -------------------------------------------------------------------------

    /// <summary>ChooseHomeNetworkAddress filters VPN/tunnel/link-local/loopback/Tailscale and prefers physical router home cards.</summary>
    [Test]
    public void ChooseHomeNetworkAddress_FiltersPrivateAndPrefersPhysicalHomeRouter()
    {
        Assert.Throws<ArgumentNullException>(() => PhonePlayNetwork.ChooseHomeNetworkAddress(null!));

        var cards = new[]
        {
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Loopback, "Loopback", NetworkInterfaceType.Ethernet, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("169.254.1.2"), "LinkLocal", NetworkInterfaceType.Ethernet, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("100.80.1.2"), "Tailscale", NetworkInterfaceType.Ethernet, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("192.168.56.1"), "VirtualBox Host-Only", NetworkInterfaceType.Ethernet, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("10.8.0.2"), "WireGuard VPN", NetworkInterfaceType.Ethernet, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("192.168.1.90"), "PPP Tunnel", NetworkInterfaceType.Ppp, true),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("198.51.100.10"), "Ethernet Public", NetworkInterfaceType.Ethernet, false),
            new PhonePlayNetwork.HomeNetworkCard(IPAddress.Parse("192.168.1.50"), "Wi-Fi", NetworkInterfaceType.Wireless80211, true),
        };

        Assert.That(PhonePlayNetwork.ChooseHomeNetworkAddress(cards), Is.EqualTo(IPAddress.Parse("192.168.1.50")));

        // Virtual cards are deprioritized behind physical cards, but returned if nothing else exists.
        Assert.That(PhonePlayNetwork.ChooseHomeNetworkAddress(cards.Take(6)), Is.EqualTo(IPAddress.Parse("192.168.56.1")));

        var onlyFiltered = cards.Where(c => !c.Name.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)).Take(5);
        Assert.That(PhonePlayNetwork.ChooseHomeNetworkAddress(onlyFiltered), Is.Null);
    }

    /// <summary>IsLoopbackOrUnspecifiedHost recognizes empty, localhost, loopback, unspecified, and IPv4-mapped loopback.</summary>
    [TestCase(null, true)]
    [TestCase("", true)]
    [TestCase("localhost", true)]
    [TestCase("sub.localhost.", true)]
    [TestCase("127.0.0.1", true)]
    [TestCase("::1", true)]
    [TestCase("0.0.0.0", true)]
    [TestCase("::", true)]
    [TestCase("::ffff:127.0.0.1", true)]
    [TestCase("http://127.0.0.1:8080/", true)]
    [TestCase("play.example.com", false)]
    [TestCase("http://192.168.1.10:8080/", false)]
    public void IsLoopbackOrUnspecifiedHost_ClassifiesCorrectly(string? host, bool expected)
    {
        Assert.That(PhonePlayNetwork.IsLoopbackOrUnspecifiedHost(host), Is.EqualTo(expected));
    }

    /// <summary>TryCreateAddressUrl and TryValidateHttpUrl enforce port, IP, scheme, credential, and whitespace rules.</summary>
    [Test]
    public void UrlHelpers_ValidateAndFormatAddresses()
    {
        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("192.168.1.20", 80, out var port80), Is.True);
        Assert.That(port80, Is.EqualTo("http://192.168.1.20/"));

        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("2001:db8::1", 8080, out var ipv6), Is.True);
        Assert.That(ipv6, Is.EqualTo("http://[2001:db8::1]:8080/"));

        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("::ffff:192.168.1.20", 8080, out var mapped), Is.True);
        Assert.That(mapped, Is.EqualTo("http://192.168.1.20:8080/"));

        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("127.0.0.1", 8080, out _), Is.False);
        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("192.168.1.20", 0, out _), Is.False);
        Assert.That(PhonePlayNetwork.TryCreateAddressUrl("192.168.1.20", 65536, out _), Is.False);

        Assert.That(PhonePlayNetwork.TryValidateHttpUrl("https://play.example.com/game", out var okUrl), Is.True);
        Assert.That(okUrl, Is.EqualTo("https://play.example.com/game"));
        Assert.That(PhonePlayNetwork.TryValidateHttpUrl("ftp://play.example.com/", out _), Is.False);
        Assert.That(PhonePlayNetwork.TryValidateHttpUrl("https://user:pass@play.example.com/", out _), Is.False);
        Assert.That(PhonePlayNetwork.TryValidateHttpUrl("https://play.example.com/a b", out _), Is.False);
    }

    /// <summary>ResolveHostProfilePhoneReach respects disabled flag, tunnel priority, public validation, and loopback fallback.</summary>
    [Test]
    public void ResolveHostProfilePhoneReach_CoversAllBranches()
    {
        var disabled = PhonePlayNetwork.ResolveHostProfilePhoneReach("play.example.com", null, true, 8080, false, false, false);
        Assert.That((disabled.Targets.Count, disabled.EmptyReason), Is.EqualTo((0, PhonePlayNetwork.EmptyReasonPhonePlayDisabled)));

        var tunnel = PhonePlayNetwork.ResolveHostProfilePhoneReach("play.example.com", "https://tunnel.example.com", true, 8080, true, false, false);
        Assert.That(tunnel.Targets.Single(), Is.EqualTo(new PhonePlayNetwork.PhonePlayTarget(PhonePlayNetwork.TunnelKind, "https://tunnel.example.com/")));

        var badPublic = PhonePlayNetwork.ResolveHostProfilePhoneReach("bad host@example.com", null, false, 8080, true, false, false);
        Assert.That((badPublic.Targets.Count, badPublic.EmptyReason), Is.EqualTo((0, PhonePlayNetwork.EmptyReasonInvalidPublicAddress)));

        var publicIpv6 = PhonePlayNetwork.ResolveHostProfilePhoneReach("2001:db8::5", null, false, 0, true, false, false);
        Assert.That(publicIpv6.Targets.Single(), Is.EqualTo(new PhonePlayNetwork.PhonePlayTarget(PhonePlayNetwork.PublicKind, "http://[2001:db8::5]:8080/")));

        var hiddenTs = PhonePlayNetwork.ResolveHostProfilePhoneReach(
            "127.0.0.1",
            null,
            false,
            8080,
            true,
            showTailscaleToPlayers: false,
            isTailscaleAllowed: true,
            findHomeAddress: () => "192.168.1.40",
            findTailscaleAddress: () => "100.70.1.5");
        Assert.Multiple(() =>
        {
            Assert.That(hiddenTs.UsedLoopbackFallback, Is.True);
            Assert.That(hiddenTs.HasHiddenTailscale, Is.True);
            Assert.That(hiddenTs.Targets.Single().Kind, Is.EqualTo(PhonePlayNetwork.HomeKind));
        });

        var noneFound = PhonePlayNetwork.ResolveHostProfilePhoneReach(
            "localhost",
            null,
            false,
            8080,
            true,
            showTailscaleToPlayers: true,
            isTailscaleAllowed: false,
            findHomeAddress: () => null,
            findTailscaleAddress: () => "100.70.1.5");
        Assert.Multiple(() =>
        {
            Assert.That(noneFound.Targets, Is.Empty);
            Assert.That(noneFound.EmptyReason, Is.EqualTo(PhonePlayNetwork.EmptyReasonNoUsableFallback));
            Assert.That(noneFound.HasHiddenTailscale, Is.False);
        });
    }

    private static async Task<Player> CreateCommandPlayerAsync(string twoLetterLang, List<string> messages)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Culture = new CultureInfo(twoLetterLang);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((msg, _) => messages.Add(msg))
            .Returns(ValueTask.CompletedTask);
        return player;
    }

    private sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }
}
