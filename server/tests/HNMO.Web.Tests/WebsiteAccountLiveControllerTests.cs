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
using HNMO.GameServer;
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
    public void SetUp()
    {
        WebsiteAccountLiveController.ResetRateLimitsForTests();
        WebsiteAccountLiveController.ResetAuthCacheForTests();
        WebsiteAccountLiveController.AuthClockForTests = TimeProvider.System;
    }

    /// <summary>Verifies missing/unknown auth headers return 401 and password sessions require a non-empty password.</summary>
    [Test]
    public async Task State_RequiresValidAuthHeaderAndAllowsPasswordAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 3);

        foreach (var headerValue in new string?[] { null, "bogus" })
        {
            var unauth = CreateController(server, authMethod: headerValue);
            var res = await unauth.StateAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero")) as ObjectResult;
            Assert.That(res, Is.Not.Null);
            Assert.That(res!.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        }

        var pwEmpty = CreateController(server, authMethod: "password");
        var emptyRes = await pwEmpty.StateAsync(new WebsiteLiveQueryRequest("alice", null, "Hero")) as ObjectResult;
        Assert.That(emptyRes!.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        var pwValid = CreateController(server, authMethod: "password");
        var okRes = await pwValid.StateAsync(new WebsiteLiveQueryRequest("alice", "pw-secret", "Hero")) as OkObjectResult;
        Assert.That(okRes, Is.Not.Null);
        Assert.That(okRes!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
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

        var unsub = await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("alice", null, null, "https://fcm.googleapis.com/fcm/send/x")) as OkObjectResult;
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

    /// <summary>Verifies password and Google sessions allow owned characters and refuse foreign characters, wrong passwords, and banned accounts on stats, map, stream, and all three controls.</summary>
    /// <param name="authMethod">Authenticated website session method (<c>password</c> or <c>google</c>).</param>
    [TestCase("password")]
    [TestCase("google")]
    public async Task PasswordAndGoogle_EnforceOwnershipBanAndPasswordValidityOnAllEndpointsAsync(string authMethod)
    {
        var aliceServer = new FakeLiveServer("s6", "alice", "AliceHero", mode: "offlevel", vipLevel: 2);
        var bobServer = new FakeLiveServer("s6", "bob", "BobHero", mode: "offlevel", vipLevel: 2);
        var bannedServer = new FakeLiveServer("s6", "banned", "BanHero", mode: "offlevel", vipLevel: 2);

        var aliceAcct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "alice",
            State = AccountState.Normal,
            IsBot = false,
            Characters = { new HNMO.Persistence.BasicModel.Character { Name = "AliceHero" } },
        };
        var bannedAcct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "banned",
            State = AccountState.Banned,
            IsBot = false,
            Characters = { new HNMO.Persistence.BasicModel.Character { Name = "BanHero" } },
        };

        var playerCtx = new Mock<IPlayerContext>();
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "alice-pw", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "wrong-pw", It.IsAny<CancellationToken>())).ReturnsAsync((HNMO.DataModel.Entities.Account?)null);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("banned", It.IsAny<CancellationToken>())).ReturnsAsync(bannedAcct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("banned", "ban-pw", It.IsAny<CancellationToken>())).ReturnsAsync((HNMO.DataModel.Entities.Account?)null);

        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerCtx.Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
        var cfgStore = new LiveViewConfigStore();
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 1, MinimapVipTier = 1, WatchLiveVipTier = 1, ControlsVipTier = 1, PushVipTier = 1 });

        var controller = CreateController(
            new FakeServerProvider(aliceServer, bobServer, bannedServer),
            authMethod: authMethod,
            cfgStore: cfgStore,
            persistence: persistence.Object,
            configurations: configs.Object);
        var pw = authMethod == "password" ? "alice-pw" : null;

        // 1. Owned character works across stats, map, loot, update, stream/spectate, history, alerts (all 3), and all 3 controls.
        var p256Bytes = new byte[65];
        p256Bytes[0] = 0x04;
        var p256 = Convert.ToBase64String(p256Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var auth = Convert.ToBase64String(new byte[16]).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.That(((ObjectResult)await controller.StateAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.MinimapAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.LootAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "AliceHero", Password: pw))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        controller.Response.Body = new MemoryStream();
        Assert.That(await controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero")), Is.InstanceOf<EmptyResult>());
        Assert.That(((ObjectResult)await controller.HistoryAsync(new WebsiteLiveQueryRequest("alice", pw, "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", pw, "AliceHero", null))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.AlertsSubscribeAsync(new WebsiteLiveAlertRequest("alice", pw, "AliceHero", "https://fcm.googleapis.com/fcm/send/owned-1", p256, auth, "en", ["Died"]))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("alice", pw, "AliceHero", "https://fcm.googleapis.com/fcm/send/owned-1"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        foreach (var (action, confirm) in new[] { ("toggle_pickup", false), ("return_to_town", true), ("stop_offlevel", true) })
        {
            WebsiteAccountLiveController.ResetRateLimitsForTests();
            Assert.That(((ObjectResult)await controller.ControlAsync(new WebsiteLiveControlRequest("alice", pw, "AliceHero", action, Confirm: confirm))).StatusCode, Is.EqualTo(StatusCodes.Status200OK), action);
        }

        // 2. Foreign character ("BobHero" owned by "bob") is refused across all 11 endpoints.
        Assert.That(((ObjectResult)await controller.StateAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.MinimapAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.LootAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "BobHero", Password: pw))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.HistoryAsync(new WebsiteLiveQueryRequest("alice", pw, "BobHero"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", pw, "BobHero", null))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.AlertsSubscribeAsync(new WebsiteLiveAlertRequest("alice", pw, "BobHero", "https://fcm.googleapis.com/fcm/send/x", p256, auth, "en", ["Died"]))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(((ObjectResult)await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("alice", pw, "BobHero", "https://fcm.googleapis.com/fcm/send/x"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        foreach (var (action, confirm) in new[] { ("toggle_pickup", false), ("return_to_town", true), ("stop_offlevel", true) })
        {
            WebsiteAccountLiveController.ResetRateLimitsForTests();
            Assert.That(((ObjectResult)await controller.ControlAsync(new WebsiteLiveControlRequest("alice", pw, "BobHero", action, Confirm: confirm))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound), action);
        }

        // 3. Banned account ("banned") is refused across all 11 endpoints.
        var banPw = authMethod == "password" ? "ban-pw" : null;
        var expectedBanStatus = authMethod == "password" ? StatusCodes.Status401Unauthorized : StatusCodes.Status404NotFound;
        Assert.That(((ObjectResult)await controller.StateAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.MinimapAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.LootAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("banned", "BanHero", Password: banPw))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.SpectateAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.HistoryAsync(new WebsiteLiveQueryRequest("banned", banPw, "BanHero"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.ControlAsync(new WebsiteLiveControlRequest("banned", banPw, "BanHero", "toggle_pickup"))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.AlertsStateAsync(new WebsiteLiveAlertRequest("banned", banPw, null, null))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.AlertsSubscribeAsync(new WebsiteLiveAlertRequest("banned", banPw, "BanHero", "https://fcm.googleapis.com/fcm/send/ban", p256, auth, "en", ["Died"]))).StatusCode, Is.EqualTo(expectedBanStatus));
        Assert.That(((ObjectResult)await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("banned", banPw, null, "https://fcm.googleapis.com/fcm/send/ban"))).StatusCode, Is.EqualTo(expectedBanStatus));

        // 4. Password session rejects wrong/changed password with 401 on every endpoint; missing Google account is rejected even when PushVipTier = 0.
        if (authMethod == "password")
        {
            Assert.That(((ObjectResult)await controller.StateAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.MinimapAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.LootAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "AliceHero", Password: "wrong-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.SpectateAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.HistoryAsync(new WebsiteLiveQueryRequest("alice", "wrong-pw", "AliceHero"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", "wrong-pw", null, null))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.AlertsSubscribeAsync(new WebsiteLiveAlertRequest("alice", "wrong-pw", "AliceHero", "https://fcm.googleapis.com/fcm/send/x", p256, auth, "en", ["Died"]))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("alice", "wrong-pw", null, "https://fcm.googleapis.com/fcm/send/x"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(((ObjectResult)await controller.ControlAsync(new WebsiteLiveControlRequest("alice", "wrong-pw", "AliceHero", "toggle_pickup"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        }
        else
        {
            cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 0, MinimapVipTier = 0, WatchLiveVipTier = 0, ControlsVipTier = 0, PushVipTier = 0 });
            Assert.That(((ObjectResult)await controller.AlertsStateAsync(new WebsiteLiveAlertRequest("missing", null, null, null))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(((ObjectResult)await controller.AlertsUnsubscribeAsync(new WebsiteLiveAlertRequest("missing", null, null, "https://fcm.googleapis.com/fcm/send/x"))).StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    /// <summary>Verifies <c>spectate/authorize</c> enforces spectator limits without allocating a slot.</summary>
    [Test]
    public async Task SpectateAuthorize_ChecksCapacityWithoutConsumingSlotAsync()
    {
        var manager = new SpectatorSessionManager(maxPerCharacter: 2, isFeatureAllowed: () => true);
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2)
        {
            CapacityCheck = (login, ch, realm) => manager.CanJoin(realm, login, ch),
        };
        var controller = CreateController(server, authMethod: "password");

        using var active1 = manager.TryJoin("s6", "alice", "Hero").Session!;
        Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(manager.CountForCharacter("s6", "Hero"), Is.EqualTo(1));

        using var active2 = manager.TryJoin("s6", "alice", "Hero").Session!;
        var full = (ObjectResult)await controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero"));
        Assert.That(full.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
        Assert.That(ReadJsonProperty(full.Value!, "error"), Is.EqualTo(LiveErrorCodes.SpectatorLimitReached));
    }

    /// <summary>Verifies <c>alerts/state</c> enforces <see cref="LiveViewConfig.PushVipTier"/> independently of <see cref="LiveViewConfig.StatsLootVipTier"/> and <see cref="LiveViewConfig.WatchLiveVipTier"/>.</summary>
    [Test]
    public async Task AlertsState_EnforcesPushVipTierIndependentlyAsync()
    {
        var cfgStore = new LiveViewConfigStore();
        var serverVip0 = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 0);
        var vip0Controller = CreateController(serverVip0, authMethod: "password", cfgStore: cfgStore);

        // 1. Default tiers (all 1): VIP 0 is blocked from alerts/state with 403 vip_tier_required (required 1, current 0).
        var vip0Blocked = await vip0Controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", "pw", "Hero", null)) as ObjectResult;
        Assert.That(vip0Blocked, Is.Not.Null);
        Assert.That(vip0Blocked!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonProperty(vip0Blocked.Value!, "error"), Is.EqualTo(LiveErrorCodes.VipTierRequired));
        Assert.That(ReadJsonInt(vip0Blocked.Value!, "requiredVipLevel"), Is.EqualTo(1));
        Assert.That(ReadJsonInt(vip0Blocked.Value!, "currentVipLevel"), Is.EqualTo(0));

        // 2. Host lowers PushVipTier = 0 while StatsLootVipTier = 1: VIP 0 gets 403 on state but 200 OK on alerts/state.
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 1, PushVipTier = 0 });
        var stateBlocked = await vip0Controller.StateAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero")) as ObjectResult;
        var alertsFreeOk = await vip0Controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", "pw", "Hero", null)) as OkObjectResult;
        Assert.That(stateBlocked!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(alertsFreeOk, Is.Not.Null);
        Assert.That(alertsFreeOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        // 3. Host raises PushVipTier = 2 while StatsLootVipTier = 0 and WatchLiveVipTier = 1: VIP 1 gets 200 on state/spectate/authorize, 403 on alerts/state.
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 0, WatchLiveVipTier = 1, PushVipTier = 2 });
        var serverVip1 = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 1);
        var vip1Controller = CreateController(serverVip1, authMethod: "password", cfgStore: cfgStore);
        var stateAllowed = await vip1Controller.StateAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero")) as OkObjectResult;
        var watchAllowed = await vip1Controller.SpectateAuthorizeAsync(new WebsiteLiveQueryRequest("alice", "pw", "Hero")) as OkObjectResult;
        var alertsHighBlocked = await vip1Controller.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", "pw", "Hero", null)) as ObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(stateAllowed!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(watchAllowed!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(alertsHighBlocked!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(ReadJsonProperty(alertsHighBlocked.Value!, "error"), Is.EqualTo(LiveErrorCodes.VipTierRequired));
            Assert.That(ReadJsonInt(alertsHighBlocked.Value!, "requiredVipLevel"), Is.EqualTo(2));
            Assert.That(ReadJsonInt(alertsHighBlocked.Value!, "currentVipLevel"), Is.EqualTo(1));
        });

        // 4. Account-level alerts/state (null CharacterName) checks persisted VIP tier too (both 1-arg VIP lookup and positive tier >= PushVipTier).
        var vip0Acct = new HNMO.Persistence.BasicModel.Account { LoginName = "alice", State = AccountState.Normal };
        var vip2Acct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "vip2",
            State = AccountState.Normal,
            Attributes = { new HNMO.Persistence.BasicModel.StatAttribute(HNMO.GameLogic.Attributes.Stats.IsVip, 2) },
        };
        var playerCtx = new Mock<IPlayerContext>();
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(vip0Acct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(vip0Acct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("vip2", It.IsAny<CancellationToken>())).ReturnsAsync(vip2Acct);
        playerCtx.Setup(c => c.GetAccountByLoginNameAsync("vip2", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(vip2Acct);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerCtx.Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
        var persistedCtrl = CreateController(new FakeServerProvider(serverVip0), authMethod: "password", cfgStore: cfgStore, persistence: persistence.Object, configurations: configs.Object);
        var acctBlocked = await persistedCtrl.AlertsStateAsync(new WebsiteLiveAlertRequest("alice", "pw", null, null)) as ObjectResult;
        Assert.That(acctBlocked!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(ReadJsonInt(acctBlocked.Value!, "requiredVipLevel"), Is.EqualTo(2));
        Assert.That(ReadJsonInt(acctBlocked.Value!, "currentVipLevel"), Is.EqualTo(0));

        var acctAllowed = await persistedCtrl.AlertsStateAsync(new WebsiteLiveAlertRequest("vip2", "pw", null, null)) as OkObjectResult;
        Assert.That(acctAllowed, Is.Not.Null);
        Assert.That(acctAllowed!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Verifies 40 updates inside 60s execute only 1 credential/shared check, re-checking after 60s TTL and isolating session IDs.</summary>
    /// <param name="authMethod">Website auth method (<c>password</c> or <c>google</c>).</param>
    [TestCase("password")]
    [TestCase("google")]
    public async Task Update_CachesAuthCheckForSixtySecondsAcrossFortyUpdatesAsync(string authMethod)
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
        WebsiteAccountLiveController.AuthClockForTests = clock;
        try
        {
            var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2);
            var aliceAcct = new HNMO.Persistence.BasicModel.Account
            {
                LoginName = "alice",
                State = AccountState.Normal,
                IsBot = false,
                Characters = { new HNMO.Persistence.BasicModel.Character { Name = "Hero" } },
            };

            var sharedCtx = new Mock<IPlayerContext>();
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
            var sharedPersistence = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
            sharedPersistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(sharedCtx.Object);

            var realmCtx = new Mock<IPlayerContext>();
            var persistence = new Mock<IPersistenceContextProvider>();
            persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(realmCtx.Object);
            var configs = new Mock<IDataSource<GameConfiguration>>();
            configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
            var cfgStore = new LiveViewConfigStore();
            cfgStore.Save(new LiveViewConfig { StatsLootVipTier = 1, MinimapVipTier = 1 });

            var controller = CreateController(
                new FakeServerProvider(server),
                authMethod: authMethod,
                cfgStore: cfgStore,
                persistence: persistence.Object,
                configurations: configs.Object,
                sharedPersistence: sharedPersistence.Object,
                sessionId: "sess-1");
            var pw = authMethod == "password" ? "pw" : null;

            for (var i = 0; i < 40; i++)
            {
                var ok = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw)) as OkObjectResult;
                Assert.That(ok, Is.Not.Null, $"update #{i + 1}");
                Assert.That(ok!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
                clock.Advance(TimeSpan.FromSeconds(1.5));
            }

            if (authMethod == "password")
            {
                sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>()), Times.Once);
                sharedCtx.Verify(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            }
            else
            {
                sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>()), Times.Once);
            }

            // Different session ID must NOT share the cached mark.
            var otherSession = CreateController(
                new FakeServerProvider(server),
                authMethod: authMethod,
                cfgStore: cfgStore,
                persistence: persistence.Object,
                configurations: configs.Object,
                sharedPersistence: sharedPersistence.Object,
                sessionId: "sess-2");
            var otherOk = await otherSession.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw)) as OkObjectResult;
            Assert.That(otherOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            // After 60s TTL expires on sess-1, the next update performs a fresh DB check.
            clock.Advance(TimeSpan.FromSeconds(2));
            var refreshedOk = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw)) as OkObjectResult;
            Assert.That(refreshedOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            if (authMethod == "password")
            {
                sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>()), Times.Exactly(3));
            }
            else
            {
                sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>()), Times.Exactly(3));
            }

            realmCtx.Verify(c => c.CreateNew<HNMO.DataModel.Entities.Account>(), Times.Never);
            realmCtx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            sharedCtx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            WebsiteAccountLiveController.AuthClockForTests = TimeProvider.System;
            WebsiteAccountLiveController.ResetAuthCacheForTests();
        }
    }

    /// <summary>Verifies wrong passwords never receive a cache mark, including immediate right-then-wrong attempts on the same session.</summary>
    [Test]
    public async Task Update_WrongPasswordNeverGetsAuthCacheMarkAsync()
    {
        var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2);
        var aliceAcct = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "alice",
            State = AccountState.Normal,
            IsBot = false,
        };
        var sharedCtx = new Mock<IPlayerContext>();
        sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "right-pw", It.IsAny<CancellationToken>())).ReturnsAsync(aliceAcct);
        sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "wrong-pw", It.IsAny<CancellationToken>())).ReturnsAsync((HNMO.DataModel.Entities.Account?)null);
        var sharedPersistence = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        sharedPersistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(sharedCtx.Object);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(new Mock<IPlayerContext>().Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
        var controller = CreateController(
            new FakeServerProvider(server),
            authMethod: "password",
            persistence: persistence.Object,
            configurations: configs.Object,
            sharedPersistence: sharedPersistence.Object,
            sessionId: "sess-wrong");

        // 1. Wrong password twice: neither attempt gets a mark; both fail with 401 and query DB.
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: "wrong-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: "wrong-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "wrong-pw", It.IsAny<CancellationToken>()), Times.Exactly(2));

        // 2. Right-then-wrong on the same login + session ID fails immediately with 401 and invalidates the prior mark.
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: "right-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: "wrong-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
        Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: "right-pw"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "right-pw", It.IsAny<CancellationToken>()), Times.Exactly(2));
        sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "wrong-pw", It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    /// <summary>Verifies banning stops updates immediately from runtime state (0 DB loads) and within 60s when banned only in persistence.</summary>
    /// <param name="authMethod">Website auth method (<c>password</c> or <c>google</c>).</param>
    [TestCase("password")]
    [TestCase("google")]
    public async Task Update_EndsPromptlyAfterBanBothInMemoryAndOnCacheExpiryAsync(string authMethod)
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 13, 0, 0, TimeSpan.Zero));
        WebsiteAccountLiveController.AuthClockForTests = clock;
        try
        {
            var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2);
            var aliceAcct = new HNMO.Persistence.BasicModel.Account
            {
                LoginName = "alice",
                State = AccountState.Normal,
                IsBot = false,
            };
            var sharedCtx = new Mock<IPlayerContext>();
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(() => aliceAcct);
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(() => aliceAcct);
            var sharedPersistence = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
            sharedPersistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(sharedCtx.Object);
            var persistence = new Mock<IPersistenceContextProvider>();
            persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(new Mock<IPlayerContext>().Object);
            var configs = new Mock<IDataSource<GameConfiguration>>();
            configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
            var controller = CreateController(
                new FakeServerProvider(server),
                authMethod: authMethod,
                persistence: persistence.Object,
                configurations: configs.Object,
                sharedPersistence: sharedPersistence.Object,
                sessionId: "sess-ban");
            var pw = authMethod == "password" ? "pw" : null;

            // Warm cache at t=0.
            Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            // 1. In-memory ban: next update (at t=1.5s) ends immediately from memory with 0 extra DB calls.
            server.AccountState = AccountState.Banned;
            clock.Advance(TimeSpan.FromSeconds(1.5));
            var inMemBanned = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw)) as ObjectResult;
            Assert.That(inMemBanned!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>()), Times.Exactly(authMethod == "password" ? 1 : 0));
            sharedCtx.Verify(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>()), Times.Exactly(authMethod == "google" ? 1 : 0));

            // 2. Restore in-memory state and test DB-only ban: once 60s TTL passes, UpdateAsync rejects from DB check.
            server.AccountState = AccountState.Normal;
            aliceAcct.State = AccountState.Banned;
            clock.Advance(TimeSpan.FromSeconds(60));
            var dbBanned = await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw)) as ObjectResult;
            Assert.That(dbBanned!.StatusCode, Is.EqualTo(authMethod == "password" ? StatusCodes.Status401Unauthorized : StatusCodes.Status404NotFound));
        }
        finally
        {
            WebsiteAccountLiveController.AuthClockForTests = TimeProvider.System;
            WebsiteAccountLiveController.ResetAuthCacheForTests();
        }
    }

    /// <summary>Verifies <c>live/update</c> never creates a shadow realm account or calls <c>SaveChangesAsync</c> in separate shared/realm DB mode.</summary>
    /// <param name="authMethod">Website auth method (<c>password</c> or <c>google</c>).</param>
    [TestCase("password")]
    [TestCase("google")]
    public async Task Update_NeverWritesRealmOrSharedAccountEvenWithoutShadowRowAsync(string authMethod)
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
        WebsiteAccountLiveController.AuthClockForTests = clock;
        try
        {
            var server = new FakeLiveServer("s6", "alice", "Hero", mode: "offlevel", vipLevel: 2);
            var sharedAcct = new HNMO.Persistence.BasicModel.Account
            {
                LoginName = "alice",
                EMail = "new@example.com",
                State = AccountState.Normal,
                IsBot = false,
            };

            var sharedCtx = new Mock<IPlayerContext>();
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(sharedAcct);
            sharedCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync(sharedAcct);
            var sharedPersistence = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
            sharedPersistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(sharedCtx.Object);

            // Realm context intentionally has NO shadow row for "alice": AuthenticateRealmAccountAsync would call CreateNew + SaveChangesAsync if misused.
            var realmCtx = new Mock<IPlayerContext>();
            realmCtx.Setup(c => c.GetAccountByLoginNameAsync("alice", It.IsAny<CancellationToken>())).ReturnsAsync((HNMO.DataModel.Entities.Account?)null);
            var persistence = new Mock<IPersistenceContextProvider>();
            persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(realmCtx.Object);
            var configs = new Mock<IDataSource<GameConfiguration>>();
            configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());
            var controller = CreateController(
                new FakeServerProvider(server),
                authMethod: authMethod,
                persistence: persistence.Object,
                configurations: configs.Object,
                sharedPersistence: sharedPersistence.Object,
                sessionId: "sess-ro");
            var pw = authMethod == "password" ? "pw" : null;

            Assert.That(((ObjectResult)await controller.StateAsync(new WebsiteLiveQueryRequest("alice", pw, "Hero"))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            clock.Advance(TimeSpan.FromSeconds(61));
            Assert.That(((ObjectResult)await controller.UpdateAsync(new WebsiteLiveUpdateRequest("alice", "Hero", Password: pw))).StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            realmCtx.Verify(c => c.CreateNew<HNMO.DataModel.Entities.Account>(), Times.Never);
            realmCtx.Verify(c => c.CreateNew<HNMO.DataModel.Entities.ItemStorage>(), Times.Never);
            realmCtx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            sharedCtx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            WebsiteAccountLiveController.AuthClockForTests = TimeProvider.System;
            WebsiteAccountLiveController.ResetAuthCacheForTests();
        }
    }

    /// <summary>Verifies the auth check cache stays strictly bounded at its configured capacity.</summary>
    [Test]
    public async Task AuthCache_EnforcesBoundedCapacityAsync()
    {
        var sharedCtx = new Mock<IPlayerContext>();
        sharedCtx.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string login, CancellationToken _) => new HNMO.Persistence.BasicModel.Account { LoginName = login, State = AccountState.Normal });
        var sharedPersistence = new Mock<ISharedPersistenceContextProvider> { CallBase = true };
        sharedPersistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(sharedCtx.Object);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(new Mock<IPlayerContext>().Object);
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HNMO.Persistence.BasicModel.GameConfiguration());

        for (var i = 0; i < 4105; i++)
        {
            var login = $"u{i:D5}";
            var server = new FakeLiveServer("s6", login, "Hero", mode: "offlevel", vipLevel: 2);
            var controller = CreateController(
                new FakeServerProvider(server),
                authMethod: "google",
                persistence: persistence.Object,
                configurations: configs.Object,
                sharedPersistence: sharedPersistence.Object,
                sessionId: $"s{i}");
            var res = await controller.UpdateAsync(new WebsiteLiveUpdateRequest(login, "Hero")) as ObjectResult;
            Assert.That(res!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        }

        Assert.That(WebsiteAccountLiveController.AuthCacheCountForTests, Is.LessThanOrEqualTo(4096));
    }

    private static WebsiteAccountLiveController CreateController(
        FakeLiveServer server,
        string? authMethod = "google",
        LiveViewConfigStore? cfgStore = null,
        LiveAlertSubscriptionStore? alertStore = null,
        IPersistenceContextProvider? persistence = null,
        IDataSource<GameConfiguration>? configurations = null,
        ISharedPersistenceContextProvider? sharedPersistence = null,
        string? sessionId = null)
        => CreateController(new FakeServerProvider(server), authMethod, cfgStore, alertStore, persistence, configurations, sharedPersistence, sessionId);

    private static WebsiteAccountLiveController CreateController(
        FakeServerProvider provider,
        string? authMethod = "google",
        LiveViewConfigStore? cfgStore = null,
        LiveAlertSubscriptionStore? alertStore = null,
        IPersistenceContextProvider? persistence = null,
        IDataSource<GameConfiguration>? configurations = null,
        ISharedPersistenceContextProvider? sharedPersistence = null,
        string? sessionId = null)
    {
        var controller = new WebsiteAccountLiveController(
            provider,
            NullLogger<WebsiteAccountLiveController>.Instance,
            cfgStore ?? new LiveViewConfigStore(),
            alertStore ?? new LiveAlertSubscriptionStore(),
            new LiveDailyHistoryStore(),
            persistence,
            configurations,
            sharedPersistence);

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        if (authMethod is not null)
        {
            http.Request.Headers[WebsiteAccountLiveController.AuthMethodHeaderName] = authMethod;
        }

        if (sessionId is not null)
        {
            http.Request.Headers[WebsiteAccountLiveController.SessionIdHeaderName] = sessionId;
        }

        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utc = initialUtc;

        public override DateTimeOffset GetUtcNow() => this._utc;

        public void Advance(TimeSpan delta) => this._utc += delta;
    }

    private static string? ReadJsonProperty(object value, string name)
        => JsonSerializer.SerializeToElement(value).GetProperty(name).GetString();

    private static int ReadJsonInt(object value, string name)
        => JsonSerializer.SerializeToElement(value).GetProperty(name).GetInt32();

    private sealed class FakeServerProvider(params IManageableServer[] servers) : IServerProvider
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public IList<IManageableServer> Servers { get; } = [.. servers];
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

        public Func<string, string, string, string?>? CapacityCheck { get; init; }

        public bool IsViewClosed { get; private set; }

        public bool IsViewEndless { get; init; }

        public AccountState AccountState { get; set; } = AccountState.Normal;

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
            if (this.AccountState is AccountState.Banned or AccountState.TemporarilyBanned
                || !string.Equals(loginName, ownerLogin, StringComparison.OrdinalIgnoreCase)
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

        public ValueTask<IReadOnlyList<LiveLootEntry>?> GetLiveLootAsync(string loginName, string targetCharacter, string filter, int limit, CancellationToken cancellationToken)
            => ValueTask.FromResult<IReadOnlyList<LiveLootEntry>?>(
                string.Equals(loginName, ownerLogin, StringComparison.OrdinalIgnoreCase)
                && string.Equals(targetCharacter, characterName, StringComparison.OrdinalIgnoreCase)
                    ? []
                    : null);

        public ValueTask<LiveCharacterNews?> GetLiveNewsAsync(string loginName, string targetCharacter, string? sessionId, long lootAfter, long alertsAfter, CancellationToken cancellationToken)
            => ValueTask.FromResult<LiveCharacterNews?>(new LiveCharacterNews("new", [], lootAfter, [], alertsAfter));

        public string? CheckLiveSpectatorCapacity(string loginName, string targetCharacter, string realmKey)
            => this.CapacityCheck?.Invoke(loginName, targetCharacter, realmKey) ?? this.SpectatorError;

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
