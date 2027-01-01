// <copyright file="CustomModulesHourlyRefreshTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Verifies that <see cref="DeveloperHubWeeklyService.RunHourlyTickAsync"/> refreshes Custom Modules packs
/// for every season process (<c>s9</c>, <c>arena</c>, <c>classic</c>) even when <c>_isPrimaryHub()</c> is <c>false</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class CustomModulesHourlyRefreshTests
{
    private DirectoryInfo _dir = null!;
    private string? _prevHub;
    private string? _prevStateFile;
    private string _prevMachineId = string.Empty;

    /// <summary>Sets up an isolated temp directory and developer-hub state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-cm-hourly-");
        this._prevHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._prevStateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._prevMachineId = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "0123456789abcdef";
        DeveloperHub.ResetMemoryState();
    }

    /// <summary>Restores environment and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._prevHub);
        DeveloperHub.StateFile = this._prevStateFile;
        DeveloperHub.MachineId = this._prevMachineId;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies that a non-primary season (<c>s9</c>) skips primary-hub reporting on the hourly tick
    /// while still refreshing its Custom Modules pack and turning off a module disabled at the Hub.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NonPrimarySeasonRefreshesCustomModulesAndTurnsOffDisabledModuleAsync()
    {
        var (pubPem, privKey) = GenerateKeyPair();
        var kid = Ed25519Verifier.ComputeKeyId(pubPem)!;
        var now = DateTimeOffset.UtcNow;
        var hostId = DeveloperHub.MachineId;
        var policySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["hub-brain:custom-modules"] = true,
            ["custom:titles-and-crest-glow"] = true,
        };

        var packsDir = Path.Combine(this._dir.FullName, "custom-modules");
        Directory.CreateDirectory(packsDir);
        File.WriteAllText(
            Path.Combine(packsDir, "custom-pack-s9.json"),
            SignCustomPack(privKey, kid, hostId, "s9", revision: 1, now.AddMinutes(-10), now.AddHours(2), titles: true));

        var store = new CustomModulesPackStore();
        store.LoadSavedForSeason(this._dir.FullName, "s9", "s9", [pubPem], now, policySwitches);
        Assert.That(store.IsModuleActive("s9", "titles", now), Is.True);

        string? requestedRealm = null;
        using var http = new HttpClient(new StubHandler(req =>
        {
            var query = req.RequestUri?.Query ?? string.Empty;
            var marker = "realmKey=";
            var idx = query.IndexOf(marker, StringComparison.Ordinal);
            if (idx >= 0)
            {
                requestedRealm = Uri.UnescapeDataString(query[(idx + marker.Length)..].Split('&')[0]);
            }

            var env = SignCustomPack(privKey, kid, hostId, "s9", revision: 2, now.AddMinutes(-1), now.AddHours(2), titles: false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(env, Encoding.UTF8, "application/json"),
            };
        }));

        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var licences = new Mock<IHostLicenseProvider>();
        var service = new DeveloperHubWeeklyService(
            servers.Object,
            licences.Object,
            NullLogger<DeveloperHubWeeklyService>.Instance,
            isPrimaryHub: () => false);

        var ranPrimary = await service.RunHourlyTickAsync(
            packStore: store,
            customModulesHttp: http,
            customModulesPublicKeysPem: [pubPem],
            nowUtc: now,
            overridePolicySwitches: policySwitches,
            realmKeyOverride: "s9").ConfigureAwait(false);

        Assert.That(ranPrimary, Is.False);
        Assert.That(requestedRealm, Is.EqualTo("s9"));
        Assert.That(store.IsModuleActive("s9", "titles", now), Is.False);
    }

    private static string SignCustomPack(
        Ed25519PrivateKeyParameters privKey,
        string kid,
        string hostId,
        string realmKey,
        int revision,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        bool titles)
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
            nonce = "cm-hourly-" + realmKey + "-" + revision,
            switches = new Dictionary<string, bool>
            {
                ["titles"] = titles,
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

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
