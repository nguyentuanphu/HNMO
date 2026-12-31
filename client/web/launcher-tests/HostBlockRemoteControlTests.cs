// <copyright file="HostBlockRemoteControlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>Verifies that Bridge remote control is turned off while a validly signed Hub host block is active.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostBlockRemoteControlTests
{
    [Test]
    public void RemoteControl_IsDeniedWhenSignedHostBlockIsActive_AndAllowedWhenUnblocked()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-hb-remote-").FullName;
        try
        {
            var key = NewKey();
            var pem = Pem(key);
            var now = DateTimeOffset.UtcNow;

            WritePolicy(dir, key, now, revision: 1, blocked: true);
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();

            var store = new PairedDeviceStore(
                Path.Combine(dir, "paired-devices.json"),
                isRemoteControlAllowed: () => !BridgeRuntimeFeaturePolicy.IsHostBlocked(dir, now, HostMachineIdentity.MachineId, string.Empty, pem));
            var pairing = store.StartPairing("Administrator");
            var redeemed = store.RedeemPairing(pairing.Code, "phone");
            var token = redeemed.Device!.Token;

            var ctx = new DefaultHttpContext();
            ctx.Connection.RemoteIpAddress = IPAddress.Parse("100.64.0.10");
            ctx.Request.Headers.Authorization = $"Bearer {token}";

            var blockedAccess = ControlAccessPolicy.Authorize(ctx, "host-tok", store, null, ControlDeviceRole.Viewer, ["100.64.0.10/32"]);
            Assert.That(blockedAccess.Allowed, Is.False);
            Assert.That(blockedAccess.DenyReason, Is.EqualTo(ControlAccessDenyReason.FunctionLocked));

            WritePolicy(dir, key, now.AddMinutes(1), revision: 2, blocked: false);
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();

            var unblockedAccess = ControlAccessPolicy.Authorize(ctx, "host-tok", store, null, ControlDeviceRole.Viewer, ["100.64.0.10/32"]);
            Assert.That(unblockedAccess.Allowed, Is.True);
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Unblock_RemovesStartedRealmImmediately_LeavesHostStoppedRealmAlone_AndStopsAfterThreeFailures()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-hb-unblock-").FullName;
        try
        {
            var settingsPath = Path.Combine(dir, "settings.json");
            File.WriteAllText(settingsPath, "{}");
            var statePath = Path.Combine(dir, "host-block-state.json");
            File.WriteAllText(statePath, """{"StartedUtc":"2026-12-31T00:00:00Z","RunningRealms":["s6","s9"]}""");

            var startedCalls = new List<string>();
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = dir,
                SettingsFilePath = settingsPath,
            };
            var launcher = new GameLauncher(options, dir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideFeaturePolicyForTest = () => new EffectiveFeaturePolicyState(
                    FeaturePolicyStatus.Valid,
                    IsVerified: true,
                    EnforceFeatureGates: false,
                    GlobalDisable: [],
                    EnabledFeatures: [],
                    DisabledFeatures: [],
                    Revision: 2,
                    IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
                    ExpiresAt: DateTimeOffset.UtcNow.AddDays(7),
                    Message: "ok"),
                HostBlockIsRealmRunningOverrideForTests = r => running.Contains(r),
                HostBlockStartRealmOverrideForTests = (r, _) =>
                {
                    startedCalls.Add(r);
                    if (string.Equals(r, "s6", StringComparison.OrdinalIgnoreCase))
                    {
                        running.Add("s6");
                        return Task.FromResult(true);
                    }

                    return Task.FromResult(false);
                },
            };

            // Pass 1: s6 starts (removed from file), s9 fails (1/3).
            await launcher.ApplyActiveSeasonSwitchesAsync();
            Assert.That(startedCalls, Is.EqualTo(new[] { "s6", "s9" }));
            Assert.That(File.Exists(statePath), Is.True);

            // Host stops s6 by hand before next check; s6 must NOT be restarted.
            running.Remove("s6");
            startedCalls.Clear();

            // Pass 2: only s9 retried (2/3).
            await launcher.ApplyActiveSeasonSwitchesAsync();
            Assert.That(startedCalls, Is.EqualTo(new[] { "s9" }));
            Assert.That(File.Exists(statePath), Is.True);

            // Pass 3: s9 fails 3/3 -> removed and file deleted.
            startedCalls.Clear();
            await launcher.ApplyActiveSeasonSwitchesAsync();
            Assert.That(startedCalls, Is.EqualTo(new[] { "s9" }));
            Assert.That(File.Exists(statePath), Is.False);

            // Pass 4: nothing left to retry.
            startedCalls.Clear();
            await launcher.ApplyActiveSeasonSwitchesAsync();
            Assert.That(startedCalls, Is.Empty);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Unblock_DoesNotRestartWhenPolicyIsMissingOrExpired()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-hb-missing-").FullName;
        try
        {
            var settingsPath = Path.Combine(dir, "settings.json");
            File.WriteAllText(settingsPath, "{}");
            var statePath = Path.Combine(dir, "host-block-state.json");
            File.WriteAllText(statePath, """{"StartedUtc":"2026-12-31T00:00:00Z","RunningRealms":["s6"]}""");

            var startedCalls = new List<string>();
            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = dir,
                SettingsFilePath = settingsPath,
            };
            var launcher = new GameLauncher(options, dir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideFeaturePolicyForTest = () => new EffectiveFeaturePolicyState(
                    FeaturePolicyStatus.Missing,
                    IsVerified: false,
                    EnforceFeatureGates: false,
                    GlobalDisable: [],
                    EnabledFeatures: [],
                    DisabledFeatures: [],
                    Revision: 0,
                    IssuedAt: null,
                    ExpiresAt: null,
                    Message: "missing"),
                HostBlockStartRealmOverrideForTests = (r, _) =>
                {
                    startedCalls.Add(r);
                    return Task.FromResult(true);
                },
            };

            await launcher.ApplyActiveSeasonSwitchesAsync();
            Assert.That(startedCalls, Is.Empty);
            Assert.That(File.Exists(statePath), Is.True);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Unblock_WithoutStartOverride_DoesNotDeadlockLifecycleLock()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-hb-nodeadlock-").FullName;
        try
        {
            var settingsPath = Path.Combine(dir, "settings.json");
            File.WriteAllText(settingsPath, "{}");
            var statePath = Path.Combine(dir, "host-block-state.json");
            File.WriteAllText(statePath, """{"StartedUtc":"2026-12-31T00:00:00Z","RunningRealms":["s9"]}""");

            var options = new LauncherOptions
            {
                Enabled = true,
                SavePath = dir,
                SettingsFilePath = settingsPath,
            };
            var launcher = new GameLauncher(options, dir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
            {
                OverrideFeaturePolicyForTest = () => new EffectiveFeaturePolicyState(
                    FeaturePolicyStatus.Valid,
                    IsVerified: true,
                    EnforceFeatureGates: false,
                    GlobalDisable: [],
                    EnabledFeatures: [],
                    DisabledFeatures: [],
                    Revision: 2,
                    IssuedAt: DateTimeOffset.UtcNow,
                    ExpiresAt: DateTimeOffset.UtcNow.AddDays(7),
                    Message: "OK"),
            };

            await launcher.ApplyActiveSeasonSwitchesAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(File.Exists(statePath), Is.True);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private static void WritePolicy(string dir, Ed25519PrivateKeyParameters key, DateTimeOffset now, long revision, bool blocked)
    {
        var switchesJson = blocked
            ? """[{"season":"s6","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Hold","reasonVi":"Khóa","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"s9","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Hold","reasonVi":"Khóa","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"arena","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Hold","reasonVi":"Khóa","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"},{"season":"classic","mode":"emergency-stop","emergencyStop":true,"scope":"global","machineIds":[],"reasonEn":"Hold","reasonVi":"Khóa","until":null,"updatedAt":"2026-12-31T00:00:00.000Z","updatedBy":"owner"}]"""
            : "[]";
        var claimsJson = $$"""
            {"version":1,"machine":"{{HostMachineIdentity.MachineId}}","enforceFeatureGates":false,"globalDisable":[],"enabledFeatures":[],"disabledFeatures":[],"revision":{{revision}},"issuedAt":"{{now:O}}","expiresAt":"{{now.AddDays(7):O}}","seasonSwitches":{{switchesJson}}}
            """;
        var payloadBytes = Encoding.UTF8.GetBytes(claimsJson);
        byte[] input = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payloadBytes];
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(input, 0, input.Length);
        var sig = Convert.ToBase64String(signer.GenerateSignature());
        var envelope = JsonNode.Parse(claimsJson)!.AsObject();
        envelope["payload"] = Convert.ToBase64String(payloadBytes);
        envelope["signature"] = sig;
        File.WriteAllText(
            Path.Combine(dir, HubFolderLimits.StateFileName),
            new JsonObject { ["FeaturePolicy"] = envelope }.ToJsonString());
    }

    private static Ed25519PrivateKeyParameters NewKey()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return (Ed25519PrivateKeyParameters)gen.GenerateKeyPair().Private;
    }

    private static byte[] Pem(Ed25519PrivateKeyParameters key)
    {
        var spki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key.GeneratePublicKey()).GetEncoded();
        return Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(spki)}\n-----END PUBLIC KEY-----\n");
    }
}
