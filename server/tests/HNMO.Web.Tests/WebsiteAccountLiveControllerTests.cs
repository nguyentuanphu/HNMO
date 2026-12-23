// <copyright file="WebsiteAccountLiveControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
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
        Assert.That(ReadJsonProperty(obj.Value!, "error"), Is.EqualTo(LiveErrorCodes.GoogleAuthRequired));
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
        Assert.That(ReadJsonProperty(blocked.Value!, "error"), Is.EqualTo(LiveErrorCodes.VipTierRequired));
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
        Assert.That(ReadJsonProperty(second.Value!, "error"), Is.EqualTo(LiveErrorCodes.RateLimited));
    }

    /// <summary>Verifies loot filter validation, control pre-rate-limit validation, length bounds, optional unsubscribe character, and watchLive authorization.</summary>
    [Test]
    public async Task LiveController_ValidatesFiltersActionsLengthsAndWatchLiveVipAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 1);
        var cfgStore = new LiveViewConfigStore();
        cfgStore.Save(new LiveViewConfig { WatchLiveVipTier = 2 });
        var alertStore = new LiveAlertSubscriptionStore();
        var controller = CreateController(server, cfgStore: cfgStore, alertStore: alertStore);

        var badFilter = await controller.LootAsync(new WebsiteLiveQueryRequest("alice", null, "Hero", Filter: "bogus")) as ObjectResult;
        Assert.That(badFilter!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        Assert.That(ReadJsonProperty(badFilter.Value!, "error"), Is.EqualTo(LiveErrorCodes.InvalidRequest));

        var tooLong = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "VeryLongName", "toggle_pickup")) as ObjectResult;
        Assert.That(tooLong!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

        // Invalid action and missing confirm must NOT consume the rate limit.
        var badAction = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "drop_all")) as ObjectResult;
        Assert.That(badAction!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        var noConfirm = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "stop_offlevel", Confirm: false)) as ObjectResult;
        Assert.That(noConfirm!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        var validControl = await controller.ControlAsync(new WebsiteLiveControlRequest("alice", null, "Hero", "toggle_pickup", PickupEnabled: false)) as OkObjectResult;
        Assert.That(validControl!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var watchDenied = await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as ObjectResult;
        Assert.That(watchDenied!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonProperty(watchDenied.Value!, "error"), Is.EqualTo(LiveErrorCodes.VipTierRequired));

        cfgStore.Save(new LiveViewConfig { WatchLiveVipTier = 1 });
        var watchOk = await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as OkObjectResult;
        Assert.That(watchOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var unsub = controller.AlertsUnsubscribe(new WebsiteLiveAlertRequest("alice", null, null, "https://fcm.googleapis.com/fcm/send/x")) as OkObjectResult;
        Assert.That(unsub!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Verifies <c>history</c> and <c>alerts/subscribe</c> allow persisted owned characters when offline and reject banned/bot accounts.</summary>
    [Test]
    public async Task HistoryAndAlertsSubscribe_AllowPersistedOwnershipAndRejectBannedOrBotAsync()
    {
        var server = new FakeLiveServer("s6", "other", "Other", mode: "offlevel", vipLevel: 2);
        var cfgStore = new LiveViewConfigStore();
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 0, PushVipTier = 0 });
        var aliceAcct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "alice",
            State = AccountState.Normal,
            IsBot = false,
            Characters = { new HNMO.Persistence.BasicModel.Character { Name = "Hero" } },
        };
        var bannedAcct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "banned1",
            State = AccountState.TemporarilyBanned,
            IsBot = false,
            Characters = { new HNMO.Persistence.BasicModel.Character { Name = "BanHero" } },
        };
        var playerCtx = new Mock<IPlayerContext>();
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("banned1", It.IsAny<CancellationToken>())).ReturnsAsync(bannedAcct);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerCtx.Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());

        var controller = CreateController(server, cfgStore: cfgStore, persistence: persistence.Object, configurations: configs.Object);
        var histOk = await controller.HistoryAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as OkObjectResult;
        Assert.That(histOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var p256Bytes = new byte[65];
        p256Bytes[0] = 0x04;
        var p256 = Convert.ToBase64String(p256Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var auth = Convert.ToBase64String(new byte[16]).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var subOk = await controller.AlertsSubscribeAsync(new WebsiteLiveAlertRequest("alice", null, "Hero", "https://fcm.googleapis.com/fcm/send/off-1", p256, auth, "en", ["Died"])) as OkObjectResult;
        Assert.That(subOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var bannedHist = await controller.HistoryAsync(new WebsiteLiveQueryRequest("banned1", null, "BanHero")) as ObjectResult;
        Assert.That(bannedHist!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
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

    /// <summary>One update has the state, the small map and the news; each part only for its VIP level.</summary>
    /// <param name="vipLevel">The VIP level of the player.</param>
    /// <param name="hasState">Whether the values are there.</param>
    /// <param name="hasMap">Whether the small map is there.</param>
    [TestCase(0, false, true)]
    [TestCase(1, true, true)]
    public async Task Update_HasOnlyThePartsOfTheVipLevelAsync(int vipLevel, bool hasState, bool hasMap)
    {
        var settings = new LiveViewConfigStore();
        settings.Save(new LiveViewConfig { StatsLootVipTier = 1, MinimapVipTier = 0 });
        var controller = CreateController(new FakeLiveServer("s6", "alice", "Hero", "offlevel", vipLevel), cfgStore: settings);
        var result = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", "old", 3, 4)).ConfigureAwait(false);

        var update = JsonSerializer.SerializeToElement(((OkObjectResult)result).Value);
        Assert.Multiple(() =>
        {
            Assert.That(update.GetProperty("state").ValueKind, Is.EqualTo(hasState ? JsonValueKind.Object : JsonValueKind.Null));
            Assert.That(update.GetProperty("news").ValueKind, Is.EqualTo(hasState ? JsonValueKind.Object : JsonValueKind.Null));
            Assert.That(update.GetProperty("minimap").ValueKind, Is.EqualTo(hasMap ? JsonValueKind.Object : JsonValueKind.Null));
        });
    }

    /// <summary>Without the VIP level for any part, the update is refused with the reason.</summary>
    [Test]
    public async Task Update_WithoutAnyAllowedPart_IsRefusedAsync()
    {
        var controller = CreateController(new FakeLiveServer("s6", "alice", "Hero", "offlevel", 0));
        var result = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero")).ConfigureAwait(false);
        Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
    }

    /// <summary>The view is written frame by frame, with kind and length, and is closed at the end.</summary>
    [Test]
    public async Task Spectate_WritesTheFramesAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", "offlevel", 1);
        var controller = CreateController(server);
        var body = new MemoryStream();
        controller.Response.Body = body;
        var result = await controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.InstanceOf<EmptyResult>());
            Assert.That(body.ToArray(), Is.EqualTo(new byte[] { 1, 0, 0, 0, 2, 0x7B, 0x7D, 0, 0, 0, 0, 3, 0xC1, 3, 0x14 }));
            Assert.That(server.IsViewClosed, Is.True);
        });
    }

    /// <summary>An open view doesn't hold up the end of the program.</summary>
    [Test]
    public async Task Spectate_EndsWhenTheProgramStopsAsync()
    {
        using var stopping = new CancellationTokenSource();
        var lifetime = new Mock<Microsoft.Extensions.Hosting.IHostApplicationLifetime>();
        lifetime.SetupGet(l => l.ApplicationStopping).Returns(stopping.Token);
        var services = new Mock<IServiceProvider>();
        services.Setup(s => s.GetService(typeof(Microsoft.Extensions.Hosting.IHostApplicationLifetime))).Returns(lifetime.Object);
        var server = new FakeLiveServer("s6", "alice", "Hero", "offlevel", 1) { IsViewEndless = true };
        var controller = CreateController(server);
        controller.HttpContext.RequestServices = services.Object;
        controller.Response.Body = new MemoryStream();
        var viewing = controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")).AsTask();
        await Task.WhenAny(viewing, Task.Delay(200)).ConfigureAwait(false);
        Assert.That(viewing.IsCompleted, Is.False);
        await stopping.CancelAsync().ConfigureAwait(false);
        Assert.That(await viewing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.InstanceOf<EmptyResult>());
        Assert.That(server.IsViewClosed, Is.True);
    }

    /// <summary>VIP which the host gave to the account counts also while its character isn't in the game.</summary>
    /// <param name="hasVip">Whether the account has VIP.</param>
    /// <param name="status">The expected status.</param>
    [TestCase(true, StatusCodes.Status200OK)]
    [TestCase(false, StatusCodes.Status403Forbidden)]
    public async Task History_CountsTheVipOfAStoredAccountAsync(bool hasVip, int status)
    {
        var account = new HNMO.Persistence.BasicModel.Account { LoginName = "alice", Characters = { new HNMO.Persistence.BasicModel.Character { Name = "Hero" } } };
        if (hasVip)
        {
            account.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(HNMO.GameLogic.Attributes.Stats.IsVip, 1));
        }

        var playerCtx = new Mock<IPlayerContext>();
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(account);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerCtx.Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
        var settings = new LiveViewConfigStore();
        settings.Save(new LiveViewConfig { StatsLootVipTier = 1 });
        var controller = CreateController(new FakeLiveServer("s6", "other", "Other", "offlevel", 1), cfgStore: settings, persistence: persistence.Object, configurations: configs.Object);
        var result = await controller.HistoryAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")).ConfigureAwait(false);
        Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(status));
    }

    /// <summary>A refusal of the game server keeps its reason.</summary>
    /// <param name="error">The error code.</param>
    /// <param name="status">The expected status.</param>
    [TestCase(LiveErrorCodes.SpectatorLimitReached, StatusCodes.Status429TooManyRequests)]
    [TestCase(LiveErrorCodes.CharacterNotFound, StatusCodes.Status404NotFound)]
    [TestCase(LiveErrorCodes.SpectatorStreamUnavailable, StatusCodes.Status503ServiceUnavailable)]
    public async Task Spectate_KeepsTheReasonOfARefusalAsync(string error, int status)
    {
        var controller = CreateController(new FakeLiveServer("s6", "alice", "Hero", "offlevel", 1) { SpectatorError = error });
        var result = await controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")).ConfigureAwait(false);
        Assert.That(((ObjectResult)result).StatusCode, Is.EqualTo(status));
        Assert.That(ReadJsonProperty(((ObjectResult)result).Value!, "error"), Is.EqualTo(error));
    }

    private static WebsiteAccountLiveController CreateController(
        FakeLiveServer server,
        string? authMethod = "google",
        LiveViewConfigStore? cfgStore = null,
        LiveAlertSubscriptionStore? alertStore = null,
        IPersistenceContextProvider? persistence = null,
        IDataSource<GameConfiguration>? configurations = null)
    {
        var provider = new FakeServerProvider(server);
        var controller = new WebsiteAccountLiveController(
            provider,
            NullLogger<WebsiteAccountLiveController>.Instance,
            cfgStore ?? new LiveViewConfigStore(),
            alertStore ?? new LiveAlertSubscriptionStore(),
            new LiveDailyHistoryStore(),
            persistence,
            configurations);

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

        public string? SpectatorError { get; init; }

        public bool IsViewClosed { get; private set; }

        public bool IsViewEndless { get; init; }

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

        public ValueTask<LiveMinimapSnapshot?> GetLiveMinimapAsync(string loginName, string targetCharacter, CancellationToken cancellationToken)
            => ValueTask.FromResult<LiveMinimapSnapshot?>(new LiveMinimapSnapshot(0, "Lorencia", 125, 125, [], DateTimeOffset.UtcNow));

        public ValueTask<LiveCharacterNews?> GetLiveNewsAsync(string loginName, string targetCharacter, string? sessionId, long lootAfter, long alertsAfter, CancellationToken cancellationToken)
            => ValueTask.FromResult<LiveCharacterNews?>(new LiveCharacterNews("new", [], lootAfter, [], alertsAfter));

        public ValueTask<LiveSpectatorOpenResult> OpenLiveSpectatorAsync(string loginName, string targetCharacter, string realmKey, CancellationToken cancellationToken)
            => ValueTask.FromResult(this.SpectatorError is { } error
                ? new LiveSpectatorOpenResult(null, error)
                : new LiveSpectatorOpenResult(new FakeView(this.IsViewEndless, () => this.IsViewClosed = true), null));

        private sealed class FakeView(bool isEndless, Action closed) : ILiveSpectatorStream
        {
            public async IAsyncEnumerable<LiveSpectatorFrame> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
            {
                await Task.Yield();
                yield return new LiveSpectatorFrame(LiveSpectatorFrameKind.Message, "{}"u8.ToArray());
                yield return new LiveSpectatorFrame(LiveSpectatorFrameKind.Packet, new byte[] { 0xC1, 3, 0x14 });
                if (isEndless)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                }
            }

            public ValueTask DisposeAsync()
            {
                closed();
                return ValueTask.CompletedTask;
            }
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
