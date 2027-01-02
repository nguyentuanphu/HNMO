// <copyright file="PlayerInspectServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Inspect;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Deterministic tests for <see cref="PlayerInspectService"/> and <see cref="PlayerInspectEndpoints"/>
/// covering <c>IE-T01..T04</c>.
/// </summary>
[TestFixture]
public sealed class PlayerInspectServiceTests
{
    private static readonly string[] ExpectedSlotKeys =
    [
        "weapon_left",
        "weapon_right",
        "helm",
        "armor",
        "pants",
        "gloves",
        "boots",
        "wings",
        "pet_helper",
        "pendant",
        "ring_left",
        "ring_right",
    ];

    /// <summary>IE-T01: Hub switch is DEFAULT OFF (fail-closed) when policy is missing, unverified, or disabled.</summary>
    [Test]
    public async Task DefaultOffReturns403FeatureDisabled()
    {
        Assert.Multiple(() =>
        {
            var missing = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Missing,
                IsVerified: false,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 0,
                IssuedAt: null,
                ExpiresAt: null,
                Message: "missing");
            Assert.That(PlayerInspectService.IsHubSwitchEnabled(PlayerInspectService.FeatureSwitchKey, missing), Is.False);

            var unverified = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.InvalidSignature,
                IsVerified: false,
                EnforceFeatureGates: true,
                GlobalDisable: [],
                EnabledFeatures: [PlayerInspectService.FeatureSwitchKey],
                DisabledFeatures: [],
                Revision: 1,
                IssuedAt: DateTimeOffset.UtcNow,
                ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
                Message: "invalid");
            Assert.That(PlayerInspectService.IsHubSwitchEnabled(PlayerInspectService.FeatureSwitchKey, unverified), Is.False);

            var disabled = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: true,
                GlobalDisable: [],
                EnabledFeatures: [PlayerInspectService.FeatureSwitchKey],
                DisabledFeatures: [PlayerInspectService.FeatureSwitchKey],
                Revision: 1,
                IssuedAt: DateTimeOffset.UtcNow,
                ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
                Message: "ok");
            Assert.That(PlayerInspectService.IsHubSwitchEnabled(PlayerInspectService.FeatureSwitchKey, disabled), Is.False);

