// <copyright file="FeatureGateBridgeSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Bridge and launcher runtime enforcement tests covering <c>whitelabel-classic:auto-tunnel</c>
/// (<see cref="CloudflaredTunnelService"/>), <c>enterprise-security:shield</c>
/// (<see cref="VisitorLimits"/>, <see cref="BridgeRateLimiter"/>), and <c>whitelabel-classic:classic</c> / 4-realm
/// <see cref="BridgeRuntimeFeaturePolicy"/> evaluation.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateBridgeSwitchesTests
{
    private string? _tempDir;
    private string? _saveDir;

    [SetUp]
    public void SetUp()
    {
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-bridge-" + Guid.NewGuid().ToString("N"));
        this._saveDir = Path.Combine(this._tempDir, "save");
        Directory.CreateDirectory(this._saveDir);
    }

    [TearDown]
    public void TearDown()
    {
        BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = null;
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [Test]
    public async Task AutoTunnel_Enforces403WhenDisabled_AndAllowsStartAttemptWhenEnabledAsync()
    {
        var allowed = false;
        using var tunnel = new CloudflaredTunnelService(this._tempDir!, NullLogger.Instance, () => allowed);

        // Disabled -> StartAsync refuses with HTTP 403 and GetStatus reports disabled error.
        var (okOff, statusOff, errorOff, statusObjOff, keyOff) = await tunnel.StartAsync(
            18080,
            "quick",
            token: null,
            publicUrl: null,
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(okOff, Is.False);
        Assert.That(statusOff, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(keyOff, Is.EqualTo("autoTunnelDisabled"));
        Assert.That(errorOff, Does.Contain("Auto-tunnel is paused"));
        Assert.That(errorOff, Does.Not.Contain("whitelabel-classic").And.Not.Contain("Hub"), "user-facing text must not name internal feature ids");
        Assert.That(statusObjOff.Running, Is.False);
        Assert.That(statusObjOff.ErrorKey, Is.EqualTo("autoTunnelDisabled"));
        Assert.That(statusObjOff.Error, Does.Not.Contain("whitelabel-classic").And.Not.Contain("Hub"));

        // Re-enabled -> proceeds past feature gate cleanly (reaches binary/conflict check cleanly when cloudflared missing).
        allowed = true;
        var (okOn, statusOn, errorOn, statusObjOn, keyOn) = await tunnel.StartAsync(
            18080,
            "quick",
            token: null,
            publicUrl: null,
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(okOn, Is.False);
        Assert.That(statusOn, Is.EqualTo(StatusCodes.Status409Conflict));
        Assert.That(errorOn, Does.Contain("cloudflared"));
        Assert.That(keyOn, Is.EqualTo("cloudflaredNotInstalled"));
        Assert.That(statusObjOn.Error, Is.Null);
        Assert.That(statusObjOn.ErrorKey, Is.Null);
    }

    [Test]
    public void VisitorLimits_EnforcesPerIpAndBurstCapsWhenShieldOn_PassThroughWhenShieldOff()
    {
        var shieldEnabled = true;
        var limits = new VisitorLimits(
            new VisitorLimitOptions { ConnectionsPerAddress = 2, NewConnectionsPerMinute = 10, PacketsPerSecond = 2, PacketBurst = 2 },
            () => shieldEnabled);
        var remoteIp = IPAddress.Parse("203.0.113.42");

        // Shield ON: 3rd concurrent connection from external IP is rejected; packet bucket bursts at 2.
        using (var p1 = limits.TryOpen(remoteIp))
        using (var p2 = limits.TryOpen(remoteIp))
        {
            Assert.That(p1, Is.Not.Null);
            Assert.That(p2, Is.Not.Null);
            Assert.That(limits.TryOpen(remoteIp), Is.Null);
        }

        var onBucket = limits.NewBucket();
        Assert.That(onBucket.TryTake(), Is.True);
        Assert.That(onBucket.TryTake(), Is.True);
        Assert.That(onBucket.TryTake(), Is.False);

        // Shield OFF: external anti-flood shield limits relax while constructor options stay intact.
        shieldEnabled = false;
        using var off1 = limits.TryOpen(remoteIp);
        using var off2 = limits.TryOpen(remoteIp);
        using var off3 = limits.TryOpen(remoteIp);
        Assert.That(off1, Is.Not.Null);
        Assert.That(off2, Is.Not.Null);
        Assert.That(off3, Is.Not.Null);

        var offBucket = limits.NewBucket();
        Assert.That(offBucket.TryTake(), Is.True);
        Assert.That(offBucket.TryTake(), Is.True);
        Assert.That(offBucket.TryTake(), Is.True);
    }

    [Test]
    public async Task BridgeRateLimiter_EnforcesExternalCapWhenShieldOn_PreservesLoopbackSafetyCeilingWhenShieldOffAsync()
    {
        var shieldOn = false;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(opts => BridgeRateLimiter.Configure(opts, () => shieldOn));
        await using var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Remote-Ip", out var ipHeader)
                && IPAddress.TryParse(ipHeader.ToString(), out var parsedIp))
            {
                ctx.Connection.RemoteIpAddress = parsedIp;
            }

            await next().ConfigureAwait(false);
        });
        app.UseRateLimiter();
        app.MapGet("/shield-probe", () => Results.Ok("ok")).RequireRateLimiting("website-read");
        await app.StartAsync().ConfigureAwait(false);

        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            // 1. Shield OFF -> external visitor traffic beyond 240/min is NOT blocked by commercial Shield limiter.
            for (var i = 0; i < 260; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "/shield-probe");
                req.Headers.Add("X-Test-Remote-Ip", "198.51.100.77");
                using var resp = await client.SendAsync(req).ConfigureAwait(false);
                Assert.That((int)resp.StatusCode, Is.EqualTo(200), $"Shield OFF should allow request #{i + 1}");
            }

            // 2. Shield ON -> same external visitor hits HTTP 429 once 240 token burst drains.
            shieldOn = true;
            var hit429 = false;
            for (var i = 0; i < 300; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "/shield-probe");
                req.Headers.Add("X-Test-Remote-Ip", "198.51.100.88");
                using var resp = await client.SendAsync(req).ConfigureAwait(false);
                if ((int)resp.StatusCode == StatusCodes.Status429TooManyRequests)
                {
                    hit429 = true;
                    break;
                }
            }

            Assert.That(hit429, Is.True, "Shield ON must throttle external visitor floods with HTTP 429.");
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public void BridgeRuntimeFeaturePolicy_EvaluatesSignedClassicAndPerRealmPausesAcross4Realms()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var now = DateTimeOffset.UtcNow;
        var machine = "bridge-test-machine";
        var policyJson = SignPolicy(
            priv,
            machine,
            revision: 7,
            issuedAt: now.AddMinutes(-1),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["whitelabel-classic:classic"]);

        File.WriteAllText(
            Path.Combine(this._saveDir!, HubFolderLimits.StateFileName),
            new JsonObject
            {
                ["FeaturePolicy"] = JsonNode.Parse(policyJson),
                ["FeaturePolicyRevision"] = 7L,
                ["FeaturePolicyIssuedAtUtc"] = now.AddMinutes(-1).ToString("O"),
            }.ToJsonString());

        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("classic", this._saveDir, now, machine, string.Empty, pubPem), Is.False);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("s6", this._saveDir, now, machine, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("s9", this._saveDir, now, machine, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("arena", this._saveDir, now, machine, string.Empty, pubPem), Is.True);

        // Per-realm pause in save/hnmo-state.json isolates classic/arena/s9/s6 independently.
        File.WriteAllText(
            Path.Combine(this._saveDir!, "hnmo-state.json"),
            JsonSerializer.Serialize(new
            {
                version = 1,
                sections = new
                {
                    hostFeaturePauses = new
                    {
                        PauseFeatures = new[] { "payments-vip:stripe" },
                        PauseFeaturesByRealm = new Dictionary<string, string[]>
                        {
                            ["s9"] = ["whitelabel-classic:auto-tunnel"],
                        },
                    },
                },
            }));

        foreach (var realm in new[] { "s6", "s9", "classic", "arena" })
        {
            Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("payments-vip:stripe", this._saveDir, realm, now, machine, string.Empty, pubPem), Is.False);
        }

        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._saveDir, "s9", now, machine, string.Empty, pubPem), Is.False);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._saveDir, "s6", now, machine, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._saveDir, "arena", now, machine, string.Empty, pubPem), Is.True);
        Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._saveDir, "classic", now, machine, string.Empty, pubPem), Is.True);
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static string SignPolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var disabledList = disabledFeatures ?? [];
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = Array.Empty<string>(),
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var prefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var input = new byte[prefix.Length + payloadBytes.Length];
        prefix.CopyTo(input);
        payloadBytes.CopyTo(input.AsSpan(prefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(input, 0, input.Length);
        return JsonSerializer.Serialize(new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = Array.Empty<string>(),
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signer.GenerateSignature()),
        });
    }
}
