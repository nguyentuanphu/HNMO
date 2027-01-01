// <copyright file="Batch64ItemTrailEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Limits;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #64 Point 4: public item trail endpoint, schema v1, privacy, limits, and bounded storage.</summary>
[TestFixture]
internal sealed class Batch64ItemTrailEndpointTests
{
    /// <summary>Double gate stays fail-closed (403) when unregistered, both off, or either switch off.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoubleGateReturns403WhenMissingOrPartiallyEnabledAsync()
    {
        // Unregistered service in DI -> 403 fail-closed.
        var (unregisteredStatus, unregisteredJson) = await InvokeEndpointAsync(null, "?realm=s6").ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(unregisteredJson))
        {
            Assert.Multiple(() =>
            {
                Assert.That(unregisteredStatus, Is.EqualTo(StatusCodes.Status403Forbidden));
                Assert.That(doc.RootElement.TryGetProperty("error", out _), Is.True);
            });
        }

        var log = new ActivityLogService(new ActivityLogSettings());
        var gate = new ToggleGate(false);
        using var service = new PublicItemTrailService(log, gate);

        // Both off -> 403.
        var (bothOff, _) = await InvokeEndpointAsync(service, "?realm=s6").ConfigureAwait(false);
        Assert.That(bothOff, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Global signed policy ON, season toggle OFF -> 403.
        gate.Allowed = true;
        var (seasonOff, _) = await InvokeEndpointAsync(service, "?realm=s6").ConfigureAwait(false);
        Assert.That(seasonOff, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Global signed policy OFF, season toggle ON -> 403.
        gate.Allowed = false;
        log.Settings.IsPublicItemTrailEnabled = true;
        var (globalOff, _) = await InvokeEndpointAsync(service, "?realm=s6").ConfigureAwait(false);
        Assert.That(globalOff, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Both ON -> 200.
        gate.Allowed = true;
        var (bothOn, okJson) = await InvokeEndpointAsync(service, string.Empty).ConfigureAwait(false);
        using var okDoc = JsonDocument.Parse(okJson);
        Assert.Multiple(() =>
        {
            Assert.That(bothOn, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(okDoc.RootElement.GetProperty("realm").GetString(), Is.EqualTo("s6"));
            Assert.That(okDoc.RootElement.GetProperty("schemaVersion").GetInt32(), Is.EqualTo(1));
        });
    }

    /// <summary>Invalid realm, path-traversal/malformed/inverted dates, and invalid event categories return 400 and are never cached.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvalidInputsReturn400AndAreNeverCachedAsync()
    {
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true });
        using var service = new PublicItemTrailService(log, new ToggleGate(true));

        string[] badQueries =
        [
            "?realm=unknown",
            "?realm=s6&startDate=../2027-01",
            "?realm=s6&startDate=2027/01/01",
            "?realm=s6&startDate=2027\\01\\01",
            "?realm=s6&endDate=..%2f2027-01-01",
            "?realm=s6&startDate=2027-02-30",
            "?realm=s6&startDate=2027-01-10&endDate=2027-01-05",
            "?realm=s6&eventCategory=trade",
            "?realm=s6&eventCategory=invalid",
        ];

        foreach (var query in badQueries)
        {
            var (status, json) = await InvokeEndpointAsync(service, query).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(StatusCodes.Status400BadRequest), $"Expected 400 for query '{query}'");
                Assert.That(doc.RootElement.TryGetProperty("error", out _), Is.True);
            });
        }

        Assert.That(service.CacheCount, Is.Zero);
    }

    /// <summary>All 4 realms (plus default s6) and all 8 event categories validate cleanly, including resonance returning empty.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllFourRealmsAndAllEightCategoriesWorkAsync()
    {
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true }, clock: clock);
        var store = new PublicItemTrailStore();
        log.ConfigurePublicItemTrailStore(store, "arena");
        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock, store);

        foreach (var realm in new[] { "s6", "SeasonSix", "s9", "SeasonNine", "arena", "classic" })
        {
            var (status, _) = await InvokeEndpointAsync(service, $"?realm={realm}").ConfigureAwait(false);
            Assert.That(status, Is.EqualTo(StatusCodes.Status200OK), $"Realm '{realm}' failed.");
        }

        foreach (var category in PublicItemTrailCategories.All)
        {
            var (status, json) = await InvokeEndpointAsync(service, $"?realm=arena&eventCategory={category}").ConfigureAwait(false);
            Assert.That(status, Is.EqualTo(StatusCodes.Status200OK), $"Category '{category}' failed.");
            if (category == PublicItemTrailCategories.Resonance)
            {
                using var doc = JsonDocument.Parse(json);
                Assert.That(doc.RootElement.GetProperty("entries").GetArrayLength(), Is.Zero);
            }
        }
    }

    /// <summary>Enforces 30 req/min per client IP with 429, Retry-After header, and retryAfterMs JSON field.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RateLimitEnforces30PerMinutePerIpWithRetryAfterMsAsync()
    {
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true }, clock: clock);
        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock);

        for (var i = 0; i < PublicItemTrailService.MaxRequestsPerMinute; i++)
        {
            var (okStatus, _) = await InvokeEndpointAsync(service, "?realm=s6", IPAddress.Parse("203.0.113.10")).ConfigureAwait(false);
            Assert.That(okStatus, Is.EqualTo(StatusCodes.Status200OK));
        }

        var (limitedStatus, limitedJson, retryAfterHeader) = await InvokeEndpointWithHeadersAsync(service, "?realm=s6", IPAddress.Parse("203.0.113.10")).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(limitedJson))
        {
            Assert.Multiple(() =>
            {
                Assert.That(limitedStatus, Is.EqualTo(StatusCodes.Status429TooManyRequests));
                Assert.That(retryAfterHeader, Is.Not.Null.And.Not.Empty);
                Assert.That(doc.RootElement.GetProperty("retryAfterMs").GetInt64(), Is.GreaterThan(0));
            });
        }

        // Errors are never cached; another IP still succeeds.
        var (otherIpStatus, _) = await InvokeEndpointAsync(service, "?realm=s6", IPAddress.Parse("203.0.113.11")).ConfigureAwait(false);
        Assert.That(otherIpStatus, Is.EqualTo(StatusCodes.Status200OK));

        // After 61 seconds window clears.
        clock.Advance(TimeSpan.FromSeconds(61));
        var (recoveredStatus, _) = await InvokeEndpointAsync(service, "?realm=s6", IPAddress.Parse("203.0.113.10")).ConfigureAwait(false);
        Assert.That(recoveredStatus, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Single concurrent search slot rejects waiting callers after timeout with 429 and retryAfterMs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SingleConcurrentSearchRejectsSecondCallerAfterWaitWith429Async()
    {
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var entered = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var blockingPersistence = new BlockingPersistence(entered, release);
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true }, blockingPersistence, clock);
        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock, concurrencyWait: TimeSpan.FromMilliseconds(80));

        var firstTask = Task.Run(() => service.SearchAsync(new PublicItemTrailRequest { Realm = "s6", ClientAddress = "10.0.0.1" }));
        Assert.That(entered.Wait(TimeSpan.FromSeconds(2)), Is.True);

        try
        {
            var second = await service.SearchAsync(new PublicItemTrailRequest { Realm = "s6", ItemSearch = "other", ClientAddress = "10.0.0.2" }).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(second.Status, Is.EqualTo(PublicItemTrailStatus.RateLimited));
                Assert.That(second.RetryAfterMs, Is.GreaterThan(0));
            });
        }
        finally
        {
            release.Set();
        }

        var first = await firstTask.ConfigureAwait(false);
        Assert.That(first.Status, Is.EqualTo(PublicItemTrailStatus.Ok));
    }

    /// <summary>Caches successful responses for 15 seconds and evicts beyond 256 entries.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CachePersists15SecondsAndCapsAt256EntriesAsync()
    {
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true }, clock: clock);
        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock);

        var req = new PublicItemTrailRequest { Realm = "s9", ItemSearch = "blade", ClientAddress = "198.51.100.1" };
        var r1 = await service.SearchAsync(req).ConfigureAwait(false);
        var r2 = await service.SearchAsync(req).ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(16));
        var r3 = await service.SearchAsync(req).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(r1.FromCache, Is.False);
            Assert.That(r2.FromCache, Is.True);
            Assert.That(r3.FromCache, Is.False);
        });

        for (var i = 0; i < 270; i++)
        {
            await service.SearchAsync(new PublicItemTrailRequest
            {
                Realm = "s9",
                ItemSearch = $"item{i}",
                ClientAddress = $"192.0.2.{i % 200}",
            }).ConfigureAwait(false);
        }

        Assert.That(service.CacheCount, Is.LessThanOrEqualTo(PublicItemTrailService.MaxCacheEntries));
    }

    /// <summary>When masking is enabled, character names are masked and the character filter is ignored server-side.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MaskingIgnoresCharacterFilterAndMasksNamesAsync()
    {
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var store = new PublicItemTrailStore();
        store.TryEnqueue(new PublicItemTrailRecord
        {
            TimestampUtc = clock.UtcNow,
            Realm = "classic",
            EventCategory = PublicItemTrailCategories.Drop,
            Character = "SecretHero",
            SourceLabel = "monster",
            Item = new PublicItemTrailItemSummary { Group = 0, Number = 5, NameEn = "Blade", Level = 9 },
        });

        var log = new ActivityLogService(
            new ActivityLogSettings { IsPublicItemTrailEnabled = true, PublicItemTrailMaskCharacters = true },
            clock: clock);
        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock, store);

        var r1 = await service.SearchAsync(new PublicItemTrailRequest { Realm = "classic", Character = "NonExistent", ClientAddress = "1.2.3.4" }).ConfigureAwait(false);
        var r2 = await service.SearchAsync(new PublicItemTrailRequest { Realm = "classic", Character = "SecretHero", ClientAddress = "1.2.3.4" }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(r1.NamesMasked, Is.True);
            Assert.That(r1.Total, Is.EqualTo(1));
            Assert.That(r1.Entries[0].Character, Is.EqualTo("S***"));
            Assert.That(r2.FromCache, Is.True); // Same cache key since character filter is ignored.
        });
    }

    /// <summary>Schema v1 HTTP JSON contains exact public fields and never leaks login names, account IDs, or raw item serials.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SchemaV1IncludesAllItemFieldsAndNeverLeaksPiiOrSerialsAsync()
    {
        var secretSerial = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var secretLogin = "super_secret_login_name";
        var clock = new FakeClock(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var log = new ActivityLogService(new ActivityLogSettings { IsPublicItemTrailEnabled = true }, clock: clock);
        var store = new PublicItemTrailStore();
        log.ConfigurePublicItemTrailStore(store, "s6");

        var item = CreateRichTestItem(secretSerial);
        var snapshot = ActivityItemSnapshot.FromItem(item);
        log.Enqueue(new ActivityLogEntry
        {
            TimestampUtc = clock.UtcNow,
            Kind = ActivityEventKind.Loot,
            Account = secretLogin,
            Character = "DragonSlayer",
            PartnerAccount = "other_secret_login",
            ItemSummary = snapshot.Description,
            OriginSerials = [secretSerial],
            AfterItems = [snapshot],
            Details = "EventDrop; Boss=Kundun",
        });

        using var service = new PublicItemTrailService(log, new ToggleGate(true), clock, store);
        var (status, json) = await InvokeEndpointAsync(service, "?realm=s6&eventCategory=boss&page=0&limit=999").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(json, Does.Not.Contain(secretLogin));
            Assert.That(json, Does.Not.Contain("other_secret_login"));
            Assert.That(json, Does.Not.Contain(secretSerial.ToString()));
            Assert.That(json, Does.Not.Contain("originSerials").IgnoreCase);
            Assert.That(json, Does.Not.Contain("account").IgnoreCase);
            Assert.That(json, Does.Not.Contain("rowId").IgnoreCase);
        });

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var entry = root.GetProperty("entries")[0];
        var itemJson = entry.GetProperty("item");

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("schemaVersion").GetInt32(), Is.EqualTo(1));
            Assert.That(root.GetProperty("realm").GetString(), Is.EqualTo("s6"));
            Assert.That(root.GetProperty("namesMasked").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("page").GetInt32(), Is.EqualTo(1));
            Assert.That(root.GetProperty("limit").GetInt32(), Is.EqualTo(100));
            Assert.That(root.GetProperty("total").GetInt32(), Is.EqualTo(1));

            Assert.That(entry.GetProperty("timestampUtc").GetString(), Does.EndWith("Z"));
            Assert.That(entry.GetProperty("eventCategory").GetString(), Is.EqualTo("boss"));
            Assert.That(entry.GetProperty("character").GetString(), Is.EqualTo("DragonSlayer"));
            Assert.That(entry.GetProperty("sourceLabel").GetString(), Is.EqualTo("boss"));
            Assert.That(entry.GetProperty("isFunModeCopy").GetBoolean(), Is.False);

            Assert.That(itemJson.GetProperty("group").GetByte(), Is.EqualTo(0));
            Assert.That(itemJson.GetProperty("number").GetInt16(), Is.EqualTo(19));
            Assert.That(itemJson.GetProperty("nameEn").GetString(), Is.EqualTo("Divine Sword"));
            Assert.That(itemJson.GetProperty("nameVi").GetString(), Is.EqualTo("Thần Kiếm"));
            Assert.That(itemJson.GetProperty("level").GetByte(), Is.EqualTo(13));
            Assert.That(itemJson.GetProperty("hasSkill").GetBoolean(), Is.True);
            Assert.That(itemJson.GetProperty("hasLuck").GetBoolean(), Is.True);
            Assert.That(itemJson.GetProperty("optionLevel").GetByte(), Is.EqualTo(4));
            Assert.That(itemJson.GetProperty("excellentOptions").GetArrayLength(), Is.EqualTo(1));
            Assert.That(itemJson.GetProperty("ancientSetName").GetString(), Is.EqualTo("Hyon"));
            Assert.That(itemJson.GetProperty("harmonyOption").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(itemJson.GetProperty("hasGuardianOption").GetBoolean(), Is.True);
            Assert.That(itemJson.GetProperty("socketOptions").GetArrayLength(), Is.EqualTo(1));
            Assert.That(itemJson.GetProperty("classCodes")[0].GetString(), Is.EqualTo("DK"));
        });
    }

    /// <summary>Storage enforces retention 1..30 (default 7), 500 ring buffer, 4,096 async queue, 20,000 entries/day, 10 MB/day, and corrupt-line skipping.</summary>
    [Test]
    public void StorageBoundsEnforceRetentionQueueRingDailyEntryAndByteCaps()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-trail-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PublicItemTrailStore(tempRoot, retentionDays: 999);
            Assert.That(store.RetentionDays, Is.EqualTo(PublicItemTrailStore.MaxRetentionDays));
            store.RetentionDays = 0;
            Assert.That(store.RetentionDays, Is.EqualTo(PublicItemTrailStore.MinRetentionDays));
            store.RetentionDays = PublicItemTrailStore.DefaultRetentionDays;
            Assert.That(store.RetentionDays, Is.EqualTo(7));

            var day = new DateTime(2027, 1, 10, 8, 0, 0, DateTimeKind.Utc);
            for (var i = 0; i < PublicItemTrailStore.WriteQueueCapacity + 25; i++)
            {
                store.TryEnqueue(new PublicItemTrailRecord
                {
                    TimestampUtc = day.AddMilliseconds(i),
                    Realm = "s6",
                    EventCategory = PublicItemTrailCategories.Pickup,
                    Character = "Runner",
                    SourceLabel = "floor",
                    Item = new PublicItemTrailItemSummary { NameEn = $"Item{i}" },
                });
            }

            Assert.Multiple(() =>
            {
                Assert.That(store.PendingWriteCount, Is.EqualTo(PublicItemTrailStore.WriteQueueCapacity));
                Assert.That(store.DroppedWriteCount, Is.EqualTo(25));
                Assert.That(store.RecentCount, Is.EqualTo(PublicItemTrailStore.RecentRingCapacity));
            });

            // Flush all queued records; verify zero duplication when reading disk + queue.
            var flushed = store.FlushQueue();
            Assert.Multiple(() =>
            {
                Assert.That(flushed, Is.EqualTo(PublicItemTrailStore.WriteQueueCapacity));
                Assert.That(store.PendingWriteCount, Is.Zero);
                Assert.That(store.ReadRange("s6"), Has.Count.EqualTo(PublicItemTrailStore.WriteQueueCapacity));
            });

            // Verify 20,000 entries/day cap on s6.
            var batchRemaining = PublicItemTrailStore.MaxEntriesPerDay - flushed + 50;
            for (var i = 0; i < batchRemaining; i++)
            {
                store.TryEnqueue(new PublicItemTrailRecord
                {
                    TimestampUtc = day,
                    Realm = "s6",
                    EventCategory = PublicItemTrailCategories.Drop,
                    Character = "C",
                    SourceLabel = "m",
                    Item = new PublicItemTrailItemSummary { NameEn = "X" },
                });
                if (store.PendingWriteCount >= 2_000)
                {
                    store.FlushQueue();
                }
            }

            store.FlushQueue();
            Assert.Multiple(() =>
            {
                Assert.That(store.SkippedForDailyCapCount, Is.EqualTo(50));
                Assert.That(store.ReadRange("s6"), Has.Count.EqualTo(PublicItemTrailStore.MaxEntriesPerDay));
            });

            // Verify 10 MB/day cap on s9 using large payloads.
            var bigName = new string('B', 20_000);
            var bigWrites = 0;
            while (bigWrites < 600)
            {
                store.TryEnqueue(new PublicItemTrailRecord
                {
                    TimestampUtc = day,
                    Realm = "s9",
                    EventCategory = PublicItemTrailCategories.Drop,
                    Character = "Big",
                    SourceLabel = "m",
                    Item = new PublicItemTrailItemSummary { NameEn = bigName },
                });
                bigWrites++;
                if (store.PendingWriteCount >= 50)
                {
                    store.FlushQueue();
                }
            }

            store.FlushQueue();
            var s9File = Path.Combine(tempRoot, "s9", "2027-01-10.jsonl");
            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(s9File), Is.True);
                Assert.That(new FileInfo(s9File).Length, Is.LessThanOrEqualTo(PublicItemTrailStore.MaxBytesPerDay));
                Assert.That(store.SkippedForDailyCapCount, Is.GreaterThan(50));
            });

            // Corrupt line is skipped cleanly without losing valid rows.
            var corruptDir = Path.Combine(tempRoot, "arena");
            Directory.CreateDirectory(corruptDir);
            File.WriteAllText(
                Path.Combine(corruptDir, "2027-01-10.jsonl"),
                "{bad-json}\n" + JsonSerializer.Serialize(new PublicItemTrailRecord
                {
                    TimestampUtc = day,
                    Realm = "arena",
                    EventCategory = PublicItemTrailCategories.PlayerKill,
                    Character = "Duelist",
                    SourceLabel = "arena",
                    Item = new PublicItemTrailItemSummary { NameEn = "Defeated" },
                }) + "\n");
            Assert.That(store.ReadRange("arena"), Has.Count.EqualTo(1));

            // Retention pruning deletes files strictly older than 7 days.
            File.WriteAllText(Path.Combine(corruptDir, "2027-01-01.jsonl"), "{}\n");
            var deleted = store.PruneExpired(day);
            Assert.Multiple(() =>
            {
                Assert.That(deleted, Is.EqualTo(1));
                Assert.That(File.Exists(Path.Combine(corruptDir, "2027-01-01.jsonl")), Is.False);
                Assert.That(File.Exists(Path.Combine(corruptDir, "2027-01-10.jsonl")), Is.True);
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>Provisional route constant lives in HnmoWebRoutes and is non-empty.</summary>
    [Test]
    public void RouteTableDefinesPublicItemTrailConstant()
    {
        Assert.That(HnmoWebRoutes.PublicItemTrail, Is.EqualTo("/api/public/item-trail"));
    }

    private static Model.Item CreateRichTestItem(Guid serial)
    {
        var dkClass = new Model.CharacterClass { Number = 16, Name = "Dark Knight" };
        var def = new Model.ItemDefinition
        {
            Group = 0,
            Number = 19,
            Name = "Divine Sword||vi=Thần Kiếm",
        };
        def.QualifiedCharacters.Add(dkClass);

        var item = new Model.Item
        {
            Definition = def,
            Level = 13,
            Durability = 80,
            HasSkill = true,
            SocketCount = 1,
            Serial = serial,
        };
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.Luck }, Level = 1 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.Option }, Level = 4 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.Excellent }, Level = 1 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.HarmonyOption }, Level = 2 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.GuardianOption }, Level = 1 });
        item.ItemOptions.Add(new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.SocketOption }, Level = 5, Index = 0 });
        item.ItemSetGroups.Add(new Model.ItemOfItemSet { ItemSetGroup = new Model.ItemSetGroup { Name = "Hyon" } });
        return item;
    }

    private static async Task<(int StatusCode, string Body)> InvokeEndpointAsync(
        PublicItemTrailService? service,
        string queryString,
        IPAddress? remoteIp = null)
    {
        var (status, body, _) = await InvokeEndpointWithHeadersAsync(service, queryString, remoteIp).ConfigureAwait(false);
        return (status, body);
    }

    private static async Task<(int StatusCode, string Body, string? RetryAfter)> InvokeEndpointWithHeadersAsync(
        PublicItemTrailService? service,
        string queryString,
        IPAddress? remoteIp = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (service is not null)
        {
            services.AddSingleton(service);
        }

        await using var provider = services.BuildServiceProvider();
        var ctx = new DefaultHttpContext
        {
            RequestServices = provider,
        };
        ctx.Request.QueryString = new QueryString(queryString);
        ctx.Connection.RemoteIpAddress = remoteIp ?? IPAddress.Loopback;
        using var bodyStream = new MemoryStream();
        ctx.Response.Body = bodyStream;

        var result = await PublicItemTrailEndpoint.HandleAsync(ctx).ConfigureAwait(false);
        await result.ExecuteAsync(ctx).ConfigureAwait(false);

        bodyStream.Position = 0;
        using var reader = new StreamReader(bodyStream);
        var json = await reader.ReadToEndAsync().ConfigureAwait(false);
        var retryAfter = ctx.Response.Headers.RetryAfter.FirstOrDefault();
        return (ctx.Response.StatusCode, json, retryAfter);
    }

    private sealed class ToggleGate(bool allowed) : IHubFeatureGate
    {
        public bool Allowed { get; set; } = allowed;

        public bool IsAllowed(string feature)
            => this.Allowed && string.Equals(feature, ActivityLogSettings.PublicItemTrailPolicyFeatureKey, StringComparison.Ordinal);
    }

    private sealed class FakeClock(DateTime initialUtc) : IClock
    {
        private DateTime _nowUtc = DateTime.SpecifyKind(initialUtc, DateTimeKind.Utc);
        private long _timestamp;

        public DateTime UtcNow => this._nowUtc;

        public long GetTimestamp() => this._timestamp;

#pragma warning disable VSTHRD200 // The name is part of the IClock contract.
        public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            this.Advance(delay);
            return Task.CompletedTask;
        }
#pragma warning restore VSTHRD200

        public void Advance(TimeSpan delta)
        {
            this._nowUtc += delta;
            this._timestamp += (long)(delta.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        }
    }

    private sealed class BlockingPersistence(ManualResetEventSlim entered, ManualResetEventSlim release) : IActivityLogPersistence
    {
        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
        {
        }

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return [];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc) => 0;
    }
}
