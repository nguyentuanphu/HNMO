// <copyright file="Hub1572WiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.HubBrain;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces.SignedStudio;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// End-to-end tests for #1572: Reputation Feed mode + sync against a live test Hub, and Custom Modules pack sync + UI.
/// </summary>
[TestFixture]
public class Hub1572WiringTests
{
    /// <summary>
    /// Verifies that ReputationFeedGuard syncs signed feeds from a test Hub and enforces off / warn_only / auto_block
    /// matching HubBrainStatus.razor persistence.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReputationFeedSyncsFromTestHubAndEnforcesSelectedModeAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-1572-rep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        var badFingerprint = new string('b', 64);
        var cleanFingerprint = new string('c', 64);

        var envelope = SignEnvelope(
            privKey,
            kid,
            SignedStudioDomains.ReputationFeedDomain,
            SignedStudioDomains.ReputationFeedPrefix,
            new
            {
                revision = 1,
                issuedAtUtc = now.AddMinutes(-5),
                expiresAtUtc = now.AddDays(7),
                nonce = "rep-nonce-1",
                entries = new[]
                {
                    new { fingerprintHash = badFingerprint, category = "packet_flood", severity = "high" },
                },
            });

        var hub = await StartTestHubAsync(app =>
        {
            app.MapGet("/api/hub-brain/reputation-feed", () => Microsoft.AspNetCore.Http.Results.Text(envelope, "application/json"));
        }).ConfigureAwait(false);