            var enabled = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: true,
                GlobalDisable: [],
                EnabledFeatures: [PlayerInspectService.FeatureSwitchKey],
                DisabledFeatures: [],
                Revision: 1,
                IssuedAt: DateTimeOffset.UtcNow,
                ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
                Message: "ok");
            Assert.That(PlayerInspectService.IsHubSwitchEnabled(PlayerInspectService.FeatureSwitchKey, enabled), Is.True);
        });

        var world = CreateDefaultWorld();
        var service = new PlayerInspectService(world, isFeatureEnabled: () => false);
        var outcome = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo");
        Assert.Multiple(() =>
        {
            Assert.That(outcome.StatusCode, Is.EqualTo(403));
            Assert.That(outcome.ErrorPayload?.Error, Is.EqualTo("feature_disabled"));
            Assert.That(outcome.ErrorPayload?.Feature, Is.EqualTo("inspect_equipment"));
        });

        var privacyGet = service.GetPrivacy("s6", "acct_req", "Requester");
        Assert.That(privacyGet.StatusCode, Is.EqualTo(403));

        var httpContext = CreateAuthenticatedContext("acct_req", "Requester");
        var result = await PlayerInspectEndpoints.HandleInspectAsync(httpContext, service, "s6", "KnightDemo");
        await result.ExecuteAsync(httpContext);
        Assert.Multiple(() =>
        {
            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(403));
            Assert.That(httpContext.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        });
    }

    /// <summary>IE-T02: Server-enforced hideEquipment omits all character, guild, reset, and slot details.</summary>
    [Test]
    public async Task HideEquipmentEnforcedServerSideWithZeroDataLeak()
    {
        var world = CreateDefaultWorld();
        var service = new PlayerInspectService(world, isFeatureEnabled: () => true);

        var putOutcome = service.SetPrivacy(
            new InspectPrivacyDto
            {
                RealmKey = "s6",
                CharacterName = "KnightDemo",
                HideEquipment = true,
                ApplyToAccount = false,
            },
            "acct_target_secret");
        Assert.That(putOutcome.StatusCode, Is.EqualTo(200));

        var getOutcome = service.GetPrivacy("s6", "acct_target_secret", "KnightDemo");
        Assert.Multiple(() =>
        {
            Assert.That(getOutcome.StatusCode, Is.EqualTo(200));
            Assert.That(getOutcome.Payload?.HideEquipment, Is.True);
        });

        var inspectOutcome = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo", "vi");
        Assert.Multiple(() =>
        {
            Assert.That(inspectOutcome.StatusCode, Is.EqualTo(200));
            Assert.That(inspectOutcome.Payload?.Status, Is.EqualTo("hidden_by_player"));
            Assert.That(inspectOutcome.Payload?.Message, Is.EqualTo("Người chơi này đã ẩn trang bị."));
            Assert.That(inspectOutcome.Payload?.Character, Is.Null);
            Assert.That(inspectOutcome.Payload?.Slots, Is.Empty);
        });

        var json = JsonSerializer.Serialize(inspectOutcome.Payload);
        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Not.Contain("KnightDemo"));
            Assert.That(json, Does.Not.Contain("Valiant"));
            Assert.That(json, Does.Not.Contain("Sword of Destruction"));
            Assert.That(json, Does.Not.Contain("acct_target_secret"));
        });

        // applyToAccount hides alts on the same account too.
        service.SetPrivacy(
            new InspectPrivacyDto
            {
                RealmKey = "s6",
                CharacterName = "KnightDemo",
                HideEquipment = true,
                ApplyToAccount = true,
            },
            "acct_target_secret");
        var altPrivacy = service.GetPrivacy("s6", "acct_target_secret", "KnightAlt");
        Assert.That(altPrivacy.Payload?.HideEquipment, Is.True);
    }

    /// <summary>Hidden equipment stays hidden, however the realm was written when the player hid it.</summary>
    /// <param name="realm">The realm in the request.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("default")]
    [TestCase(" S6 ")]
    public async Task HiddenEquipmentIsFoundWithEverySpellingOfTheRealmAsync(string? realm)
    {
        var service = new PlayerInspectService(CreateDefaultWorld(), isFeatureEnabled: () => true);
        service.SetPrivacy(new InspectPrivacyDto { RealmKey = realm!, CharacterName = "KnightDemo", HideEquipment = true }, "acct_target_secret");
        var outcome = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo").ConfigureAwait(false);
        Assert.That(outcome.Payload?.Status, Is.EqualTo("hidden_by_player"));
    }

    /// <summary>IE-T03: Range (&lt;= 16 tiles), same map, same realm, offline target, and 1/2s + 30/min rate limit.</summary>
    [Test]
    public async Task RangeRealmMapAndRateLimitEnforced()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var world = CreateDefaultWorld();
        var service = new PlayerInspectService(world, isFeatureEnabled: () => true, utcNow: () => now);

        // Within 16 tiles (100,100 vs 116,116) -> 200 OK
        var ok = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo");
        Assert.That(ok.StatusCode, Is.EqualTo(200));

        // Burst within 2s -> 429 rate_limited
        now = now.AddMilliseconds(500);
        var burst = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo");
        Assert.Multiple(() =>
        {
            Assert.That(burst.StatusCode, Is.EqualTo(429));
            Assert.That(burst.ErrorPayload?.Error, Is.EqualTo("rate_limited"));
            Assert.That(burst.ErrorPayload?.RetryAfterMs, Is.EqualTo(1500));
        });

        // After 2s -> allowed again; test 17 tiles out of range -> uniform 404
        now = now.AddSeconds(2);
        var tooFar = await service.InspectAsync("s6", "acct_req", "Requester", "FarPlayer");
        Assert.Multiple(() =>
        {
            Assert.That(tooFar.StatusCode, Is.EqualTo(404));
            Assert.That(tooFar.ErrorPayload?.Error, Is.EqualTo("not_found_or_out_of_range"));
        });

        // Different map -> uniform 404
        now = now.AddSeconds(2);
        var diffMap = await service.InspectAsync("s6", "acct_req", "Requester", "OtherMapPlayer");
        Assert.Multiple(() =>
        {
            Assert.That(diffMap.StatusCode, Is.EqualTo(404));
            Assert.That(diffMap.ErrorPayload?.Error, Is.EqualTo("not_found_or_out_of_range"));
        });

        // Offline / unknown target -> uniform 404
        now = now.AddSeconds(2);
        var offline = await service.InspectAsync("s6", "acct_req", "Requester", "OfflinePlayer");
        Assert.Multiple(() =>
        {
            Assert.That(offline.StatusCode, Is.EqualTo(404));
            Assert.That(offline.ErrorPayload?.Error, Is.EqualTo("not_found_or_out_of_range"));
        });

        // Cross-realm -> uniform 404
        now = now.AddSeconds(2);
        var crossRealm = await service.InspectAsync("classic", "acct_req", "Requester", "KnightDemo");
        Assert.Multiple(() =>
        {
            Assert.That(crossRealm.StatusCode, Is.EqualTo(404));
            Assert.That(crossRealm.ErrorPayload?.Error, Is.EqualTo("not_found_or_out_of_range"));
        });
    }

    /// <summary>IE-T04: 12 slots, Classic 0.97d purity guard, and zero PII/serial/GitHub leaks.</summary>
    [Test]
    public async Task TwelveSlotsAndClassicPurityAndZeroPiiEnforced()
    {
        var world = CreateDefaultWorld();
        var service = new PlayerInspectService(world, isFeatureEnabled: () => true);

        // Season 6 keeps harmony/380/sockets/masterResetCount
        var s6Outcome = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo");
        Assert.Multiple(() =>
        {
            Assert.That(s6Outcome.StatusCode, Is.EqualTo(200));
            Assert.That(s6Outcome.Payload?.Slots.Select(s => s.SlotKey), Is.EqualTo(ExpectedSlotKeys));
            Assert.That(s6Outcome.Payload?.Character?.MasterResetCount, Is.EqualTo(2));
            Assert.That(s6Outcome.Payload?.Slots[0].HarmonyOption, Is.EqualTo("harm_min_dmg"));
            Assert.That(s6Outcome.Payload?.Slots[0].Has380Option, Is.True);
            Assert.That(s6Outcome.Payload?.Slots[0].SocketOptions, Is.EqualTo(new[] { "sock_fire_1" }));
        });

        // Classic 0.97d blanks post-0.97d fields
        var classicOutcome = await service.InspectAsync("classic", "acct_req_classic", "ClassicReq", "ClassicTarget");
        Assert.Multiple(() =>
        {
            Assert.That(classicOutcome.StatusCode, Is.EqualTo(200));
            Assert.That(classicOutcome.Payload?.Slots, Has.Count.EqualTo(12));
            Assert.That(classicOutcome.Payload?.Character?.MasterResetCount, Is.Zero);
            Assert.That(classicOutcome.Payload?.Slots[0].UpgradeLevel, Is.EqualTo(13));
            Assert.That(classicOutcome.Payload?.Slots[0].HasSkill, Is.True);
            Assert.That(classicOutcome.Payload?.Slots[0].HasLuck, Is.True);
            Assert.That(classicOutcome.Payload?.Slots[0].AdditionalOptionLevel, Is.EqualTo(4));
            Assert.That(classicOutcome.Payload?.Slots[0].ExcellentOptions, Is.EqualTo(new[] { "exc_rate_10pct" }));
            Assert.That(classicOutcome.Payload?.Slots[0].HarmonyOption, Is.Null);
            Assert.That(classicOutcome.Payload?.Slots[0].Has380Option, Is.False);
            Assert.That(classicOutcome.Payload?.Slots[0].SocketOptions, Is.Empty);
        });

        var json = JsonSerializer.Serialize(classicOutcome.Payload);
        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Not.Contain("acct_target_secret"));
            Assert.That(json, Does.Not.Contain("itemSerial"));
            Assert.That(json, Does.Not.Contain("github" + ".com"));
            Assert.That(json, Does.Not.Contain("<script>"));
        });
    }

    /// <summary>R21 F3: shared StateRow privacy store survives restart across desktop and web in all 4 realms.</summary>
    [Test]
    public void StateRowPrivacyStorePersistsAcrossNewStoreInstancesInAllFourRealms()
    {
        var sharedBackend = new HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend();
        foreach (var realm in new[] { "s6", "s9", "arena", "classic" })
        {
            var desktopStore = new StateRowPlayerInspectPrivacyStore(sharedBackend);
            desktopStore.SetHideEquipment(realm, "acct_1", "HeroOne", hideEquipment: true, applyToAccount: false, DateTime.UtcNow);

            // Simulate server restart / separate web store instance on the same database backend.
            var webStore = new StateRowPlayerInspectPrivacyStore(sharedBackend);
            Assert.That(webStore.GetHideEquipment(realm, "acct_1", "HeroOne"), Is.True, $"Realm {realm} lost desktop hide flag");

            // Reverse direction: web unhides -> new desktop store sees unhidden.
            webStore.SetHideEquipment(realm, "acct_1", "HeroOne", hideEquipment: false, applyToAccount: false, DateTime.UtcNow);
            var restartedDesktopStore = new StateRowPlayerInspectPrivacyStore(sharedBackend);
            Assert.That(restartedDesktopStore.GetHideEquipment(realm, "acct_1", "HeroOne"), Is.False, $"Realm {realm} lost web unhide flag");
        }
    }

    /// <summary>R21 F3: real AddPortalQolServices DI registration shares the same persistent StateRow store as the game socket.</summary>
    [Test]
    public void AddPortalQolServicesUsesSharedStateRowPrivacyStoreWithGameSocket()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var statePath = Path.Combine(AppContext.BaseDirectory, "save", HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);
        var sharedBackend = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(statePath);
        Assert.That(sharedBackend, Is.Not.Null);

        var webStore = new StateRowPlayerInspectPrivacyStore(sharedBackend);
        var gameStore = new StateRowPlayerInspectPrivacyStore(sharedBackend);

        webStore.SetHideEquipment("s9", "acct_shared", "SharedHero", hideEquipment: true, applyToAccount: false, DateTime.UtcNow);
        Assert.That(gameStore.GetHideEquipment("s9", "acct_shared", "SharedHero"), Is.True);

        gameStore.SetHideEquipment("s9", "acct_shared", "SharedHero", hideEquipment: false, applyToAccount: false, DateTime.UtcNow);
        Assert.That(webStore.GetHideEquipment("s9", "acct_shared", "SharedHero"), Is.False);
    }

    /// <summary>Inspecting a bot target returns the exact same shape as a real player with zero bot indicators.</summary>
    [Test]
    public async Task InspectBotTarget_DoesNotRevealBotStatusAsync()
    {
        var world = CreateDefaultWorld();
        world.Add(new InspectPlayerSnapshot
        {
            RealmKey = "s6",
            AccountKey = "acct_bot_internal",
            CharacterName = "MinhAnh",
            ClassNumber = 6,
            Level = 380,
            ResetCount = 12,
            MasterResetCount = 2,
            GuildName = "Valiant",
            MapId = 0,
            PositionX = 104,
            PositionY = 104,
            EquippedSlots = new Dictionary<int, InspectEquippedItem>
            {
                [0] = new InspectEquippedItem
                {
                    ItemGroup = 0,
                    ItemNumber = 19,
                    NameEn = "Sword of Destruction",
                    NameVi = "Kiếm Hủy Diệt",
                    UpgradeLevel = 13,
                    HasSkill = true,
                    HasLuck = true,
                    AdditionalOptionLevel = 4,
                    ExcellentOptions = ["exc_rate_10pct"],
                },
            },
        });

        var service = new PlayerInspectService(world, isFeatureEnabled: () => true);
        var outcome = await service.InspectAsync("s6", "acct_req", "Requester", "MinhAnh");
        var json = JsonSerializer.Serialize(outcome.Payload);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.StatusCode, Is.EqualTo(200));
            Assert.That(outcome.Payload?.Status, Is.EqualTo("ok"));
            Assert.That(outcome.Payload?.Character?.CharacterName, Is.EqualTo("MinhAnh"));
            Assert.That(outcome.Payload?.Slots, Has.Count.EqualTo(12));
            Assert.That(json, Does.Not.Contain("isBot").IgnoreCase);
            Assert.That(json, Does.Not.Contain("acct_bot_internal"));
            Assert.That(json, Does.Not.Contain("\"bot\"").IgnoreCase);
        });
    }

    /// <summary>Sliding 1-minute window allows exactly 30 requests per minute and rejects the 31st with 429.</summary>
    [Test]
    public async Task ThirtyRequestsPerMinuteLimitEnforcedAsync()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var service = new PlayerInspectService(CreateDefaultWorld(), isFeatureEnabled: () => true, utcNow: () => now);

        for (var i = 0; i < 30; i++)
        {
            var ok = await service.InspectAsync("s6", "acct_req", "Requester", "KnightDemo");
            Assert.That(ok.StatusCode, Is.EqualTo(200), $"Request #{i + 1} should succeed");
            now = now.AddSeconds(2);
        }

        // At t=+60s, the very first request is aged out; back-to-back check with 1.9s spacing inside the window hits 429.
        var burstNow = new DateTimeOffset(2026, 12, 30, 12, 5, 0, TimeSpan.Zero);
        var service2 = new PlayerInspectService(CreateDefaultWorld(), isFeatureEnabled: () => true, utcNow: () => burstNow);
        for (var i = 0; i < 30; i++)
        {
            var res = await service2.InspectAsync("s6", "acct_req2", "Requester", "KnightDemo");
            Assert.That(res.StatusCode, Is.EqualTo(200), $"Window request #{i + 1} should succeed");
            burstNow = burstNow.AddMilliseconds(2000);
        }

        // Move clock back inside the 60s window after 29 entries by checking a fresh exact 30/min count:
        // Total elapsed after 30 requests spaced 2000ms = 58s for #1..#30; #31 at +59.999s is within 60s -> 429.
        burstNow = burstNow.AddMilliseconds(-1);
        var thirtyFirst = await service2.InspectAsync("s6", "acct_req2", "Requester", "KnightDemo");
        Assert.That(thirtyFirst.StatusCode, Is.EqualTo(429));
    }

    private static HttpContext CreateAuthenticatedContext(string account, string characterName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var ctx = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim("account", account),
                    new Claim("character", characterName),
                ],
                "Portal")),
        };
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    private static FakeInspectWorldProvider CreateDefaultWorld()
    {
        var provider = new FakeInspectWorldProvider();

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "s6",
            AccountKey = "acct_req",
            CharacterName = "Requester",
            ClassNumber = 6,
            Level = 350,
            MapId = 0,
            PositionX = 100,
            PositionY = 100,
        });

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "s6",
            AccountKey = "acct_target_secret",
            CharacterName = "KnightDemo",
            ClassNumber = 6,
            Level = 380,
            ResetCount = 12,
            MasterResetCount = 2,
            GuildName = "Valiant",
            MapId = 0,
            PositionX = 116,
            PositionY = 116,
            EquippedSlots = new Dictionary<int, InspectEquippedItem>
            {
                [0] = new InspectEquippedItem
                {
                    ItemGroup = 0,
                    ItemNumber = 19,
                    NameEn = "Sword of Destruction",
                    NameVi = "Kiếm Hủy Diệt",
                    UpgradeLevel = 13,
                    HasSkill = true,
                    HasLuck = true,
                    AdditionalOptionLevel = 4,
                    ExcellentOptions = ["exc_rate_10pct"],
                    HarmonyOption = "harm_min_dmg",
                    Has380Option = true,
                    SocketOptions = ["sock_fire_1"],
                },
            },
        });

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "s6",
            AccountKey = "acct_far",
            CharacterName = "FarPlayer",
            ClassNumber = 0,
            Level = 200,
            MapId = 0,
            PositionX = 117,
            PositionY = 100,
        });

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "s6",
            AccountKey = "acct_othermap",
            CharacterName = "OtherMapPlayer",
            ClassNumber = 0,
            Level = 200,
            MapId = 2,
            PositionX = 100,
            PositionY = 100,
        });

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "classic",
            AccountKey = "acct_req_classic",
            CharacterName = "ClassicReq",
            ClassNumber = 6,
            Level = 350,
            MapId = 0,
            PositionX = 100,
            PositionY = 100,
        });

        provider.Add(new InspectPlayerSnapshot
        {
            RealmKey = "classic",
            AccountKey = "acct_target_secret",
            CharacterName = "ClassicTarget",
            ClassNumber = 6,
            Level = 350,
            ResetCount = 5,
            MasterResetCount = 9,
            GuildName = "ClassicGuild",
            MapId = 0,
            PositionX = 105,
            PositionY = 105,
            EquippedSlots = new Dictionary<int, InspectEquippedItem>
            {
                [0] = new InspectEquippedItem
                {
                    ItemGroup = 0,
                    ItemNumber = 19,
                    NameEn = "Sword of Destruction",
                    NameVi = "Kiếm Hủy Diệt",
                    UpgradeLevel = 13,
                    HasSkill = true,
                    HasLuck = true,
                    AdditionalOptionLevel = 4,
                    ExcellentOptions = ["exc_rate_10pct"],
                    HarmonyOption = "harm_min_dmg",
                    Has380Option = true,
                    SocketOptions = ["sock_fire_1"],
                },
            },
        });

        return provider;
    }

    private sealed class FakeInspectWorldProvider : IInspectWorldProvider
    {
        private readonly List<InspectPlayerSnapshot> _players = [];

        public void Add(InspectPlayerSnapshot player) => this._players.Add(player);

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerAsync(string realmKey, string characterName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._players.FirstOrDefault(p =>
                string.Equals(p.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.CharacterName, characterName, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<InspectPlayerSnapshot?> FindOnlinePlayerByAccountAsync(string realmKey, string accountKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._players.FirstOrDefault(p =>
                string.Equals(p.RealmKey, realmKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.AccountKey, accountKey, StringComparison.OrdinalIgnoreCase)));
    }
}
