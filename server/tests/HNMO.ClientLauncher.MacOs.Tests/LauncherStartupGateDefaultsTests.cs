// <copyright file="LauncherStartupGateDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HNMO.ClientLauncher.Core;
using HNMO.Integrity;
using HNMO.Interfaces;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

/// <summary>
/// Tests of <see cref="LauncherStartupGate"/> and <see cref="AutoIncidentReporter"/> as the launchers call them, without the values
/// which other tests hand over.
/// </summary>
[TestFixture]
public sealed class LauncherStartupGateDefaultsTests
{
    private const string Version = "1.1.0-rc1";
    private string _folder = string.Empty;

    /// <summary>Creates the folder.</summary>
    [SetUp]
    public void SetUp() => this._folder = Directory.CreateTempSubdirectory("hnmo-gate-").FullName;

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, recursive: true);

    /// <summary>A lease is made for the id of this computer; the launcher has to compare it with the same id.</summary>
    [Test]
    public void LeaseForThisComputerIsAccepted()
    {
        var key = this.WriteLease(HostMachineIdentity.MachineId);
        var result = LauncherStartupGate.EvaluateLauncherFolder(this._folder, this._folder, Version, [key]);
        Assert.That(result.ReasonCode, Is.EqualTo("authorized"));
    }

    /// <summary>A lease for another computer is still refused.</summary>
    [Test]
    public void LeaseForAnotherComputerIsRefused()
    {
        var key = this.WriteLease("0123456789abcdef");
        var result = LauncherStartupGate.EvaluateLauncherFolder(this._folder, this._folder, Version, [key]);
        Assert.That(result.ReasonCode, Is.EqualTo("machine_mismatch"));
    }

    /// <summary>Without keys handed over, the ones of the hub's documents count, so a lease of somebody else fails by its signature.</summary>
    [Test]
    public void KeysOfTheHubAreUsedByDefault()
    {
        this.WriteLease(HostMachineIdentity.MachineId);
        var result = LauncherStartupGate.EvaluateLauncherFolder(this._folder, this._folder, Version);
        Assert.That(result.ReasonCode, Is.EqualTo("invalid_signature"));
    }

    /// <summary>A crash is reported with its type and place, without its message and not longer than the hub takes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrashReportHasNoMessageAsync()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var reporter = new AutoIncidentReporter(client, "0123456789abcdef", Version, true, getEnvironmentVariable: _ => null);

        Exception fault;
        try
        {
            throw new InvalidOperationException("Account 'somebody' " + new string('x', 2000));
        }
        catch (InvalidOperationException ex)
        {
            fault = new AggregateException(ex);
        }

        Assert.That(await reporter.ReportCrashAsync(fault, "P0").ConfigureAwait(false), Is.True);
        await reporter.ReportAsync(IncidentCategory.GameplayBug, "P1", "desktop-launcher", "LONG", new string('y', 2000)).ConfigureAwait(false);

        using var crash = JsonDocument.Parse(handler.Bodies[0]);
        using var other = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Multiple(() =>
        {
            Assert.That(handler.Bodies[0], Does.Not.Contain("somebody"));
            Assert.That(crash.RootElement.GetProperty("code").GetString(), Is.EqualTo(nameof(InvalidOperationException)));
            Assert.That(other.RootElement.GetProperty("summaryRedacted").GetString(), Has.Length.EqualTo(512));
        });
    }

    private byte[] WriteLease(string machineId)
    {
        var key = new Ed25519PrivateKeyParameters(new SecureRandom());
        var payload = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddHours(1).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["machineIdHash"] = PreReleaseStartupGate.ComputeMachineIdHash(machineId),
            ["nonce"] = "n1",
            ["versionTag"] = Version,
        };
        byte[] signed = [.. PreReleaseStartupGate.LeaseDomainPrefix, .. JsonSerializer.SerializeToUtf8Bytes(payload)];
        var signer = new Ed25519Signer();
        signer.Init(true, key);
        signer.BlockUpdate(signed, 0, signed.Length);
        var signature = Convert.ToBase64String(signer.GenerateSignature()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var lease = new { schemaVersion = 1, domain = "HNMO-CANARY-LEASE-V1", kid = "test", signatureBase64Url = signature, payload };
        File.WriteAllBytes(Path.Combine(this._folder, LauncherStartupGate.CanaryLeaseFileName), JsonSerializer.SerializeToUtf8Bytes(lease));
        return key.GeneratePublicKey().GetEncoded();
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }
}
