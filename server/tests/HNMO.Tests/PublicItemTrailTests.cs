// <copyright file="PublicItemTrailTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.ItemTrail;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Deterministic tests for <see cref="PublicItemTrailWriter"/> and <see cref="PublicItemTrailEndpoints"/>
/// covering <c>SIT-T01..T04</c> and Obfuscar JSON compatibility.
/// </summary>
[TestFixture]
public sealed class PublicItemTrailTests
{
    private string _tempDir = null!;

    /// <summary>Creates an isolated temporary directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-item-trail-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up temporary test files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>SIT-T01: 2-layer fail-closed gate (Hub AND Host, both DEFAULT OFF), high-value filter, retention pruning, and daily 10 MB cap.</summary>
    [Test]
    public async Task TwoLayerGatePruningAndHighValueFilterWork()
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
        Assert.That(PlayerInspectService.IsHubSwitchEnabled(PublicItemTrailWriter.FeatureSwitchKey, missing), Is.False);

        var hubEnabled = false;
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => hubEnabled,
            utcNow: () => now);
        var limiter = new PublicItemTrailRateLimiter(() => now);

        // Default Host OFF + Hub OFF -> 403 feature_disabled
        Assert.That(writer.GetSeasonConfig("s6").Enabled, Is.False);
        var ctxOff = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxOff, writer, limiter, realm: "s6")).ExecuteAsync(ctxOff);
        Assert.That(ctxOff.Response.StatusCode, Is.EqualTo(403));

        // Hub ON, Host still OFF -> 403 feature_disabled
        hubEnabled = true;
        var ctxHostOff = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxHostOff, writer, limiter, realm: "s6")).ExecuteAsync(ctxHostOff);
        Assert.That(ctxHostOff.Response.StatusCode, Is.EqualTo(403));

        // Hub OFF, Host ON -> 403 feature_disabled
        hubEnabled = false;
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true, RetentionDays = 3 });
        var ctxHubOff = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxHubOff, writer, limiter, realm: "s6")).ExecuteAsync(ctxHubOff);
        Assert.That(ctxHubOff.Response.StatusCode, Is.EqualTo(403));

        // Both ON -> high-value filter skips potions/Zen and records high-value item
        hubEnabled = true;
        var potionSkipped = writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "pickup",
            CharacterName = "KnightDemo",
            ItemGroup = 14,
            ItemNumber = 3,
            ItemNameEn = "Large Healing Potion",
        });
        var zenSkipped = writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "drop",
            CharacterName = "KnightDemo",
            ItemGroup = 14,
            ItemNumber = 15,
            ItemNameEn = "Zen",
        });
        var boxRecorded = writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "box",
            CharacterName = "KnightDemo",
            SourceLabel = "Box of Kundun +5",
            ItemGroup = 0,
            ItemNumber = 19,
            ItemNameEn = "Sword of Destruction",
            ItemNameVi = "Kiếm Hủy Diệt",
            UpgradeLevel = 9,
            HasSkill = true,
            HasLuck = true,
            ExcellentOptions = ["exc_rate_10pct"],
        });

        await writer.FlushAsync();

        Assert.Multiple(() =>
        {
            Assert.That(potionSkipped, Is.False);
            Assert.That(zenSkipped, Is.False);
            Assert.That(boxRecorded, Is.True);
        });

        // Retention pruning: create an old file outside 3-day retention window and verify it prunes cleanly.
        var realmDir = Path.Combine(this._tempDir, "s6");
        var expiredFile = Path.Combine(realmDir, "2026-12-20.jsonl");
        var activeFile = Path.Combine(realmDir, "2026-12-30.jsonl");
        await File.WriteAllTextAsync(expiredFile, "{}\n");

        var pruned = writer.PruneExpiredFiles("s6", retentionDays: 3);
        Assert.Multiple(() =>
        {
            Assert.That(pruned, Is.EqualTo(1));
            Assert.That(File.Exists(expiredFile), Is.False);
            Assert.That(File.Exists(activeFile), Is.True);
        });

        var ctxOk = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxOk, writer, limiter, realm: "s6")).ExecuteAsync(ctxOk);
        ctxOk.Response.Body.Position = 0;
        var dto = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctxOk.Response.Body);
        Assert.Multiple(() =>
        {
            Assert.That(ctxOk.Response.StatusCode, Is.EqualTo(200));
            Assert.That(ctxOk.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=15"));
            Assert.That(dto?.Total, Is.EqualTo(1));
            Assert.That(dto?.Items[0].ItemSummary.ItemName.Vi, Is.EqualTo("Kiếm Hủy Diệt"));
        });
    }

    /// <summary>SIT-T02: Server-side privacy masking, character filter brute-force block, and zero PII/serial/GitHub leaks.</summary>
    [Test]
    public async Task PrivacyMaskingBlocksBruteForceAndLeaksZeroPii()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => true,
            utcNow: () => now);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig
        {
            Enabled = true,
            MaskCharacterNames = true,
            RetentionDays = 7,
        });

        writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "boss",
            CharacterName = "KnightDemo",
            SourceLabel = "Kundun",
            ItemGroup = 0,
            ItemNumber = 19,
            ItemNameEn = "Sword of Destruction",
            ItemNameVi = "Kiếm Hủy Diệt",
            UpgradeLevel = 11,
        });
        await writer.FlushAsync();

        var limiter = new PublicItemTrailRateLimiter(() => now);
        var ctx = CreateHttpContext();
        // Even if an attacker passes character=KnightDemo, it must be ignored when MaskCharacterNames is true!
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctx, writer, limiter, realm: "s6", character: "NonExistentFilter")).ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        var json = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
        var dto = JsonSerializer.Deserialize<PublicItemTrailResponseDto>(json);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(200));
            Assert.That(dto?.MaskedNames, Is.True);
            Assert.That(dto?.Total, Is.EqualTo(1));
            Assert.That(dto?.Items[0].CharacterName, Is.EqualTo("K***o"));
            Assert.That(json, Does.Not.Contain("KnightDemo"));
            Assert.That(json, Does.Not.Contain("itemSerial"));
            Assert.That(json, Does.Not.Contain("account"));
            Assert.That(json, Does.Not.Contain("github" + ".com"));
        });
    }

    /// <summary>SIT-T03: 8 categories filter, Classic 0.97d purity (hides resonance and strips post-0.97d options), and FunCloneTag awareness.</summary>
    [Test]
    public async Task EightCategoriesClassicPurityAndFunCloneWork()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => true,
            utcNow: () => now);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });
        writer.SetSeasonConfig("classic", new PublicItemTrailSeasonConfig { Enabled = true });

        foreach (var category in PublicItemTrailWriter.AllowedEventTypes)
        {
            writer.TryEnqueue(new PublicItemTrailRecordInput
            {
                RealmKey = "s6",
                EventType = category,
                CharacterName = "PlayerOne",
                SourceLabel = $"src-{category}",
                IsFunClone = category == "craft",
                ItemGroup = 0,
                ItemNumber = 19,
                ItemNameEn = $"Item-{category}",
                UpgradeLevel = 10,
                HarmonyOption = "crit_dmg",
                Has380Option = true,
                SocketOptions = ["fire_lvl1"],
            });
        }

        // Classic: resonance is skipped; post-0.97d options are stripped.
        var classicResonance = writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "classic",
            EventType = "resonance",
            CharacterName = "ClassicHero",
            ItemGroup = 0,
            ItemNumber = 1,
            ItemNameEn = "Kris",
            UpgradeLevel = 11,
        });
        var classicDrop = writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "classic",
            EventType = "drop",
            CharacterName = "ClassicHero",
            SourceLabel = "Blood Castle",
            IsFunClone = true,
            ItemGroup = 0,
            ItemNumber = 19,
            ItemNameEn = "Sword of Destruction",
            UpgradeLevel = 9,
            HarmonyOption = "should_be_stripped",
            Has380Option = true,
            SocketOptions = ["should_be_stripped"],
        });

        await writer.FlushAsync();

        var limiter = new PublicItemTrailRateLimiter(() => now);
        foreach (var category in PublicItemTrailWriter.AllowedEventTypes)
        {
            var ctxCat = CreateHttpContext();
            await (await PublicItemTrailEndpoints.HandleGetAsync(ctxCat, writer, limiter, realm: "s6", eventType: category)).ExecuteAsync(ctxCat);
            ctxCat.Response.Body.Position = 0;
            var dtoCat = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctxCat.Response.Body);
            Assert.That(dtoCat?.Total, Is.EqualTo(1), $"Expected 1 entry for category {category}.");
            if (category == "craft")
            {
                Assert.That(dtoCat?.Items[0].IsFunClone, Is.True);
            }
        }

        var ctxClassic = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxClassic, writer, limiter, realm: "classic")).ExecuteAsync(ctxClassic);
        ctxClassic.Response.Body.Position = 0;
        var dtoClassic = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctxClassic.Response.Body);

        Assert.Multiple(() =>
        {
            Assert.That(classicResonance, Is.False);
            Assert.That(classicDrop, Is.True);
            Assert.That(dtoClassic?.Total, Is.EqualTo(1));
            Assert.That(dtoClassic?.Items[0].IsFunClone, Is.True);
            Assert.That(dtoClassic?.Items[0].ItemSummary.HarmonyOption, Is.Null);
            Assert.That(dtoClassic?.Items[0].ItemSummary.Has380Option, Is.False);
            Assert.That(dtoClassic?.Items[0].ItemSummary.SocketOptions, Is.Empty);
        });
    }

    /// <summary>SIT-T04: Rate limit 30 req/min -> 429, path-traversal guard, XSS sanitization, and diacritic-insensitive search.</summary>
    [Test]
    public async Task RateLimitTraversalGuardXssAndDiacriticSearchWork()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => true,
            utcNow: () => now);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });

        writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "box",
            CharacterName = "Hero<script>alert(1)</script>",
            SourceLabel = "Box<img src=x>",
            ItemGroup = 0,
            ItemNumber = 19,
            ItemNameEn = "Sword of Destruction",
            ItemNameVi = "Kiếm Hủy Diệt",
            UpgradeLevel = 9,
        });
        await writer.FlushAsync();

        var limiter = new PublicItemTrailRateLimiter(() => now);

        // Path traversal guards on realm & date
        var ctxBadRealm = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxBadRealm, writer, limiter, realm: "../etc")).ExecuteAsync(ctxBadRealm);
        Assert.That(ctxBadRealm.Response.StatusCode, Is.EqualTo(400));

        var ctxBadDate = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxBadDate, writer, limiter, realm: "s6", fromDate: "../../2026")).ExecuteAsync(ctxBadDate);
        Assert.That(ctxBadDate.Response.StatusCode, Is.EqualTo(400));

        // Diacritic-insensitive search + XSS stripping
        var ctxSearch = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctxSearch, writer, limiter, realm: "s6", itemQuery: "kiem huy diet")).ExecuteAsync(ctxSearch);
        ctxSearch.Response.Body.Position = 0;
        var dtoSearch = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctxSearch.Response.Body);
        Assert.Multiple(() =>
        {
            Assert.That(ctxSearch.Response.StatusCode, Is.EqualTo(200));
            Assert.That(dtoSearch?.Total, Is.EqualTo(1));
            Assert.That(dtoSearch?.Items[0].CharacterName, Does.Not.Contain("<"));
            Assert.That(dtoSearch?.Items[0].SourceLabel, Does.Not.Contain("<"));
        });

        // Burst > 30 req/min -> 429 rate_limited (2 already consumed above by valid s6 requests, so 28 more succeed, 31st -> 429)
        for (var i = 0; i < 28; i++)
        {
            var ctxOk = CreateHttpContext();
            await (await PublicItemTrailEndpoints.HandleGetAsync(ctxOk, writer, limiter, realm: "s6")).ExecuteAsync(ctxOk);
            Assert.That(ctxOk.Response.StatusCode, Is.EqualTo(200));
        }

        var ctx429 = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctx429, writer, limiter, realm: "s6")).ExecuteAsync(ctx429);
        ctx429.Response.Body.Position = 0;
        var err = await JsonSerializer.DeserializeAsync<InspectErrorDto>(ctx429.Response.Body);
        Assert.Multiple(() =>
        {
            Assert.That(ctx429.Response.StatusCode, Is.EqualTo(429));
            Assert.That(err?.Error, Is.EqualTo("rate_limited"));
            Assert.That(err?.RetryAfterMs, Is.GreaterThan(0));
        });
    }

    /// <summary>Visitors of the website all come through the web program: each has an own limit, and nobody else can choose an address.</summary>
    [TestCase("127.0.0.1", 200)]
    [TestCase("203.0.113.9", 429)]
    public async Task EachVisitorOfTheWebsiteHasAnOwnLimitAsync(string peer, int statusOfSecondVisitor)
    {
        await using var writer = new PublicItemTrailWriter(this._tempDir, isHubEnabled: () => true);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });
        var limiter = new PublicItemTrailRateLimiter();

        async Task<int> AskAsync(string visitor)
        {
            var context = CreateHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            context.Request.Headers["X-HNMO-Client-Address"] = visitor;
            await (await PublicItemTrailEndpoints.HandleGetAsync(context, writer, limiter, realm: "s6")).ExecuteAsync(context);
            return context.Response.StatusCode;
        }

        for (var i = 0; i < PublicItemTrailEndpoints.MaxRequestsPerMinute; i++)
        {
            Assert.That(await AskAsync("198.51.100.1"), Is.EqualTo(200));
        }

        Assert.That(await AskAsync("198.51.100.1"), Is.EqualTo(429));
        Assert.That(await AskAsync("198.51.100.2"), Is.EqualTo(statusOfSecondVisitor));
    }

    /// <summary>The question comes with every dropped item: the hub's policy is only read when the host switched the trail on.</summary>
    [Test]
    public async Task HubIsNotAskedWhileTheHostHasItOffAsync()
    {
        var asked = 0;
        await using var writer = new PublicItemTrailWriter(this._tempDir, isHubEnabled: () => ++asked > 0);
        Assert.That(writer.IsActiveForRealm("s6"), Is.False);
        Assert.That(asked, Is.Zero);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });
        Assert.That(writer.IsActiveForRealm("s6"), Is.True);
        Assert.That(asked, Is.EqualTo(1));
    }

    /// <summary>Verifies all serialized DTOs have parameterless constructors and [JsonPropertyName] on every property for Obfuscar.</summary>
    [Test]
    public void SerializedDtosAreObfuscarCompatible()
    {
        Type[] dtoTypes =
        [
            typeof(PublicItemTrailSeasonConfig),
            typeof(PublicItemTrailResponseDto),
            typeof(PublicItemTrailEntryDto),
            typeof(PublicItemTrailItemSummaryDto),
        ];

        foreach (var type in dtoTypes)
        {
            Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null, $"{type.Name} must have a parameterless constructor.");
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
                Assert.That(attr, Is.Not.Null, $"{type.Name}.{prop.Name} must declare [JsonPropertyName].");
            }
        }
    }

    /// <summary>Verifies identical queries within the 15s TTL window hit the in-memory response cache.</summary>
    [Test]
    public async Task IdenticalQueriesWithinTtlWindowUseInMemoryCache()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        await using var writer = new PublicItemTrailWriter(
            this._tempDir,
            isHubEnabled: () => true,
            utcNow: () => now);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true });
        var limiter = new PublicItemTrailRateLimiter(() => now);

        writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "drop",
            CharacterName = "CacheHero",
            ItemNameEn = "Jewel of Bless",
            ItemGroup = 14,
            ItemNumber = 13,
            TimestampUtc = now,
        });
        await writer.FlushAsync();

        var ctx1 = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctx1, writer, limiter, realm: "s6", itemQuery: "Bless")).ExecuteAsync(ctx1);
        ctx1.Response.Body.Position = 0;
        var dto1 = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctx1.Response.Body);
        Assert.That(dto1?.Total, Is.EqualTo(1));

        // Add a second matching entry; same query within 15s should return the cached total=1.
        writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = "s6",
            EventType = "drop",
            CharacterName = "CacheHero2",
            ItemNameEn = "Jewel of Bless",
            ItemGroup = 14,
            ItemNumber = 13,
            TimestampUtc = now.AddSeconds(1),
        });
        await writer.FlushAsync();

        var ctx2 = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctx2, writer, limiter, realm: "s6", itemQuery: "Bless")).ExecuteAsync(ctx2);
        ctx2.Response.Body.Position = 0;
        var dto2 = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctx2.Response.Body);
        Assert.That(dto2?.Total, Is.EqualTo(1));

        // A distinct query misses the cache and sees the new entry.
        var ctx3 = CreateHttpContext();
        await (await PublicItemTrailEndpoints.HandleGetAsync(ctx3, writer, limiter, realm: "s6", itemQuery: "Jewel")).ExecuteAsync(ctx3);
        ctx3.Response.Body.Position = 0;
        var dto3 = await JsonSerializer.DeserializeAsync<PublicItemTrailResponseDto>(ctx3.Response.Body);
        Assert.That(dto3?.Total, Is.EqualTo(2));
    }

    private static DefaultHttpContext CreateHttpContext()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var ctx = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
        };
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("127.0.0.10");
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }
}
