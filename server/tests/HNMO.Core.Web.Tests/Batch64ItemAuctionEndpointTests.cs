// <copyright file="Batch64ItemAuctionEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests for Batch #64 Point 1: anonymous, non-cached public auction listing endpoint and strict zero-leakage schema.</summary>
[TestFixture]
internal sealed class Batch64ItemAuctionEndpointTests
{
    private static readonly string[] ExpectedEntryProperties =
    [
        "bidCount",
        "currency",
        "currentBid",
        "endsAtUnixMs",
        "excellentMask",
        "group",
        "hasLuck",
        "hasSkill",
        "iconUrl",
        "level",
        "nameEn",
        "nameVi",
        "number",
        "optionLevel",
        "sellerCharacterName",
        "startingPrice",
    ];

    /// <summary>Verifies community-off hidden response (404), page/system-off v1 response (200), active max-100 soonest-first response, seller-name toggle, no-store header, and zero PII/ID leakage.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PublicAuctionEndpointEnforcesVisibilityNoStoreSchemaAndPrivacyAsync()
    {
        var store = new JsonStateStore();
        var cfg = new ItemAuctionConfiguration
        {
            Enabled = false,
            CommunityPagesEnabled = false,
            PublicPageEnabled = false,
            ShowSellerName = false,
            FileName = "pub-auction-test.json",
        };
        var service = new ItemAuctionService(store, cfg);

        var defs = new List<ItemDefinition>
        {
            new() { Group = 0, Number = 14, Width = 1, Height = 1, Name = "Dragon Sword" },
        };

        const string secretSellerLogin = "secretSellerXYZ";
        const string secretBidderLogin = "secretBidderXYZ";
        const string secretBidderChar = "SecretBidderChar";
        var secretSerial = Guid.NewGuid();
        var secretStorageId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        // Seed 105 active unexpired auctions + 1 expired auction.
        store.Update<ItemAuctionState>(cfg.FileName, ItemAuctionService.SectionKey, _ => new ItemAuctionState
        {
            Auctions = Enumerable.Range(1, 105).Select(i => new ItemAuctionRecord
            {
                Id = $"auc-{i:D3}",
                SellerLogin = secretSellerLogin,
                SellerCharacterName = "VisibleSellerChar",
                Group = 0,
                Number = 14,
                Level = 9,
                OriginId = secretSerial,
                HeldStorageId = secretStorageId,
                ItemSnapshot = new MarketItemSnapshot
                {
                    Group = 0,
                    Number = 14,
                    Level = 9,
                    HasSkill = true,
                    Serial = secretSerial,
                    Options =
                    [
                        new() { OptionTypeId = ItemOptionTypes.Luck.Id, Number = 0, Level = 0 },
                        new() { OptionTypeId = ItemOptionTypes.Option.Id, Number = 0, Level = 4 },
                        new() { OptionTypeId = ItemOptionTypes.Excellent.Id, Number = 1, Level = 0 },
                        new() { OptionTypeId = ItemOptionTypes.Excellent.Id, Number = 3, Level = 0 },
                    ],
                },
                Currency = "Zen",
                StartingPrice = 1_000 + i,
                CurrentBid = 2_000 + i,
                HighestBidderLogin = secretBidderLogin,
                HighestBidderCharacterName = secretBidderChar,
                BidCount = 2,
                CreatedAtUtc = now.AddMinutes(-10),
                EndsAtUtc = now.AddMinutes(10 + (105 - i)),
                Status = ItemAuctionStatus.Active,
            }).Concat(
            [
                new ItemAuctionRecord
                {
                    Id = "expired-1",
                    SellerLogin = secretSellerLogin,
                    Group = 0,
                    Number = 14,
                    Level = 0,
                    Currency = "Zen",
                    StartingPrice = 500,
                    EndsAtUtc = now.AddMinutes(-1),
                    Status = ItemAuctionStatus.Active,
                },
            ]).ToList(),
        });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(service);
        builder.Services.AddSingleton<IReadOnlyCollection<ItemDefinition>>(defs);
        builder.Services.AddAdminPanel(builder.Configuration);

        await using var app = builder.Build();
        app.MapAdminPanel();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            // 1. Community pages off -> 404 hidden with Cache-Control: no-store.
            using (var hiddenRes = await client.GetAsync(PublicAuctionEndpoint.RoutePath).ConfigureAwait(false))
            {
                Assert.Multiple(() =>
                {
                    Assert.That(hiddenRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                    Assert.That(hiddenRes.Headers.CacheControl?.NoStore, Is.True);
                });
            }

            // 2. Community on, auction page/system off -> 200 { v:1, enabled:false, shown:true }.
            cfg.CommunityPagesEnabled = true;
            using (var offRes = await client.GetAsync(PublicAuctionEndpoint.RoutePath).ConfigureAwait(false))
            {
                var offJson = await offRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(offJson);
                Assert.Multiple(() =>
                {
                    Assert.That(offRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(offRes.Headers.CacheControl?.NoStore, Is.True);
                    Assert.That(doc.RootElement.GetProperty("v").GetInt32(), Is.EqualTo(1));
                    Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
                    Assert.That(doc.RootElement.GetProperty("shown").GetBoolean(), Is.True);
                    Assert.That(doc.RootElement.GetProperty("auctions").GetArrayLength(), Is.Zero);
                });
            }

            // 3. Enabled + ShowSellerName = false -> max 100, soonest-ending first, exact 16-field allowlist, zero leakage.
            cfg.PublicPageEnabled = true;
            cfg.Enabled = true;
            using (var onRes = await client.GetAsync(PublicAuctionEndpoint.RoutePath).ConfigureAwait(false))
            {
                var body = await onRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(onRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(onRes.Headers.CacheControl?.NoStore, Is.True);
                    Assert.That(body, Does.Not.Contain(secretSellerLogin));
                    Assert.That(body, Does.Not.Contain(secretBidderLogin));
                    Assert.That(body, Does.Not.Contain(secretBidderChar));
                    Assert.That(body, Does.Not.Contain("VisibleSellerChar"));
                    Assert.That(body, Does.Not.Contain(secretSerial.ToString()));
                    Assert.That(body, Does.Not.Contain(secretStorageId.ToString()));
                });

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var auctions = root.GetProperty("auctions");
                Assert.Multiple(() =>
                {
                    Assert.That(root.GetProperty("v").GetInt32(), Is.EqualTo(1));
                    Assert.That(root.GetProperty("enabled").GetBoolean(), Is.True);
                    Assert.That(root.GetProperty("shown").GetBoolean(), Is.True);
                    Assert.That(root.GetProperty("showSellerName").GetBoolean(), Is.False);
                    Assert.That(root.GetProperty("serverTimeUnixMs").GetInt64(), Is.GreaterThan(0));
                    Assert.That(auctions.GetArrayLength(), Is.EqualTo(100));

                    var first = auctions[0];
                    var second = auctions[1];
                    var propNames = first.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                    Assert.That(propNames, Is.EqualTo(ExpectedEntryProperties));
                    Assert.That(first.GetProperty("endsAtUnixMs").GetInt64(), Is.LessThanOrEqualTo(second.GetProperty("endsAtUnixMs").GetInt64()));
                    Assert.That(first.GetProperty("hasSkill").GetBoolean(), Is.True);
                    Assert.That(first.GetProperty("hasLuck").GetBoolean(), Is.True);
                    Assert.That(first.GetProperty("optionLevel").GetInt32(), Is.EqualTo(4));
                    Assert.That(first.GetProperty("excellentMask").GetInt32(), Is.EqualTo(0b101));
                    Assert.That(first.GetProperty("iconUrl").GetString(), Is.EqualTo("/item-icons/items/item_0_14_9_e.png"));
                    Assert.That(first.GetProperty("nameEn").GetString(), Is.EqualTo("Dragon Sword"));
                    Assert.That(first.GetProperty("sellerCharacterName").GetString(), Is.Empty);
                });
            }

            // 4. ShowSellerName = true -> exposes seller character name only; bidder & account logins remain hidden.
            cfg.ShowSellerName = true;
            using (var namedRes = await client.GetAsync(PublicAuctionEndpoint.RoutePath).ConfigureAwait(false))
            {
                var body = await namedRes.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                Assert.Multiple(() =>
                {
                    Assert.That(body, Does.Not.Contain(secretSellerLogin));
                    Assert.That(body, Does.Not.Contain(secretBidderLogin));
                    Assert.That(body, Does.Not.Contain(secretBidderChar));
                    Assert.That(doc.RootElement.GetProperty("showSellerName").GetBoolean(), Is.True);
                    Assert.That(doc.RootElement.GetProperty("auctions")[0].GetProperty("sellerCharacterName").GetString(), Is.EqualTo("VisibleSellerChar"));
                });
            }

            // 5. POST is rejected (read-only).
            using var postRes = await client.PostAsync(PublicAuctionEndpoint.RoutePath, new StringContent("{}")).ConfigureAwait(false);
            Assert.That(postRes.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Lock _lock = new();
        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            lock (this._lock)
            {
                var key = (fileName ?? string.Empty, sectionKey);
                var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
                var next = mutator(existing);
                this._raw[key] = JsonSerializer.Serialize(next, Options);
                return next;
            }
        }
    }
}
