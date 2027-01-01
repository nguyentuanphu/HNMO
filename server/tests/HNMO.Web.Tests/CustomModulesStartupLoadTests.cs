// <copyright file="CustomModulesStartupLoadTests.cs" company="HNMO">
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
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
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
/// Verifies that real season startup loads saved Custom Modules packs and refreshes via Hub exchange
/// across multiple seasons (s6, s9), while keeping everything OFF and starting cleanly without Hub,
/// with an expired pack, or with a wrong/tampered pack.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class CustomModulesStartupLoadTests
{
    private string? _prevStateFile;
    private string? _prevMachineId;

    [SetUp]
    public void SetUp()
    {
        this._prevStateFile = DeveloperHub.StateFile;
        this._prevMachineId = DeveloperHub.MachineId;
    }

    [TearDown]
    public void TearDown()
    {
        DeveloperHub.StateFile = this._prevStateFile;
        DeveloperHub.MachineId = this._prevMachineId ?? string.Empty;
    }

    /// <summary>
    /// Verifies startup pack load + Hub refresh across two seasons (s6 and s9), plus fail-closed
    /// fallback when Hub is unreachable, pack is expired, or pack is bound to another host.
    /// </summary>
    [Test]
    public async Task StartupLoadsAndRefreshesPacksAcrossTwoSeasonsAndFailsClosedSafelyAsync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-cm-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        const string hostId = "0123456789abcdef";

        DeveloperHub.StateFile = Path.Combine(tempRoot, "developer-hub.json");
        DeveloperHub.MachineId = hostId;
        var policySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["hub-brain:custom-modules"] = true,
            ["custom:titles-and-crest-glow"] = true,
            ["custom:map-weather-festival"] = true,
        };

        var s6Saved = SignCustomPack(privKey, kid, hostId, "s6", revision: 1, now.AddMinutes(-10), now.AddHours(2), titles: true, weather: false);
        var s9Expired = SignCustomPack(privKey, kid, hostId, "s9", revision: 1, now.AddHours(-5), now.AddMinutes(-5), titles: true, weather: true);
        var s6WrongHost = SignCustomPack(privKey, kid, "fedcba9876543210", "s6", revision: 2, now.AddMinutes(-5), now.AddHours(2), titles: true, weather: true);

        var packsDir = Path.Combine(tempRoot, "custom-modules");
        Directory.CreateDirectory(packsDir);
        File.WriteAllText(Path.Combine(packsDir, "custom-pack-s6.json"), s6Saved);
        File.WriteAllText(Path.Combine(packsDir, "custom-pack-s9.json"), s9Expired);

        var hub = await StartTestHubAsync(app =>
        {
            app.MapGet("/api/studio-signed-pack", (string? realmKey) =>
            {
                var r = string.IsNullOrWhiteSpace(realmKey) ? "s6" : realmKey;
                var env = SignCustomPack(privKey, kid, hostId, r, revision: 2, now.AddMinutes(-2), now.AddHours(4), titles: true, weather: true);
                return Microsoft.AspNetCore.Http.Results.Text(env, "application/json");
            });
        }).ConfigureAwait(false);

        try
        {
            var store = new CustomModulesPackStore();
            using var http = new HttpClient();

            // 1. Without Hub: s6 loads valid saved pack; s9 expired pack stays OFF cleanly.
            var s6Local = store.LoadSavedForSeason(tempRoot, "s6", "s6", [pubPem], now, policySwitches);
            Assert.That(s6Local, Is.Not.Null);
            Assert.That(s6Local!.IsValid, Is.True);
            Assert.That(store.IsModuleActive("s6", "titles", now), Is.True);
            Assert.That(store.IsModuleActive("s6", "weather", now), Is.False);

            var s9Local = store.LoadSavedForSeason(tempRoot, "s9", "s9", [pubPem], now, policySwitches);
            Assert.That(s9Local, Is.Not.Null);
            Assert.That(s9Local!.IsValid, Is.False);
            Assert.That(store.IsModuleActive("s9", "titles", now), Is.False);

            // 2. Wrong host pack on disk: everything stays OFF cleanly.
            var wrongDir = Path.Combine(tempRoot, "wrong-host");
            Directory.CreateDirectory(Path.Combine(wrongDir, "custom-modules"));
            File.WriteAllText(Path.Combine(wrongDir, "custom-modules", "custom-pack-s6.json"), s6WrongHost);
            var wrongStore = new CustomModulesPackStore();
            var wrongRes = wrongStore.LoadSavedForSeason(wrongDir, "s6", "s6", [pubPem], now, policySwitches);
            Assert.That(wrongRes!.IsValid, Is.False);
            Assert.That(wrongStore.IsModuleActive("s6", "titles", now), Is.False);

            // 3. With Hub: both s6 and s9 refresh to revision 2 and activate both permitted switches.
            await store.InitializeForSeasonAsync(tempRoot, "s6", "s6", http, hub.BaseUri, [pubPem], now, overridePolicySwitches: policySwitches).ConfigureAwait(false);
            await store.InitializeForSeasonAsync(tempRoot, "s9", "s9", http, hub.BaseUri, [pubPem], now, overridePolicySwitches: policySwitches).ConfigureAwait(false);
            Assert.That(store.IsModuleActive("s6", "titles", now), Is.True);
            Assert.That(store.IsModuleActive("s6", "weather", now), Is.True);
            Assert.That(store.IsModuleActive("s9", "titles", now), Is.True);
            Assert.That(store.IsModuleActive("s9", "weather", now), Is.True);
        }
        finally
        {
            await hub.App.DisposeAsync().ConfigureAwait(false);
            try { Directory.Delete(tempRoot, recursive: true); } catch (IOException) { }
        }
    }

    private static string SignPolicyEnvelope(Ed25519PrivateKeyParameters privKey, string kid, string machineId, DateTimeOffset now, string[] features)
    {
        var payloadObj = new
        {
            schema = "hnmo-feature-policy-v1",
            revision = 1,
            issuedAtUtc = now.AddMinutes(-5),
            expiresAtUtc = now.AddHours(2),
            machineId,
            features,
            globalDisable = Array.Empty<string>(),
            disabledFeatures = Array.Empty<string>(),
        };
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var signer = new Ed25519Signer();
        signer.Init(true, privKey);
        signer.BlockUpdate(payloadBytes, 0, payloadBytes.Length);
        var sig = Convert.ToBase64String(signer.GenerateSignature());
        return JsonSerializer.Serialize(new
        {
            format = "HNMO-POLICY-V1",
            kid,
            payloadBase64 = Convert.ToBase64String(payloadBytes),
            signatureBase64 = sig,
        });
    }

    private static string SignCustomPack(Ed25519PrivateKeyParameters privKey, string kid, string hostId, string realmKey, int revision, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc, bool titles, bool weather)
    {
        var payloadObj = new
        {
            hostId,
            realmKey,
            seasonCode = realmKey,
            tier = "tier_3_custom_modules",
            revision,
            issuedAtUtc,
            expiresAtUtc,
            nonce = "cm-" + realmKey + "-" + revision,
            switches = new Dictionary<string, bool>
            {
                ["titles"] = titles,
                ["tints"] = false,
                ["weather"] = weather,
                ["ranks_and_rings"] = false,
                ["invasions"] = false,
            },
            titlesConfig = Array.Empty<object>(),
            tintsConfig = new { },
            weatherConfig = Array.Empty<object>(),
            ranksAndRingsConfig = new { },
            invasionsConfig = Array.Empty<object>(),
        };
        using var payloadDoc = JsonDocument.Parse(JsonSerializer.Serialize(payloadObj));
        var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payloadDoc.RootElement);
        var prefixBytes = Encoding.UTF8.GetBytes(SignedStudioDomains.CustomPackPrefix);
        var signer = new Ed25519Signer();
        signer.Init(true, privKey);
        signer.BlockUpdate(prefixBytes, 0, prefixBytes.Length);
        signer.BlockUpdate(canonicalPayload, 0, canonicalPayload.Length);
        var sigB64Url = Convert.ToBase64String(signer.GenerateSignature()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            domain = SignedStudioDomains.CustomPackDomain,
            kid,
            signatureBase64Url = sigB64Url,
            payload = payloadObj,
        });
    }

    private static (byte[] PublicPem, Ed25519PrivateKeyParameters PrivateKey) GenerateKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        var pub = (Ed25519PublicKeyParameters)kp.Public;
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pub).GetEncoded();
        var pem = "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(spki) + "\n-----END PUBLIC KEY-----\n";
        return (Encoding.UTF8.GetBytes(pem), (Ed25519PrivateKeyParameters)kp.Private);
    }

    private static async Task<(WebApplication App, Uri BaseUri)> StartTestHubAsync(Action<WebApplication> mapRoutes)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        mapRoutes(app);
        await app.StartAsync().ConfigureAwait(false);
        var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(addr));
    }
}
