// <copyright file="MobileAfkCompanionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Deterministic tests for <c>MAFK-AE-01</c> (<see cref="MobileAfkCompanionEndpoints"/> and <see cref="MobileAfkCompanionService"/>)
/// covering <c>MAFK-T01..T03</c>.
/// </summary>
[TestFixture]
public sealed class MobileAfkCompanionTests
{
    private sealed class StubAfkCompanionProvider : IAfkCompanionProvider
    {
        public AutoPlayHostPolicy HostPolicy { get; set; } = AutoPlayHostPolicy.CreateDefaultSafe();

        public AfkCharacterSnapshot? Snapshot { get; set; }

        public string? LastAction { get; private set; }

        public AutoPlayHostPolicy GetHostPolicy(string realmKey) => this.HostPolicy;

        public ValueTask<AfkCharacterSnapshot?> GetOwnCharacterAsync(string realmKey, string accountKey, string? characterName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this.Snapshot);

        public ValueTask<AfkQuickActionExecution> ExecuteActionAsync(string realmKey, string accountKey, string characterName, string action, string? lootFilterPreset, CancellationToken cancellationToken = default)
        {
            this.LastAction = action;
            return ValueTask.FromResult(new AfkQuickActionExecution(true, $"executed:{action}", true));
        }
    }

    private static ClaimsPrincipal CreatePlayerPrincipal(string account, string character) => new(
        new ClaimsIdentity(
            [
                new Claim("account", account),
                new Claim("character", character),
            ],
            "TestAuth"));

