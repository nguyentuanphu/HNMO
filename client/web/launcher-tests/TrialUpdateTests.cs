using System.Net;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Tray;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class TrialUpdateTests
{
    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
    private static readonly TimeOnly Four = new(4, 0);

    [Test]
    public void BuildUpdateCheckBody_IncludesHostLinkAndVersionOnlyWhenLinked()
    {
        var unlinked = HnmoUpdater.BuildUpdateCheckBody("m1", "l1", "stamp1", "win-x64", null, null, null, "1.0.9");
        Assert.That(unlinked.ContainsKey("hostLink"), Is.False);
        Assert.That(unlinked.ContainsKey("version"), Is.False);

        var link = new HostAccountLinkState
        {
            Payload = "cGF5bG9hZA==",
            Signature = "c2ln",
            KeyId = "k1",
        };
        var linked = HnmoUpdater.BuildUpdateCheckBody("m1", "l1", "stamp1", "win-x64", null, null, link, "1.0.9");
        Assert.That(linked["version"]?.GetValue<string>(), Is.EqualTo("1.0.9"));
        var linkObj = linked["hostLink"]!.AsObject();
        Assert.That(linkObj["payload"]?.GetValue<string>(), Is.EqualTo("cGF5bG9hZA=="));
        Assert.That(linkObj["signature"]?.GetValue<string>(), Is.EqualTo("c2ln"));
        Assert.That(linkObj["keyId"]?.GetValue<string>(), Is.EqualTo("k1"));
    }

    [Test]
    public async Task HostUpdateService_TesterWithWaitingVersion_OffersSignedTrialVersion()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var sigBytes = key.SignatureFile(manifestBytes);
            var hubJson = JsonSerializer.Serialize(new
            {
                tester = true,
                testVersion = true,
                manifestVersion = "1.1.0",
                notes = "Trial build",
                signedManifest = Convert.ToBase64String(manifestBytes),
                manifestSignature = Convert.ToBase64String(sigBytes),
            });

            using var http = new HttpClient(new StubHandler(_ => OkJson(hubJson)));
            var trialCalls = 0;
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.9", "2026-12-30", "Stable", "Ổn định"), null)),
                ct =>
                {
                    trialCalls++;
                    return LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct);
                });

            await service.TickAsync(atStart: true, CancellationToken.None);

            Assert.That(trialCalls, Is.EqualTo(1));
            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.1.0"));
            Assert.That(view.TestVersion, Is.True);
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_TesterWithoutWaitingVersion_KeepsRegularRelease()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var hubJson = JsonSerializer.Serialize(new { tester = true, manifestVersion = "1.0.9" });

            using var http = new HttpClient(new StubHandler(_ => OkJson(hubJson)));
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.10", "2026-12-30", "Stable", "Ổn định"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct));

            await service.TickAsync(atStart: true, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_NotTester_KeepsRegularRelease()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var hubJson = JsonSerializer.Serialize(new { manifestVersion = "1.0.10", notes = "Regular" });

            using var http = new HttpClient(new StubHandler(_ => OkJson(hubJson)));
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.10", "2026-12-30", "Regular", "Thường"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct));

            await service.TickAsync(atStart: true, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_NotLinked_MakesNoExtraRequest()
    {
        var temp = CreateTempDir();
        try
        {
            var trialCalls = 0;
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.10", "2026-12-30", "Regular", "Thường"), null)),
                _ =>
                {
                    trialCalls++;
                    return Task.FromResult<(LatestRelease?, string?, bool)>((null, null, false));
                });

            await service.TickAsync(atStart: true, CancellationToken.None);

            Assert.That(trialCalls, Is.EqualTo(0));
            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_HubSilent_FallsBackToRegularReleaseWithoutFailing()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);

            using var http = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")));
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.10", "2026-12-30", "Regular", "Thường"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct));

            await service.TickAsync(atStart: true, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
            Assert.That(view.LastCheckProblem, Is.Null);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_WrongSignature_RefusesTrialVersion()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var trustedKey = TrialTestKey.Create();
            var untrustedKey = TrialTestKey.Create();
            var trust = new UpdateTrust([trustedKey.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var wrongSigBytes = untrustedKey.SignatureFile(manifestBytes);
            var hubJson = JsonSerializer.Serialize(new
            {
                tester = true,
                testVersion = true,
                manifestVersion = "1.1.0",
                notes = "Tampered trial",
                signedManifest = Convert.ToBase64String(manifestBytes),
                manifestSignature = Convert.ToBase64String(wrongSigBytes),
            });

            using var http = new HttpClient(new StubHandler(_ => OkJson(hubJson)));
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((null, null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct));

            await service.TickAsync(atStart: true, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.Null);
            Assert.That(view.TestVersion, Is.False);
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.None));
            Assert.That(view.LastCheckProblem, Does.StartWith(LatestReleaseFile.SignatureProblemPrefix));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_BadSignatureWithNewerPublicVersion_OffersPublicVersion()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var trustedKey = TrialTestKey.Create();
            var untrustedKey = TrialTestKey.Create();
            var trust = new UpdateTrust([trustedKey.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var wrongSigBytes = untrustedKey.SignatureFile(manifestBytes);
            var hubJson = JsonSerializer.Serialize(new
            {
                tester = true,
                testVersion = true,
                manifestVersion = "1.1.0",
                notes = "Tampered trial",
                signedManifest = Convert.ToBase64String(manifestBytes),
                manifestSignature = Convert.ToBase64String(wrongSigBytes),
            });

            using var http = new HttpClient(new StubHandler(_ => OkJson(hubJson)));
            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.10", "2026-12-30", "Public", "Công khai"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct));

            await service.TickAsync(atStart: true, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_TrialWithdrawnWhileScheduled_DropsSchedule()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var sigBytes = key.SignatureFile(manifestBytes);
            var offering = true;
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
            using var http = new HttpClient(new StubHandler(_ => OkJson(offering
                ? JsonSerializer.Serialize(new
                {
                    tester = true,
                    testVersion = true,
                    manifestVersion = "1.1.0",
                    notes = "Trial build",
                    signedManifest = Convert.ToBase64String(manifestBytes),
                    manifestSignature = Convert.ToBase64String(sigBytes),
                })
                : JsonSerializer.Serialize(new { tester = true, manifestVersion = "1.0.9" }))));

            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.9", "2026-12-30", "Current", "Hiện tại"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct),
                clock);

            await service.TickAsync(atStart: true, CancellationToken.None);
            Assert.That(service.View().Latest, Is.EqualTo("1.1.0"));
            Assert.That(service.View().TestVersion, Is.True);
            Assert.That(service.View().Phase, Is.EqualTo(HostUpdatePhases.Scheduled));

            offering = false;
            clock.Advance(HostUpdatePlanner.CheckEvery);
            await service.TickAsync(atStart: false, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.Null);
            Assert.That(view.TestVersion, Is.False);
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.None));
            Assert.That(view.ScheduledUtc, Is.Null);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_TrialWithdrawnWhileNewerPublicExists_SchedulesPublicVersion()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var sigBytes = key.SignatureFile(manifestBytes);
            var offering = true;
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
            using var http = new HttpClient(new StubHandler(_ => OkJson(offering
                ? JsonSerializer.Serialize(new
                {
                    tester = true,
                    testVersion = true,
                    manifestVersion = "1.1.0",
                    notes = "Trial build",
                    signedManifest = Convert.ToBase64String(manifestBytes),
                    manifestSignature = Convert.ToBase64String(sigBytes),
                })
                : JsonSerializer.Serialize(new { tester = true, manifestVersion = "1.0.10" }))));

            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease(offering ? "1.0.9" : "1.0.10", "2026-12-30", "Public", "Công khai"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct),
                clock);

            await service.TickAsync(atStart: true, CancellationToken.None);
            Assert.That(service.View().Latest, Is.EqualTo("1.1.0"));
            Assert.That(service.View().TestVersion, Is.True);

            offering = false;
            clock.Advance(HostUpdatePlanner.CheckEvery);
            await service.TickAsync(atStart: false, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.0.10"));
            Assert.That(view.TestVersion, Is.False);
            Assert.That(view.Phase, Is.EqualTo(HostUpdatePhases.Scheduled));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public async Task HostUpdateService_TrialScheduledAndHubSilent_KeepsTrialState()
    {
        var temp = CreateTempDir();
        try
        {
            WriteHostLink(temp);
            var key = TrialTestKey.Create();
            var trust = new UpdateTrust([key.PublicPem]);
            var manifestBytes = CreateManifestBytes("1.1.0");
            var sigBytes = key.SignatureFile(manifestBytes);
            var hubOnline = true;
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
            using var http = new HttpClient(new StubHandler(_ =>
            {
                if (!hubOnline)
                {
                    throw new HttpRequestException("offline");
                }

                return OkJson(JsonSerializer.Serialize(new
                {
                    tester = true,
                    testVersion = true,
                    manifestVersion = "1.1.0",
                    notes = "Trial build",
                    signedManifest = Convert.ToBase64String(manifestBytes),
                    manifestSignature = Convert.ToBase64String(sigBytes),
                }));
            }));

            var service = CreateService(
                temp,
                _ => Task.FromResult<(LatestRelease?, string?)>((new LatestRelease("1.0.9", "2026-12-30", "Current", "Hiện tại"), null)),
                ct => LatestReleaseFile.FetchTrialAsync(http, "https://hub.example.test/api/update-check", new { }, trust, "1.0.9", ct),
                clock);

            await service.TickAsync(atStart: true, CancellationToken.None);
            var scheduledBefore = service.View().ScheduledUtc;
            Assert.That(service.View().Latest, Is.EqualTo("1.1.0"));
            Assert.That(service.View().TestVersion, Is.True);

            hubOnline = false;
            clock.Advance(HostUpdatePlanner.CheckEvery);
            await service.TickAsync(atStart: false, CancellationToken.None);

            var view = service.View();
            Assert.That(view.Latest, Is.EqualTo("1.1.0"));
            Assert.That(view.TestVersion, Is.True);
            Assert.That(view.Phase, Is.Not.EqualTo(HostUpdatePhases.None));
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    [Test]
    public void TrayUpdateStatus_ParsesTestVersionFlag()
    {
        using var doc = JsonDocument.Parse("""{"current":"1.0.9","latest":"1.1.0","available":true,"state":"idle","testVersion":true}""");
        var status = TrayState.ParseUpdateStatus(doc.RootElement);
        Assert.That(status, Is.Not.Null);
        Assert.That(status!.TestVersion, Is.True);
    }

    private static HostUpdateService CreateService(
        string saveDir,
        Func<CancellationToken, Task<(LatestRelease? Release, string? Problem)>> readLatest,
        Func<CancellationToken, Task<(LatestRelease? Release, string? Problem, bool HubAnswered)>> readTrial,
        FixedTimeProvider? clock = null)
    {
        return new HostUpdateService(
            saveDir,
            new FakeActions(),
            readLatest,
            () => (Four, Sydney),
            clock ?? new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero)),
            NullLogger.Instance,
            readTrial: readTrial);
    }

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "hnmo-trial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void WriteHostLink(string saveDir)
    {
        var json = """
            {
              "HostAccountLink": {
                "Payload": "cGF5bG9hZA==",
                "Signature": "c2ln",
                "KeyId": "k1"
              }
            }
            """;
        File.WriteAllText(Path.Combine(saveDir, HubFolderLimits.StateFileName), json);
    }

    private static byte[] CreateManifestBytes(string version)
    {
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version,
            packageTarget = "win-x64",
            platform = "win",
            architecture = "x64",
            files = new[]
            {
                new { path = "HNMO.Launcher.dll", size = 10, sha256 = new string('a', 64), exec = false },
            },
        });
        return Encoding.UTF8.GetBytes(json);
    }

    private static HttpResponseMessage OkJson(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => this._utcNow;
        public void Advance(TimeSpan by) => this._utcNow += by;
    }

    private sealed class FakeActions : IHostUpdateActions
    {
        public string CurrentVersion => "1.0.9";
        public bool UpdaterBusy => false;
        public string? LastInstallProblem() => null;
        public Task NoticeAsync(int minutesLeft, bool savePlayers, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task LogAsync(string text, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<HostUpdateOutcome> PrepareAsync(CancellationToken cancellationToken) => Task.FromResult(HostUpdateOutcome.Ok);
        public Task<HostUpdateOutcome> InstallAsync(CancellationToken cancellationToken) => Task.FromResult(HostUpdateOutcome.Ok);
    }

    private sealed class TrialTestKey
    {
        private Ed25519PrivateKeyParameters _private = null!;
        public byte[] PublicPem { get; private set; } = [];
        public string KeyId => UpdateTrust.KeyIdOf(this.PublicPem)!;

        public static TrialTestKey Create()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            var pair = generator.GenerateKeyPair();
            using var text = new StringWriter();
            var writer = new PemWriter(text);
            writer.WriteObject(pair.Public);
            writer.Writer.Flush();
            return new TrialTestKey { _private = (Ed25519PrivateKeyParameters)pair.Private, PublicPem = Encoding.ASCII.GetBytes(text.ToString()) };
        }

        public byte[] SignatureFile(byte[] data)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, this._private);
            signer.BlockUpdate(data, 0, data.Length);
            var signature = Convert.ToBase64String(signer.GenerateSignature());
            return Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"algorithm":"Ed25519","keyId":"{{this.KeyId}}","signature":"{{signature}}"}""" + "\n");
        }
    }
}