        try
        {
            var settingsPath = Path.Combine(tempRoot, "hub-brain-settings.json");
            var launchpad = new HubBrainLaunchpadService(settingsPath);
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            ctx.Services.AddSingleton(launchpad);

            var page = ctx.Render<HubBrainStatus>();
            page.Find("#hub-brain-reputation-mode").Change("auto_block");
            page.Find("#hub-brain-save-btn").Click();
            Assert.That(launchpad.LoadSettings().ReputationFeedMode, Is.EqualTo("auto_block"));

            var guard = new ReputationFeedGuard();
            using var http = new HttpClient();

            // OFF by default when Hub switch is disabled.
            var offCtx = ReputationFeedGuard.BuildContext("0123456789abcdef", switchEnabled: false, [pubPem], now);
            var offSync = await guard.SyncFromHubAsync(http, hub.BaseUri, tempRoot, offCtx).ConfigureAwait(false);
            Assert.That(offSync.IsValid, Is.False);
            Assert.That(guard.EvaluateFingerprint(badFingerprint, ReputationEnforcementMode.AutoBlock, now), Is.EqualTo(ReputationEnforcementAction.None));

            // ON with signed test Hub feed.
            var onCtx = ReputationFeedGuard.BuildContext("0123456789abcdef", switchEnabled: true, [pubPem], now);
            var onSync = await guard.SyncFromHubAsync(http, hub.BaseUri, tempRoot, onCtx).ConfigureAwait(false);
            Assert.That(onSync.IsValid, Is.True);
            Assert.That(guard.ActiveEntryCount, Is.EqualTo(1));

            Assert.That(guard.EvaluateFingerprint(badFingerprint, ReputationEnforcementMode.Off, now), Is.EqualTo(ReputationEnforcementAction.None));
            Assert.That(guard.EvaluateFingerprint(badFingerprint, ReputationEnforcementMode.WarnOnly, now), Is.EqualTo(ReputationEnforcementAction.Warn));
            Assert.That(guard.EvaluateFingerprint(badFingerprint, ReputationEnforcementMode.AutoBlock, now), Is.EqualTo(ReputationEnforcementAction.Block));
            Assert.That(guard.EvaluateFingerprint(cleanFingerprint, ReputationEnforcementMode.AutoBlock, now), Is.EqualTo(ReputationEnforcementAction.None));
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that CustomModulesPackStore syncs signed HNMO-CUSTOM-PACK-V1 packs from a test Hub across realms
    /// and drives CustomModulesStatus.razor card badges.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CustomModulesSyncFromTestHubAndDriveStatusPageAcrossRealmsAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-1572-cust-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        const string hostId = "0123456789abcdef";

        var hub = await StartTestHubAsync(app =>
        {
            app.MapGet("/api/studio-signed-pack", (string? hostId, string? kind, string? realmKey) =>
            {
                if (!string.Equals(kind, "custom", StringComparison.OrdinalIgnoreCase))
                {
                    return Microsoft.AspNetCore.Http.Results.BadRequest();
                }

                var r = string.IsNullOrWhiteSpace(realmKey) ? "s6" : realmKey;
                var s = r;
                var env = SignEnvelope(
                    privKey,
                    kid,
                    SignedStudioDomains.CustomPackDomain,
                    SignedStudioDomains.CustomPackPrefix,
                    new
                    {
                        hostId,
                        realmKey = r,
                        seasonCode = s,
                        tier = "tier_3_custom_modules",
                        revision = 1,
                        issuedAtUtc = now.AddMinutes(-5),
                        expiresAtUtc = now.AddHours(2),
                        nonce = "cust-" + r,
                        switches = new Dictionary<string, bool>
                        {
                            ["titles"] = true,
                            ["tints"] = false,
                            ["weather"] = true,
                            ["ranks_and_rings"] = false,
                            ["invasions"] = false,
                        },
                        titlesConfig = Array.Empty<object>(),
                        tintsConfig = new { },
                        weatherConfig = Array.Empty<object>(),
                        ranksAndRingsConfig = new { },
                        invasionsConfig = Array.Empty<object>(),
                    });
                return Microsoft.AspNetCore.Http.Results.Text(env, "application/json");
            });
        }).ConfigureAwait(false);

        try
        {
            var store = new CustomModulesPackStore();
            using var http = new HttpClient();

            foreach (var (realm, season) in new[] { ("s6", "s6"), ("s9", "s9"), ("arena", "arena"), ("classic", "classic") })
            {
                var offCtx = CustomModulesPackStore.BuildContext(hostId, realm, season, switchEnabled: false, [pubPem], now);
                var offSync = await store.SyncFromHubAsync(http, hub.BaseUri, tempRoot, offCtx).ConfigureAwait(false);
                Assert.That(offSync.IsValid, Is.False);
                Assert.That(store.IsModuleActive(realm, "titles"), Is.False);

                var onCtx = CustomModulesPackStore.BuildContext(hostId, realm, season, switchEnabled: true, [pubPem], now);
                var onSync = await store.SyncFromHubAsync(http, hub.BaseUri, tempRoot, onCtx).ConfigureAwait(false);
                Assert.That(onSync.IsValid, Is.True, $"Realm {realm}: {onSync.MessageEn}");
                Assert.That(store.IsModuleActive(realm, "titles"), Is.True);
                Assert.That(store.IsModuleActive(realm, "tints"), Is.False);
            }

            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            ctx.Services.AddSingleton(store);
            // Open without passing parameters, matching how a host navigates to /custom-modules-status.
            var page = ctx.Render<CustomModulesStatus>();
            Assert.That(page.FindAll("#custom-modules-not-connected"), Is.Empty);
            Assert.That(page.Find("#open-custom-modules-studio-btn").GetAttribute("href"), Is.EqualTo("https://hnmo.au/studio/custom"));
            Assert.That(page.Find("#custom-modules-waiting-hub").TextContent, Does.Contain("Signed Custom Modules pack loaded for this season (Season 6.3)."));
            Assert.That(page.FindAll("[data-season-key]").Count, Is.EqualTo(4));
            Assert.That(page.Markup, Does.Contain("Arena"));
            Assert.That(page.Markup, Does.Contain("Classic 0.97d"));
            Assert.That(page.Markup, Does.Contain("Active"));
            Assert.That(page.Markup, Does.Contain("Character nameplate"));
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static async Task<(WebApplication App, Uri BaseUri)> StartTestHubAsync(Action<WebApplication> mapRoutes)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        mapRoutes(app);
        await app.StartAsync().ConfigureAwait(false);
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        return (app, new Uri($"http://127.0.0.1:{port}"));
    }

    private static (byte[] PublicKeyPem, Ed25519PrivateKeyParameters PrivateKey) GenerateKeyPair()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var pub = (Ed25519PublicKeyParameters)pair.Public;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pub).GetEncoded();
        var pem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----\n";
        return (Encoding.ASCII.GetBytes(pem), (Ed25519PrivateKeyParameters)pair.Private);
    }

    private static string SignEnvelope(
        Ed25519PrivateKeyParameters privateKey,
        string kid,
        string domain,
        string prefix,
        object payloadObj)
    {
        using var payloadDoc = JsonDocument.Parse(JsonSerializer.Serialize(payloadObj));
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payloadDoc.RootElement);
        var prefixBytes = Encoding.UTF8.GetBytes(prefix);

        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(prefixBytes, 0, prefixBytes.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sig = signer.GenerateSignature();
        var sigB64Url = Convert.ToBase64String(sig).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            domain,
            kid,
            signatureBase64Url = sigB64Url,
            payload = payloadObj,
        });
    }

    /// <summary>
    /// Verifies that <see cref="LoginAction.LoginAsync"/> enforces Reputation Feed modes:
    /// <c>warn_only</c> writes to the host warning list without blocking, <c>auto_block</c> refuses with EN+VI text,
    /// and unreachable or invalid Hub responses fail open without blocking anyone.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReputationFeedThroughRealLoginActionEnforcesWarnBlockAndFailsOpenAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-1572-login-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        var rawDeviceId = "device-token-1572";
        var fpHash = ReputationFeedGuard.HashFingerprint(rawDeviceId);

        var envelope = SignEnvelope(
            privKey,
            kid,
            SignedStudioDomains.ReputationFeedDomain,
            SignedStudioDomains.ReputationFeedPrefix,
            new
            {
                revision = 1,
                issuedAtUtc = now.AddMinutes(-5),
                expiresAtUtc = now.AddDays(7),
                nonce = "rep-login-nonce-1",
                entries = new[]
                {
                    new { fingerprintHash = fpHash, category = "packet_flood", severity = "high" },
                },
            });

        var hub = await StartTestHubAsync(app =>
        {
            app.MapGet("/api/hub-brain/reputation-feed", () => Microsoft.AspNetCore.Http.Results.Text(envelope, "application/json"));
        }).ConfigureAwait(false);

        try
        {
            var config = new GameConfiguration();
            var persistence = new InMemoryPersistenceContextProvider();
            await using var gameContext = new GameContext(
                config,
                persistence,
                Mock.Of<IMapInitializer>(),
                NullLoggerFactory.Instance,
                new PlugInManager(null, NullLoggerFactory.Instance, null, null!),
                Mock.Of<IDropGenerator>(),
                new ConfigurationChangeMediator());
            gameContext.StopPeriodicTasks();

            var guard = new ReputationFeedGuard();
            var settingsPath = Path.Combine(tempRoot, "hub-brain-settings.json");
            var launchpad = new HubBrainLaunchpadService(settingsPath);
            guard.ModeProvider = () => ReputationFeedGuard.ParseMode(launchpad.LoadSettings().ReputationFeedMode);

            using var http = new HttpClient();
            var onCtx = ReputationFeedGuard.BuildContext("0123456789abcdef", switchEnabled: true, [pubPem], now);
            var sync = await guard.SyncFromHubAsync(http, hub.BaseUri, tempRoot, onCtx).ConfigureAwait(false);
            Assert.That(sync.IsValid, Is.True);

            var loginAction = new LoginAction(new BanManagerService(new InMemoryHnmoPlayerStateRowBackend()), null, guard);

            // 1. auto_block refuses login with EN + VI notice.
            launchpad.SaveSettings(new HubBrainLaunchpadService.HubBrainHostSettings { ReputationFeedMode = "auto_block" });
            var loginView = new Mock<IShowLoginResultPlugIn>();
            var noticeView = new Mock<IHnmoBanNoticeViewPlugIn>();
            string? capturedNotice = null;
            noticeView.Setup(v => v.SendBanNoticeAsync(It.IsAny<string>()))
                .Callback<string>(json => capturedNotice = json)
                .Returns(ValueTask.CompletedTask);
            var plugIns = new HNMO.Web.Map.Map.CustomPlugInContainer<IViewPlugIn>();
            plugIns.RegisterPlugIn(loginView.Object);
            plugIns.RegisterPlugIn(noticeView.Object);
            var blockedPlayer = new TestLoginPlayer(gameContext, plugIns, rawDeviceId);

            await loginAction.LoginAsync(blockedPlayer, "badplayer", "pw").ConfigureAwait(false);
            loginView.Verify(v => v.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Once);
            Assert.That(capturedNotice, Does.Contain("Sign-in refused."));
            using (var noticeDoc = JsonDocument.Parse(capturedNotice!))
            {
                Assert.That(noticeDoc.RootElement.GetProperty("messageVi").GetString(), Does.Not.Contain("trên máy chủ"));
                Assert.That(noticeDoc.RootElement.GetProperty("messageVi").GetString(), Does.Contain("quản trị viên"));
            }

            // 2. warn_only records to host warning list and does not block.
            launchpad.SaveSettings(new HubBrainLaunchpadService.HubBrainHostSettings { ReputationFeedMode = "warn_only" });
            var warnLoginView = new Mock<IShowLoginResultPlugIn>();
            var warnPlugIns = new HNMO.Web.Map.Map.CustomPlugInContainer<IViewPlugIn>();
            warnPlugIns.RegisterPlugIn(warnLoginView.Object);
            var warnPlayer = new TestLoginPlayer(gameContext, warnPlugIns, rawDeviceId);

            await loginAction.LoginAsync(warnPlayer, "warnplayer", "pw").ConfigureAwait(false);
            warnLoginView.Verify(v => v.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Never);
            Assert.That(guard.GetWarnings(), Has.Count.EqualTo(1));
            Assert.That(guard.GetWarnings()[0].Username, Is.EqualTo("warnplayer"));

            // 3. Unreachable Hub / invalid feed fails open (nobody blocked even in auto_block).
            var failOpenGuard = new ReputationFeedGuard { ModeProvider = () => ReputationFeedGuard.ParseMode("auto_block") };
            var failedSync = await failOpenGuard.SyncFromHubAsync(http, new Uri("http://127.0.0.1:1"), tempRoot, onCtx).ConfigureAwait(false);
            Assert.That(failedSync.IsValid, Is.False);
            var failOpenLoginAction = new LoginAction(new BanManagerService(new InMemoryHnmoPlayerStateRowBackend()), null, failOpenGuard);
            var failOpenLoginView = new Mock<IShowLoginResultPlugIn>();
            var failOpenPlugIns = new HNMO.Web.Map.Map.CustomPlugInContainer<IViewPlugIn>();
            failOpenPlugIns.RegisterPlugIn(failOpenLoginView.Object);
            var failOpenPlayer = new TestLoginPlayer(gameContext, failOpenPlugIns, rawDeviceId);

            await failOpenLoginAction.LoginAsync(failOpenPlayer, "cleanpass", "pw").ConfigureAwait(false);
            failOpenLoginView.Verify(v => v.ShowLoginResultAsync(LoginResult.AccountBlocked), Times.Never);
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// Verifies F1 (Bearer + X-HNMO-Account headers), F2 (separate per-module switches), and F4 (broken Hub answer
    /// does not wipe the previously synced valid copy) for both ReputationFeedGuard and CustomModulesPackStore.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SyncFromHub_SendsHostAuth_RespectsSeparateModuleSwitches_AndPreservesGoodCopyOnBrokenAnswerAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-1572-f1f4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        const string hostId = "0123456789abcdef";
        var badFingerprint = new string('d', 64);

        var returnBroken = false;
        string? seenRepAuth = null;
        string? seenRepAccountHeader = null;
        string? seenCustAuth = null;
        string? seenCustAccountHeader = null;

        var goodRepEnvelope = SignEnvelope(
            privKey,
            kid,
            SignedStudioDomains.ReputationFeedDomain,
            SignedStudioDomains.ReputationFeedPrefix,
            new
            {
                revision = 1,
                issuedAtUtc = now.AddMinutes(-5),
                expiresAtUtc = now.AddDays(7),
                nonce = "rep-good-1",
                entries = new[]
                {
                    new { fingerprintHash = badFingerprint, category = "packet_flood", severity = "high" },
                },
            });

        var goodCustomEnvelope = SignEnvelope(
            privKey,
            kid,
            SignedStudioDomains.CustomPackDomain,
            SignedStudioDomains.CustomPackPrefix,
            new
            {
                hostId,
                realmKey = "s6",
                seasonCode = "s6",
                tier = "tier_3_custom_modules",
                revision = 1,
                issuedAtUtc = now.AddMinutes(-5),
                expiresAtUtc = now.AddHours(2),
                nonce = "cust-good-1",
                switches = new Dictionary<string, bool>
                {
                    ["titles"] = true,
                    ["tints"] = false,
                    ["weather"] = false,
                    ["ranks_and_rings"] = false,
                    ["invasions"] = false,
                },
                titlesConfig = Array.Empty<object>(),
                tintsConfig = new { },
                weatherConfig = Array.Empty<object>(),
                ranksAndRingsConfig = new { },
                invasionsConfig = Array.Empty<object>(),
            });

        var hub = await StartTestHubAsync(app =>
        {
            app.MapGet("/api/hub-brain/reputation-feed", (Microsoft.AspNetCore.Http.HttpRequest req) =>
            {
                seenRepAuth = req.Headers.Authorization.ToString();
                seenRepAccountHeader = req.Headers["X-HNMO-Account"].ToString();
                return Microsoft.AspNetCore.Http.Results.Text(returnBroken ? "{broken-json" : goodRepEnvelope, "application/json");
            });

            app.MapGet("/api/studio-signed-pack", (Microsoft.AspNetCore.Http.HttpRequest req) =>
            {
                seenCustAuth = req.Headers.Authorization.ToString();
                seenCustAccountHeader = req.Headers["X-HNMO-Account"].ToString();
                return Microsoft.AspNetCore.Http.Results.Text(returnBroken ? "{broken-json" : goodCustomEnvelope, "application/json");
            });
        }).ConfigureAwait(false);

        try
        {
            using var http = new HttpClient();

            // F1 + F4: ReputationFeedGuard sends Bearer + X-HNMO-Account and preserves good copy on broken answer.
            var guard = new ReputationFeedGuard();
            var repCtx = ReputationFeedGuard.BuildContext(hostId, switchEnabled: true, [pubPem], now);
            var repGood = await guard.SyncFromHubAsync(http, hub.BaseUri, tempRoot, repCtx, accountToken: "host-tok-1").ConfigureAwait(false);
            Assert.That(repGood.IsValid, Is.True);
            Assert.That(seenRepAuth, Is.EqualTo("Bearer host-tok-1"));
            Assert.That(seenRepAccountHeader, Is.EqualTo("1"));
            Assert.That(guard.ActiveEntryCount, Is.EqualTo(1));

            // F1 + F2 + F4: CustomModulesPackStore sends Bearer + X-HNMO-Account, respects separate module switches,
            // and preserves good copy on broken answer.
            var store = new CustomModulesPackStore();
            var separateSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["custom:titles-and-crest-glow"] = true,
                ["custom:shader-tint-reskin"] = false,
                ["custom:monster-invasion-builder"] = false,
                ["custom:map-weather-festival"] = false,
                ["custom:rank-badge-and-rings"] = false,
            };
            var custCtx = CustomModulesPackStore.BuildContext(hostId, "s6", "s6", switchEnabled: false, [pubPem], now, moduleSwitches: separateSwitches);
            Assert.That(custCtx.VerifiedPolicySwitches["custom:titles-and-crest-glow"], Is.True);
            Assert.That(custCtx.VerifiedPolicySwitches["custom:map-weather-festival"], Is.False);

            var custGood = await store.SyncFromHubAsync(http, hub.BaseUri, tempRoot, custCtx, accountToken: "host-tok-2").ConfigureAwait(false);
            Assert.That(custGood.IsValid, Is.True);
            Assert.That(seenCustAuth, Is.EqualTo("Bearer host-tok-2"));
            Assert.That(seenCustAccountHeader, Is.EqualTo("1"));
            Assert.That(store.IsModuleActive("s6", "titles", now), Is.True);

            // Broken Hub answers must not wipe either good copy.
            returnBroken = true;
            var repBroken = await guard.SyncFromHubAsync(http, hub.BaseUri, tempRoot, repCtx, accountToken: "host-tok-1").ConfigureAwait(false);
            Assert.That(repBroken.IsValid, Is.False);
            Assert.That(guard.ActiveEntryCount, Is.EqualTo(1));
            Assert.That(guard.EvaluateFingerprint(badFingerprint, ReputationEnforcementMode.AutoBlock, now), Is.EqualTo(ReputationEnforcementAction.Block));

            var custBroken = await store.SyncFromHubAsync(http, hub.BaseUri, tempRoot, custCtx, accountToken: "host-tok-2").ConfigureAwait(false);
            Assert.That(custBroken.IsValid, Is.False);
            Assert.That(store.GetActivePack("s6", now), Is.Not.Null);
            Assert.That(store.IsModuleActive("s6", "titles", now), Is.True);
            Assert.That(store.GetActivePack("s6", now.AddHours(3)), Is.Null);
            Assert.That(store.IsModuleActive("s6", "titles", now.AddHours(3)), Is.False);
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that enabling only the first or only the last Custom Module switch in
    /// <see cref="HubBrainReputationSyncHostedService.ResolveCustomModuleSwitches"/> does not enable the other four.
    /// </summary>
    [Test]
    public void ResolveCustomModuleSwitchesDoesNotBleedAcrossModules()
    {
        var firstMap = HubBrainReputationSyncHostedService.ResolveCustomModuleSwitches(
            policyValid: true,
            new HashSet<string>(["custom:titles-and-crest-glow"], StringComparer.OrdinalIgnoreCase),
            out var anyFirst);
        Assert.That(anyFirst, Is.True);
        Assert.That(firstMap["custom:titles-and-crest-glow"], Is.True);
        Assert.That(firstMap["custom:shader-tint-reskin"], Is.False);
        Assert.That(firstMap["custom:monster-invasion-builder"], Is.False);
        Assert.That(firstMap["custom:map-weather-festival"], Is.False);
        Assert.That(firstMap["custom:rank-badge-and-rings"], Is.False);

        var lastMap = HubBrainReputationSyncHostedService.ResolveCustomModuleSwitches(
            policyValid: true,
            new HashSet<string>(["custom:rank-badge-and-rings"], StringComparer.OrdinalIgnoreCase),
            out var anyLast);
        Assert.That(anyLast, Is.True);
        Assert.That(lastMap["custom:titles-and-crest-glow"], Is.False);
        Assert.That(lastMap["custom:shader-tint-reskin"], Is.False);
        Assert.That(lastMap["custom:monster-invasion-builder"], Is.False);
        Assert.That(lastMap["custom:map-weather-festival"], Is.False);
        Assert.That(lastMap["custom:rank-badge-and-rings"], Is.True);
    }

    private sealed class TestLoginPlayer : Player, IHasClientMachineId
    {
        private readonly ICustomPlugInContainer<IViewPlugIn> _viewPlugIns;

        public TestLoginPlayer(IGameContext gameContext, ICustomPlugInContainer<IViewPlugIn> viewPlugIns, string clientMachineId)
            : base(gameContext)
        {
            this._viewPlugIns = viewPlugIns;
            this.ClientMachineId = clientMachineId;
        }

        public string? ClientMachineId { get; }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => this._viewPlugIns;
    }
}
