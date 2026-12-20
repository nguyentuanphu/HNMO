// <copyright file="WebsiteAccountLiveControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="WebsiteAccountLiveController"/> across all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteAccountLiveControllerTests
{
    [SetUp]
    public void SetUp() => WebsiteAccountLiveController.ResetRateLimitsForTests();

    /// <summary>Verifies non-Google sessions are refused with 403 google_signin_required.</summary>
    /// <param name="headerValue">Incoming auth method header value (null = missing).</param>
    [TestCase(null)]
    [TestCase("password")]
    public async Task State_WithoutGoogleAuthHeader_Returns403Async(string? headerValue)
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 3);
        var controller = CreateController(server, authMethod: headerValue);

        var result = await controller.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero"));
        var obj = result as ObjectResult;

        Assert.That(obj, Is.Not.Null);
        Assert.That(obj!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonProperty(obj.Value!, "error"), Is.EqualTo("google_signin_required"));
    }

    /// <summary>Verifies disabled host config refuses access with 403 live_view_disabled.</summary>
    [Test]
    public async Task State_WhenDisabledByHost_Returns403Async()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 3);
        var cfgStore = new LiveViewConfigStore();
        cfgStore.Save(new LiveViewConfig { Enabled = false });
        var controller = CreateController(server, cfgStore: cfgStore);

        var result = await controller.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero"));
        var obj = result as ObjectResult;

        Assert.That(obj!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonProperty(obj.Value!, "error"), Is.EqualTo(LiveErrorCodes.LiveViewDisabled));
    }

    /// <summary>Verifies default VIP tier 1 rejects VIP 0 accounts and tier 0 allows them free.</summary>
    [Test]
    public async Task State_EnforcesConfigurableVipTierAndZeroFreeAsync()
    {
        var server = new FakeLiveServer("s9", "alice", "Hero", mode: "offlevel", vipLevel: 0);
        var cfgStore = new LiveViewConfigStore();
        var controller = CreateController(server, cfgStore: cfgStore);

        var blocked = await controller.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as ObjectResult;
        Assert.That(blocked, Is.Not.Null);
        Assert.That(blocked!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonProperty(blocked.Value!, "error"), Is.EqualTo("vip_required"));
        Assert.That(ReadJsonInt(blocked.Value!, "requiredVipLevel"), Is.EqualTo(1));
        Assert.That(ReadJsonInt(blocked.Value!, "currentVipLevel"), Is.EqualTo(0));

        // Host sets statsLoot tier to 0 (free).
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 0 });
        var freeOk = await controller.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as OkObjectResult;
        Assert.That(freeOk, Is.Not.Null);
        Assert.That(freeOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Verifies non-owner or unknown character returns 404 character_not_found.</summary>
    [Test]
    public async Task State_ForUnownedCharacter_Returns404Async()
    {
        var server = new FakeLiveServer("arena", "alice", "Hero", mode: "offlevel", vipLevel: 2);
        var controller = CreateController(server);

        var result = await controller.StateAsync(new WebsiteLiveQueryRequest("bob", null, "Hero")) as ObjectResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(ReadJsonProperty(result.Value!, "error"), Is.EqualTo(LiveErrorCodes.CharacterNotFound));
    }

    /// <summary>Verifies online characters refuse controls with 409 not_offlevel.</summary>
    [Test]
    public async Task Control_OnOnlineCharacter_Returns409NotOfflevelAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "online", vipLevel: 2);
        var controller = CreateController(server);

        var result = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "stop_offlevel", Confirm: true)) as ObjectResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
        Assert.That(ReadJsonProperty(result.Value!, "error"), Is.EqualTo(LiveErrorCodes.NotOfflevel));
    }

    /// <summary>Verifies destructive controls without confirm return 400 confirm_required.</summary>
    [Test]
    public async Task Control_WithoutConfirm_Returns400ConfirmRequiredAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2);
        var controller = CreateController(server);

        var result = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "stop_offlevel", Confirm: false)) as ObjectResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        Assert.That(ReadJsonProperty(result.Value!, "error"), Is.EqualTo(LiveErrorCodes.ConfirmRequired));
    }

    /// <summary>Verifies 3-second per-character control cooldown returns 429 rate_limited.</summary>
    [Test]
    public async Task Control_RapidRepeat_Returns429RateLimitedAsync()
    {
        var server = new FakeLiveServer("classic", "alice", "Hero", mode: "offlevel", vipLevel: 2);
        var controller = CreateController(server);

        var first = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "toggle_pickup", Confirm: false, PickupEnabled: false)) as OkObjectResult;
        Assert.That(first, Is.Not.Null);
        Assert.That(first!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var second = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "toggle_pickup", Confirm: false, PickupEnabled: true)) as ObjectResult;
        Assert.That(second, Is.Not.Null);
        Assert.That(second!.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
        Assert.That(ReadJsonProperty(second.Value!, "error"), Is.EqualTo("rate_limited"));
    }

    /// <summary>Verifies real-artwork metadata matches each owning realm (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    /// <param name="realm">Realm key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task State_ReturnsArtworkFieldsForAllFourRealmsAsync(string realm)
    {
        var prevOverride = WebsiteAccountLiveController.CurrentSeasonOverrideForTests;
        WebsiteAccountLiveController.CurrentSeasonOverrideForTests = () => realm;
        try
        {
            var server = new FakeLiveServer(realm, "alice", "Hero", mode: "offlevel", vipLevel: 1);
            var controller = CreateController(server);

            var ok = await controller.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as OkObjectResult;
            Assert.That(ok, Is.Not.Null);
            var json = JsonSerializer.SerializeToElement(ok!.Value!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.That(json.GetProperty("realm").GetString(), Is.EqualTo(realm));

            var item = json.GetProperty("bag").GetProperty("items")[0];
            Assert.That(item.GetProperty("slot").GetInt32(), Is.EqualTo(12));
            Assert.That(item.GetProperty("group").GetInt32(), Is.EqualTo(0));
            Assert.That(item.GetProperty("index").GetInt32(), Is.EqualTo(2));
            Assert.That(item.GetProperty("width").GetInt32(), Is.EqualTo(2));
            Assert.That(item.GetProperty("height").GetInt32(), Is.EqualTo(4));
            Assert.That(item.GetProperty("dataPack").GetString(), Is.EqualTo(realm));
        }
        finally
        {
            WebsiteAccountLiveController.CurrentSeasonOverrideForTests = prevOverride;
        }
    }

    /// <summary>Verifies controller declares Hub add-on requirement <c>ultimate-autoplay:live-view</c>.</summary>
    [Test]
    public void Controller_RequiresLiveViewHubFeature()
    {
        var attr = Attribute.GetCustomAttribute(typeof(WebsiteAccountLiveController), typeof(RequiresHubFeatureAttribute)) as RequiresHubFeatureAttribute;
        Assert.That(attr, Is.Not.Null);
        Assert.That(attr!.FeatureId, Is.EqualTo("ultimate-autoplay:live-view"));
    }

    private static WebsiteAccountLiveController CreateController(
        FakeLiveServer server,
        string? authMethod = "google",
        LiveViewConfigStore? cfgStore = null)
    {
        var provider = new FakeServerProvider(server);
        var controller = new WebsiteAccountLiveController(
            provider,
            NullLogger<WebsiteAccountLiveController>.Instance,
            cfgStore ?? new LiveViewConfigStore(),
            new LiveAlertSubscriptionStore(),
            new LiveDailyHistoryStore());

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        if (authMethod is not null)
        {
            http.Request.Headers[WebsiteAccountLiveController.AuthMethodHeaderName] = authMethod;
        }

        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private static string? ReadJsonProperty(object value, string name)
        => JsonSerializer.SerializeToElement(value).GetProperty(name).GetString();

    private static int ReadJsonInt(object value, string name)
        => JsonSerializer.SerializeToElement(value).GetProperty(name).GetInt32();

    private sealed class FakeServerProvider(IManageableServer server) : IServerProvider
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public IList<IManageableServer> Servers { get; } = [server];
    }

    private sealed class FakeLiveServer(string realm, string ownerLogin, string characterName, string mode, int vipLevel)
        : IManageableServer, IWebsiteAccountGameServer
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id => 1;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => $"Fake {realm}";

        public ServerType Type => ServerType.GameServer;

        public ServerState ServerState => ServerState.Started;

        public int MaximumConnections => 100;

        public int CurrentConnections => 1;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask StartAsync() => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        public ValueTask<WebsiteMissionsReply> ReadWebsiteMissionsAsync(WebsiteMissionSubject subject, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<WebsiteMissionsReply> ClaimWebsiteMissionsAsync(WebsiteMissionSubject subject, string action, string argument, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<LiveCharacterStateReply?> GetLiveCharacterStateAsync(string loginName, string targetCharacter, string realmKey, CancellationToken cancellationToken)
        {
            if (!string.Equals(loginName, ownerLogin, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(targetCharacter, characterName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<LiveCharacterStateReply?>(null);
            }

            var item = new LiveItemSnapshot(
                Slot: 12,
                GridX: 0,
                GridY: 0,
                Width: 2,
                Height: 4,
                Group: 0,
                Index: 2,
                Level: 9,
                Durability: 50,
                MaxDurability: 60,
                HasSkill: true,
                HasLuck: true,
                OptionLevel: 3,
                ExcellentFlags: 1,
                AncientSet: null,
                AncientBonus: 0,
                HarmonyOption: null,
                SocketCount: 0,
                SocketOptions: [],
                IsJewel: false,
                Rarity: "excellent",
                NameEn: "Rapier",
                NameVi: "Rapier",
                Options: ["+9", "Skill", "Luck"],
                Serial: "123",
                DataPack: realmKey);
            var state = new LiveCharacterState(
                CharacterName: characterName,
                Realm: realmKey,
                Mode: mode,
                Level: 320,
                MasterLevel: 10,
                MapId: 0,
                MapName: "Lorencia",
                X: 125,
                Y: 125,
                CurrentHealth: 800,
                MaxHealth: 1000,
                CurrentMana: 400,
                MaxMana: 500,
                CurrentZen: 500_000,
                PickupEnabled: true,
                ExpGained: 100_000,
                ExpPerHour: 200_000,
                ZenGained: 50_000,
                ZenSpent: 10_000,
                Kills: 42,
                Deaths: 0,
                TimeRemainingSeconds: 3600,
                TimeRemainingSource: "zen_runway",
                OfflineTimeEnding: false,
                UpdatedUtc: DateTimeOffset.UtcNow);
            return ValueTask.FromResult<LiveCharacterStateReply?>(new LiveCharacterStateReply(state, new LiveBagSnapshot(8, 8, 8, 64, false, [item]), true, vipLevel));
        }

        public ValueTask<LiveControlResult> ExecuteLiveControlAsync(string loginName, string targetCharacter, LiveControlRequest request, CancellationToken cancellationToken)
        {
            if (!string.Equals(loginName, ownerLogin, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(targetCharacter, characterName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(new LiveControlResult(false, 404, LiveErrorCodes.CharacterNotFound, false, false, "Not found."));
            }

            if (mode == "online")
            {
                return ValueTask.FromResult(new LiveControlResult(false, 409, LiveErrorCodes.NotOfflevel, true, false, "Character is online."));
            }

            if ((request.Action == "stop_offlevel" || request.Action == "return_to_town") && !request.Confirm)
            {
                return ValueTask.FromResult(new LiveControlResult(false, 400, LiveErrorCodes.ConfirmRequired, true, false, "Confirm required."));
            }

            return ValueTask.FromResult(new LiveControlResult(true, 200, null, request.PickupEnabled ?? false, request.Action != "toggle_pickup", "OK"));
        }
    }
}
