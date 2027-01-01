// <copyright file="CustomModulesSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic.CustomModules;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// End-to-end tests for Custom Modules pack sync, per-module Hub switches, expiry enforcement, and CustomModulesStatus UI.
/// </summary>
[TestFixture]
public class CustomModulesSwitchesTests
{
    /// <summary>
    /// Verifies that CustomModulesPackStore syncs signed HNMO-CUSTOM-PACK-V1 packs from a test Hub across realms
    /// and drives CustomModulesStatus.razor card badges and row 111 table.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CustomModulesSyncFromTestHubAndDriveStatusPageAcrossRealmsAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-cm-sw-" + Guid.NewGuid().ToString("N"));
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
                var env = SignEnvelope(
                    privKey,
                    kid,
                    SignedStudioDomains.CustomPackDomain,
                    SignedStudioDomains.CustomPackPrefix,
                    new
                    {
                        hostId,
                        realmKey = r,
                        seasonCode = r,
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
                Assert.That(store.IsModuleActive(realm, "titles", now), Is.False);

                var onCtx = CustomModulesPackStore.BuildContext(hostId, realm, season, switchEnabled: true, [pubPem], now);
                var onSync = await store.SyncFromHubAsync(http, hub.BaseUri, tempRoot, onCtx).ConfigureAwait(false);
                Assert.That(onSync.IsValid, Is.True, $"Realm {realm}: {onSync.MessageEn}");
                Assert.That(store.IsModuleActive(realm, "titles", now), Is.True);
                Assert.That(store.IsModuleActive(realm, "tints", now), Is.False);
            }

            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            ctx.Services.AddSingleton(store);
            var page = ctx.Render<CustomModulesStatus>();
            Assert.That(page.FindAll("#custom-modules-not-connected"), Is.Empty);
            Assert.That(page.Find("#open-custom-modules-studio-btn").GetAttribute("href"), Is.EqualTo("https://hnmo.au/studio/custom"));
            Assert.That(page.Find("#custom-modules-waiting-hub").TextContent, Does.Contain("Signed Custom Modules pack loaded for this season (Season 6.3)."));
            Assert.That(page.FindAll("[data-season-key]").Count, Is.EqualTo(4));
            Assert.That(page.FindAll("#row111-season-status-table tbody tr").Count, Is.EqualTo(4));
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that <see cref="CustomModulesPackStore.SyncFromHubAsync"/> sends Bearer + X-HNMO-Account,
    /// respects per-module switches, enforces expiry, and preserves a good copy on broken Hub answers.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SyncFromHub_SendsHostAuth_RespectsSeparateModuleSwitches_AndPreservesGoodCopyOnBrokenAnswerAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-cm-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        const string hostId = "abcdef0123456789";

        var returnBroken = false;
        string? seenCustAuth = null;
        string? seenCustAccountHeader = null;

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
                nonce = "cust-auth-nonce-1",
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
            Assert.That(custGood.IsValid, Is.True, $"{custGood.ErrorCode}: {custGood.MessageEn}");
            Assert.That(seenCustAuth, Is.EqualTo("Bearer host-tok-2"));
            Assert.That(seenCustAccountHeader, Is.EqualTo("1"));
            Assert.That(store.IsModuleActive("s6", "titles", now), Is.True);

            returnBroken = true;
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
    /// Verifies that enabling only the first or only the last module switch in
    /// <see cref="CustomModulesPackStore.BuildContext"/> leaves the other four modules off.
    /// </summary>
    [Test]
    public void BuildContext_OnlyFirstOrOnlyLastModuleSwitch_DoesNotEnableOthers()
    {
        var (pubPem, _) = GenerateKeyPair();
        var now = DateTimeOffset.UtcNow;
        const string hostId = "0123456789abcdef";

        var firstOnly = CustomModulesPackStore.BuildContext(
            hostId,
            "s6",
            "s6",
            switchEnabled: false,
            [pubPem],
            now,
            moduleSwitches: new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["custom:titles-and-crest-glow"] = true,
            });
        Assert.That(firstOnly.VerifiedPolicySwitches["custom:titles-and-crest-glow"], Is.True);
        Assert.That(firstOnly.VerifiedPolicySwitches["custom:shader-tint-reskin"], Is.False);
        Assert.That(firstOnly.VerifiedPolicySwitches["custom:monster-invasion-builder"], Is.False);
        Assert.That(firstOnly.VerifiedPolicySwitches["custom:map-weather-festival"], Is.False);
        Assert.That(firstOnly.VerifiedPolicySwitches["custom:rank-badge-and-rings"], Is.False);

        var lastOnly = CustomModulesPackStore.BuildContext(
            hostId,
            "s6",
            "s6",
            switchEnabled: false,
            [pubPem],
            now,
            moduleSwitches: new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                ["custom:rank-badge-and-rings"] = true,
            });
        Assert.That(lastOnly.VerifiedPolicySwitches["custom:titles-and-crest-glow"], Is.False);
        Assert.That(lastOnly.VerifiedPolicySwitches["custom:shader-tint-reskin"], Is.False);
        Assert.That(lastOnly.VerifiedPolicySwitches["custom:monster-invasion-builder"], Is.False);
        Assert.That(lastOnly.VerifiedPolicySwitches["custom:map-weather-festival"], Is.False);
        Assert.That(lastOnly.VerifiedPolicySwitches["custom:rank-badge-and-rings"], Is.True);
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
}