    /// <summary>MAFK-T01: Hub default OFF returns 403; unauthenticated returns 401; reading another player's character returns 403.</summary>
    [Test]
    public async Task MafkT01_AuthIsolationAndFeatureGate()
    {
        var provider = new StubAfkCompanionProvider
        {
            Snapshot = new AfkCharacterSnapshot { AccountKey = "acc1", CharacterName = "HeroOne" },
        };

        var disabledService = new MobileAfkCompanionService(provider, () => false);
        var httpUnauth = new DefaultHttpContext();
        var unauthResult = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(httpUnauth, disabledService);
        Assert.That(httpUnauth.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        Assert.That((unauthResult as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        var httpAuth = new DefaultHttpContext { User = CreatePlayerPrincipal("acc1", "HeroOne") };
        var disabledOutcome = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(httpAuth, disabledService);
        Assert.That((disabledOutcome as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var enabledService = new MobileAfkCompanionService(provider, () => true);
        var otherCharOutcome = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(httpAuth, enabledService, character: "OtherPlayer");
        Assert.That((otherCharOutcome as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
    }

    /// <summary>MAFK-T02: 4 Quick Actions enforce rate limits + C2-F5-57 AutoPlayHostPolicy; loot feed has 0 itemSerial/PII.</summary>
    [Test]
    public async Task MafkT02_QuickActionsRateLimitAndZeroSerialPii()
    {
        var provider = new StubAfkCompanionProvider
        {
            HostPolicy = AutoPlayHostPolicy.CreateDefaultSafe(), // OffAttack.Enabled = false by default
            Snapshot = new AfkCharacterSnapshot
            {
                AccountKey = "acc_secret_login",
                CharacterName = "KnightOne",
                Level = 320,
                Reset = 5,
                SavedLootFilters = ["default", "jewels_only"],
                LootFeed =
                [
                    new AfkLootFeedItemDto
                    {
                        ItemName = "Jewel of Bless",
                        TooltipSummary = "Upgrades item +1..+6",
                        IsRare = true,
                        DroppedAtUtc = DateTimeOffset.UtcNow,
                    },
                ],
                Alerts =
                [
                    new AfkAlertDto { Type = "rare_drop", Message = "Jewel of Bless dropped", CreatedAtUtc = DateTimeOffset.UtcNow },
                    new AfkAlertDto { Type = "death", Message = "Died in Kanturu", CreatedAtUtc = DateTimeOffset.UtcNow },
                ],
            },
        };

        var service = new MobileAfkCompanionService(provider, () => true, maxRequestsPerWindow: 5);
        var status = await service.GetStatusAsync("s6", "acc_secret_login", "KnightOne", "KnightOne");
        Assert.That(status.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

        var json = JsonSerializer.Serialize(status.StatusPayload);
        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Not.Contain("acc_secret_login"));
            Assert.That(json, Does.Not.Contain("itemSerial"));
            Assert.That(json, Does.Not.Contain("github" + ".com"));
            Assert.That(status.StatusPayload!.Alerts.Count, Is.EqualTo(2));
        });

        // Missing realm/season is refused with 400 (never silently defaults to s6)
        var missingRealm = await service.ExecuteQuickActionAsync(
            "acc_missing_realm",
            "KnightOne",
            new AfkQuickActionRequestDto { Action = "ToggleOffLevel", CharacterName = "KnightOne" });
        Assert.That(missingRealm.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

        // C2-F5-57 blocks ToggleOffLevel when OffAttack is disabled in HostPolicy
        var offLevelBlocked = await service.ExecuteQuickActionAsync(
            "acc_secret_login",
            "KnightOne",
            new AfkQuickActionRequestDto { Realm = "s6", Action = "ToggleOffLevel", CharacterName = "KnightOne" });
        Assert.That(offLevelBlocked.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // ToggleAutoPlay and SafeTown succeed (2 more requests -> total 3 in window)
        var r1 = await service.ExecuteQuickActionAsync("acc_secret_login", "KnightOne", new AfkQuickActionRequestDto { Realm = "s6", Action = "ToggleAutoPlay" });
        var r2 = await service.ExecuteQuickActionAsync("acc_secret_login", "KnightOne", new AfkQuickActionRequestDto { Realm = "s6", Action = "SafeTown" });
        // SwitchLootFilter is supported and succeeds with a valid preset (request 4 in window)
        var r3 = await service.ExecuteQuickActionAsync("acc_secret_login", "KnightOne", new AfkQuickActionRequestDto { Realm = "s6", Action = "SwitchLootFilter", LootFilterPreset = "jewels_only" });
        Assert.That(r1.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(r2.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(r3.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(service.AuditEntries.Count, Is.EqualTo(3));

        // 5th request in window hits rate limit (429)
        var r4 = await service.ExecuteQuickActionAsync("acc_secret_login", "KnightOne", new AfkQuickActionRequestDto { Realm = "s6", Action = "SafeTown" });
        Assert.That(r4.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
    }

    /// <summary>MAFK-T03: Alerts filter strictly to supported alert types and ToggleOffLevel succeeds when HostPolicy permits.</summary>
    [Test]
    public async Task MafkT03_AlertsAndPermittedOffLevel()
    {
        var provider = new StubAfkCompanionProvider
        {
            HostPolicy = new AutoPlayHostPolicy(
                AutoPlayTierMode.Ultimate,
                400,
                0,
                false,
                new OffAttackGuardrails(Enabled: true, MaxHoursPerDay: 8, [0, 2, 8])),
            Snapshot = new AfkCharacterSnapshot
            {
                AccountKey = "acc2",
                CharacterName = "ElfTwo",
                Alerts =
                [
                    new AfkAlertDto { Type = "bag_full", Message = "Inventory full" },
                    new AfkAlertDto { Type = "low_potions", Message = "HP potions < 10" },
                    new AfkAlertDto { Type = "upcoming_event", Message = "Blood Castle in 5m" },
                    new AfkAlertDto { Type = "unknown_type", Message = "Ignored" },
                ],
            },
        };

        var service = new MobileAfkCompanionService(provider, () => true);
        var status = await service.GetStatusAsync("s6", "acc2", "ElfTwo", "ElfTwo");
        Assert.That(status.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(status.StatusPayload!.Alerts.Select(a => a.Type), Is.EqualTo(new[] { "bag_full", "low_potions", "upcoming_event" }));

        var offLevelOk = await service.ExecuteQuickActionAsync("acc2", "ElfTwo", new AfkQuickActionRequestDto { Realm = "s6", Action = "ToggleOffLevel" });
        Assert.That(offLevelOk.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(provider.LastAction, Is.EqualTo("ToggleOffLevel"));
    }

    /// <summary>Verifies <see cref="HNMO.GameLogic.PlugIns.HnmoWarpGuard.SafeTownRefusal"/> blocks phone SafeTown during duel, trade, and mini-game events.</summary>
    [Test]
    public void SafeTownRefusalBlocksDuelTradeAndEvent()
    {
        var gameContext = new Moq.Mock<HNMO.GameLogic.IGameContext>();
        gameContext.SetupGet(c => c.LoggerFactory).Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var pcp = new Moq.Mock<HNMO.Persistence.IPersistenceContextProvider>();
        pcp.Setup(p => p.CreateNewPlayerContext(Moq.It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns(new Moq.Mock<HNMO.Persistence.IPlayerContext>().Object);
        gameContext.SetupGet(c => c.PersistenceContextProvider).Returns(pcp.Object);
        gameContext.SetupGet(c => c.Configuration).Returns(new HNMO.DataModel.Configuration.GameConfiguration());
        var player = new HNMO.GameLogic.Player(gameContext.Object) { IsAlive = true };

        // Trade refusal
        var stateProp = typeof(HNMO.GameLogic.StateMachine).GetProperty(nameof(HNMO.GameLogic.StateMachine.CurrentState))!;
        stateProp.SetValue(player.PlayerState, HNMO.GameLogic.PlayerState.TradeOpened);
        var tradeRefusal = HNMO.GameLogic.PlugIns.HnmoWarpGuard.SafeTownRefusal(player);
        Assert.That(tradeRefusal, Is.Not.Null);
        Assert.That(tradeRefusal!.Value.En, Does.Contain("trade"));

        // Event (mini-game) refusal
        stateProp.SetValue(player.PlayerState, HNMO.GameLogic.PlayerState.EnteredWorld);
        var miniGame = (HNMO.GameLogic.MiniGames.MiniGameContext)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HNMO.GameLogic.MiniGames.MiniGameContext));
        player.CurrentMiniGame = miniGame;
        var eventRefusal = HNMO.GameLogic.PlugIns.HnmoWarpGuard.SafeTownRefusal(player);
        Assert.That(eventRefusal, Is.Not.Null);
        Assert.That(eventRefusal!.Value.En, Does.Contain("event"));

        // Duel refusal
        player.CurrentMiniGame = null;
        var duel = (HNMO.GameLogic.DuelRoom)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HNMO.GameLogic.DuelRoom));
        typeof(HNMO.GameLogic.DuelRoom).GetProperty(nameof(HNMO.GameLogic.DuelRoom.State))!.SetValue(duel, HNMO.GameLogic.DuelState.DuelStarted);
        typeof(HNMO.GameLogic.DuelRoom).GetField("<Requester>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(duel, player);
        player.DuelRoom = duel;
        var duelRefusal = HNMO.GameLogic.PlugIns.HnmoWarpGuard.SafeTownRefusal(player);
        Assert.That(duelRefusal, Is.Not.Null);
        Assert.That(duelRefusal!.Value.En, Does.Contain("duel"));
        Assert.That(duelRefusal!.Value.Vi, Does.Contain("đấu tay đôi"));
    }

    /// <summary>Verifies <c>ToggleOffLevel</c> runs outside <c>RunPersistenceExclusiveAsync</c> so stopping an offline session cannot deadlock with its helper tick.</summary>
    [Test]
    public async Task ToggleOffLevelDoesNotDeadlockWhenPersistenceLockIsHeldAsync()
    {
        var gameContext = new Moq.Mock<HNMO.GameLogic.IGameContext>();
        gameContext.SetupGet(c => c.LoggerFactory).Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var pcp = new Moq.Mock<HNMO.Persistence.IPersistenceContextProvider>();
        pcp.Setup(p => p.CreateNewPlayerContext(Moq.It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns(new Moq.Mock<HNMO.Persistence.IPlayerContext>().Object);
        gameContext.SetupGet(c => c.PersistenceContextProvider).Returns(pcp.Object);
        gameContext.SetupGet(c => c.Configuration).Returns(new HNMO.DataModel.Configuration.GameConfiguration());
        var offlinePlayer = new HNMO.GameLogic.Offline.OfflinePlayer(gameContext.Object);
        var manager = new HNMO.GameLogic.Offline.OfflinePlayerManager();

        var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holderTask = Task.Run(async () =>
        {
            await offlinePlayer.RunPersistenceExclusiveAsync(async () =>
            {
                lockAcquired.SetResult();
                await releaseLock.Task.ConfigureAwait(false);
            }).ConfigureAwait(false);
        });

        await lockAcquired.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        try
        {
            var toggleTask = GameServerAfkCompanionProvider
                .ExecutePlayerActionAsync(manager, offlinePlayer, "acc_lock_test", "ToggleOffLevel")
                .AsTask();
            var outcome = await toggleTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(outcome.Success, Is.True);
            Assert.That(outcome.Message, Is.EqualTo("stopped_offlevel"));
        }
        finally
        {
            releaseLock.SetResult();
            await holderTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
    }

    /// <summary>Cross-site browser POST requests to /portal/afk-companion/action are rejected with 403.</summary>
    [Test]
    public async Task Mafk_PostActionRejectsCrossOriginRequest()
    {
        var provider = new StubAfkCompanionProvider
        {
            Snapshot = new AfkCharacterSnapshot { AccountKey = "acc1", CharacterName = "HeroOne" },
        };
        var service = new MobileAfkCompanionService(provider, () => true);

        var crossOrigin = new DefaultHttpContext { User = CreatePlayerPrincipal("acc1", "HeroOne") };
        crossOrigin.Request.Host = new HostString("game.hnmo.au");
        crossOrigin.Request.Headers.Origin = "https://evil.example";
        var rejected = await MobileAfkCompanionEndpoints.HandlePostActionAsync(
            crossOrigin,
            service,
            new AfkQuickActionRequestDto { Action = "ToggleAutoPlay" });
        Assert.That((rejected as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var crossSiteFetch = new DefaultHttpContext { User = CreatePlayerPrincipal("acc1", "HeroOne") };
        crossSiteFetch.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        var rejectedFetch = await MobileAfkCompanionEndpoints.HandlePostActionAsync(
            crossSiteFetch,
            service,
            new AfkQuickActionRequestDto { Action = "ToggleAutoPlay" });
        Assert.That((rejectedFetch as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var cookieNoHeaders = new DefaultHttpContext { User = CreatePlayerPrincipal("acc1", "HeroOne") };
        cookieNoHeaders.Request.Headers.Cookie = "HNMO.Auth=session";
        var rejectedCookie = await MobileAfkCompanionEndpoints.HandlePostActionAsync(
            cookieNoHeaders,
            service,
            new AfkQuickActionRequestDto { Action = "ToggleAutoPlay" });
        Assert.That((rejectedCookie as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var sameOrigin = new DefaultHttpContext { User = CreatePlayerPrincipal("acc1", "HeroOne") };
        sameOrigin.Request.Host = new HostString("game.hnmo.au");
        sameOrigin.Request.Headers.Origin = "https://game.hnmo.au";
        var allowed = await MobileAfkCompanionEndpoints.HandlePostActionAsync(
            sameOrigin,
            service,
            new AfkQuickActionRequestDto { Realm = "s6", Action = "ToggleAutoPlay" });
        Assert.That((allowed as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Website bridge login header works ONLY together with a valid API key principal, never alone.</summary>
    [Test]
    public async Task Mafk_BridgeLoginHeaderRequiresWebsiteApiKey()
    {
        var provider = new StubAfkCompanionProvider
        {
            Snapshot = new AfkCharacterSnapshot { AccountKey = "acc1", CharacterName = "HeroOne" },
        };
        var service = new MobileAfkCompanionService(provider, () => true);

        // Without API key: header alone must be refused (401).
        var headerOnly = new DefaultHttpContext();
        headerOnly.Request.Headers["X-HNMO-Player-Login"] = "acc1";
        headerOnly.Request.Headers["X-HNMO-Player-Character"] = "HeroOne";
        var refused = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(headerOnly, service, "s6", "HeroOne");
        Assert.That((refused as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // With API key (Operator role) but missing login header: refused (401).
        var apiKeyPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("hnmo:api-client-id", "website"), new Claim(ClaimTypes.Role, "Operator")], "HNMO.ApiKey"));
        var keyNoLogin = new DefaultHttpContext { User = apiKeyPrincipal };
        var refusedMissingLogin = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(keyNoLogin, service, "s6", "HeroOne");
        Assert.That((refusedMissingLogin as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // With BOTH API key and verified login header: allowed (200).
        var keyAndLogin = new DefaultHttpContext { User = apiKeyPrincipal };
        keyAndLogin.Request.Headers["X-HNMO-Player-Login"] = "acc1";
        keyAndLogin.Request.Headers["X-HNMO-Player-Character"] = "HeroOne";
        var allowed = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(keyAndLogin, service, "s6", "HeroOne");
        Assert.That((allowed as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    /// <summary>Proves that AllowAnonymous AFK endpoints authenticate the HNMO.ApiKey scheme when the bridge forwards X-Api-Key.</summary>
    [Test]
    public async Task Mafk_StatusAuthenticatesApiKeySchemeOnAllowAnonymousEndpointAsync()
    {
        var provider = new StubAfkCompanionProvider
        {
            Snapshot = new AfkCharacterSnapshot { AccountKey = "acc1", CharacterName = "HeroOne" },
        };
        var service = new MobileAfkCompanionService(provider, () => true);

        var apiKeyPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("hnmo:api-client-id", "website"), new Claim(ClaimTypes.Role, "Operator")], "HNMO.ApiKey"));
        var viewerKeyPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("hnmo:api-client-id", "viewer"), new Claim(ClaimTypes.Role, "Viewer")], "HNMO.ApiKey"));
        var authMock = new Moq.Mock<Microsoft.AspNetCore.Authentication.IAuthenticationService>();
        authMock.Setup(a => a.AuthenticateAsync(Moq.It.IsAny<HttpContext>(), "HNMO.ApiKey"))
            .Returns((HttpContext ctx, string scheme) => Task.FromResult(
                ctx.Request.Headers["X-Api-Key"] == "valid-bridge-key"
                    ? Microsoft.AspNetCore.Authentication.AuthenticateResult.Success(new Microsoft.AspNetCore.Authentication.AuthenticationTicket(apiKeyPrincipal, scheme))
                    : ctx.Request.Headers["X-Api-Key"] == "viewer-only-key"
                        ? Microsoft.AspNetCore.Authentication.AuthenticateResult.Success(new Microsoft.AspNetCore.Authentication.AuthenticationTicket(viewerKeyPrincipal, scheme))
                        : Microsoft.AspNetCore.Authentication.AuthenticateResult.Fail("invalid key")));

        var sp = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(sp, authMock.Object);
        var providerServices = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(sp);

        // Signed-out (anonymous, no API key): 401.
        var signedOut = new DefaultHttpContext { RequestServices = providerServices };
        var resSignedOut = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(signedOut, service, "s6", "HeroOne");
        Assert.That((resSignedOut as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // Forged login header with invalid API key: 401.
        var badKey = new DefaultHttpContext { RequestServices = providerServices };
        badKey.Request.Headers["X-Api-Key"] = "wrong-key";
        badKey.Request.Headers["X-HNMO-Player-Login"] = "acc1";
        badKey.Request.Headers["X-HNMO-Player-Character"] = "HeroOne";
        var resBadKey = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(badKey, service, "s6", "HeroOne");
        Assert.That((resBadKey as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // Weaker API key (Viewer role only) + login header: refused (401).
        var viewerKeyCtx = new DefaultHttpContext { RequestServices = providerServices };
        viewerKeyCtx.Request.Headers["X-Api-Key"] = "viewer-only-key";
        viewerKeyCtx.Request.Headers["X-HNMO-Player-Login"] = "acc1";
        viewerKeyCtx.Request.Headers["X-HNMO-Player-Character"] = "HeroOne";
        var resViewer = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(viewerKeyCtx, service, "s6", "HeroOne");
        Assert.That((resViewer as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

        // Anonymous default User + valid X-Api-Key + X-HNMO-Player-Login (exact bridge request): 200.
        var bridgeCtx = new DefaultHttpContext { RequestServices = providerServices };
        bridgeCtx.Request.Headers["X-Api-Key"] = "valid-bridge-key";
        bridgeCtx.Request.Headers["X-HNMO-Player-Login"] = "acc1";
        bridgeCtx.Request.Headers["X-HNMO-Player-Character"] = "HeroOne";
        var resOk = await MobileAfkCompanionEndpoints.HandleGetStatusAsync(bridgeCtx, service, "s6", "HeroOne");
        Assert.That((resOk as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        authMock.Verify(a => a.AuthenticateAsync(bridgeCtx, "HNMO.ApiKey"), Moq.Times.Once);
    }
}
