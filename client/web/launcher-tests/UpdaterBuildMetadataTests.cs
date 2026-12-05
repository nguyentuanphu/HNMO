// The updater (bridge/Updater.cs) and the build metadata of a package (version.json / manifest.json "buildMetadata",
// written by tools/write-update-manifest.py): the updater's own parser reads both the old and the new manifest, an update
// whose only change is the build metadata brings only version.json, and an offer of the same version with another build
// is not an update (the version rules are unchanged).
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class UpdaterBuildMetadataTests
{
    // The shape write-update-manifest.py writes (compact, files sorted by path, buildMetadata after files).
    private const string NewManifest = """
        {"version":"1.0.3","build":"HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261205","files":[{"path":"server/app.dll","size":3,"sha256":"aaaa","exec":false},{"path":"version.json","size":10,"sha256":"bbbb","exec":false}],"buildMetadata":{"schemaVersion":1,"buildId":"20261205T010203Z-0123456789ab-1a2b3c4d","commitSha":"0123456789abcdef0123456789abcdef01234567","shortSha":"0123456789ab","builtAtUtc":"2026-12-05T01:02:03Z","dirty":false,"revisionState":"clean","source":"ci","packageTarget":"portable","platform":"portable","architecture":"multi","ciRunId":"47379931107","ciRunAttempt":"1"}}
        """;

    private const string OldManifest = """
        {"version":"1.0.2","build":"HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261204","files":[{"path":"server/app.dll","size":3,"sha256":"aaaa","exec":false},{"path":"version.json","size":10,"sha256":"cccc","exec":false}]}
        """;

    private string? _previousHub;

    /// <summary>The tests talk to a stub hub: they need a hub address even when the test run turned the real one off.</summary>
    [SetUp]
    public void UseAStubHub()
    {
        this._previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
    }

    /// <summary>Gives the test run its hub setting back.</summary>
    [TearDown]
    public void GiveTheHubSettingBack() => Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHub);

    [Test]
    public void TheUpdatersManifestParserReadsANewManifestAndIgnoresItsBuildMetadata()
    {
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(NewManifest)!;
        Assert.That(manifest.Version, Is.EqualTo("1.0.3"));
        Assert.That(manifest.Build, Is.EqualTo("HNMO-1abdb72e-f72e-457c-93d5-3141ad991109-20261205"));
        Assert.That(manifest.Files.Select(f => f.Path), Is.EqualTo(new[] { "server/app.dll", "version.json" }));
    }

    [Test]
    public void TheUpdatersManifestParserStillReadsAnOldManifest()
    {
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(OldManifest)!;
        Assert.That(manifest.Version, Is.EqualTo("1.0.2"));
        Assert.That(manifest.Files, Has.Count.EqualTo(2));
    }

    [TestCase("""{"version": "1.0.3", "build": "HNMO-x-20261205", "buildMetadata": {"schemaVersion": 1, "commitSha": null}}""", "1.0.3")]
    [TestCase("""{"version": "1.0.2", "build": "HNMO-x-20261204"}""", "1.0.2")]
    [TestCase("""{"version": "1.0.1"}""", "1.0.1")]
    public void TheVersionComesFromVersionJsonWithOrWithoutBuildMetadata(string versionJson, string expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-version-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "version.json"), versionJson);
            Assert.That(HnmoUpdater.ReadVersion(root), Is.EqualTo(expected));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void BetweenAnOldAndANewManifestOnlyTheChangedFilesAreCopied()
    {
        var (copies, removes) = HnmoUpdater.Diff(JsonSerializer.Deserialize<UpdateManifest>(OldManifest)!, JsonSerializer.Deserialize<UpdateManifest>(NewManifest)!);
        Assert.That(copies.Select(c => c.Path), Is.EqualTo(new[] { "version.json" }), "server/app.dll has the same hash: not copied");
        Assert.That(removes, Is.Empty);
    }

    [Test]
    public async Task AnUpdateThatOnlyChangesTheBuildMetadataDownloadsOnlyVersionJsonAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-meta-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(root, "server"));
        Directory.CreateDirectory(save);
        try
        {
            var dll = Encoding.UTF8.GetBytes("same-dll");
            var oldVersion = Encoding.UTF8.GetBytes("""{"version": "1.0.2", "build": "HNMO-x-20261204", "buildMetadata": {"schemaVersion": 1, "commitSha": "1111111111111111111111111111111111111111"}}""");
            var newVersion = Encoding.UTF8.GetBytes("""{"version": "1.0.3", "build": "HNMO-x-20261205", "buildMetadata": {"schemaVersion": 1, "commitSha": "2222222222222222222222222222222222222222"}}""");
            File.WriteAllBytes(Path.Combine(root, "server", "app.dll"), dll);
            File.WriteAllBytes(Path.Combine(root, "version.json"), oldVersion);
            var installed = $$$"""
                {"version":"1.0.2","build":"HNMO-x-20261204","files":[{"path":"server/app.dll","size":{{{dll.Length}}},"sha256":"{{{Sha(dll)}}}","exec":false},{"path":"version.json","size":{{{oldVersion.Length}}},"sha256":"{{{Sha(oldVersion)}}}","exec":false}],"buildMetadata":{"schemaVersion":1,"commitSha":"1111111111111111111111111111111111111111"}}
                """;
            File.WriteAllText(Path.Combine(root, "manifest.json"), installed);

            var downloads = new List<string>();
            var handler = new StubHubHandler((req, _) =>
            {
                if (req.RequestUri!.AbsolutePath == "/api/update-check")
                {
                    var answer = $$"""
                        {"manifestVersion":"1.0.3","downloadBase":"https://hub.example/api/update-file","token":"tok",
                         "files":[{"path":"server/app.dll","sha256":"{{Sha(dll)}}","size":{{dll.Length}}},{"path":"version.json","sha256":"{{Sha(newVersion)}}","size":{{newVersion.Length}}}]}
                        """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
                }

                downloads.Add(req.RequestUri.Query);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(req.RequestUri.Query.Contains("version.json", StringComparison.Ordinal) ? newVersion : dll) });
            });
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var status = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(status.Current, Is.EqualTo("1.0.2"));
            Assert.That(status.Available, Is.True);

            var plan = await updater.StageAuthorizedUpdateForTestAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(plan, Is.Not.Null);
            Assert.That(plan!.Copies.Select(c => c.Path), Is.EqualTo(new[] { "version.json" }));
            Assert.That(downloads, Is.EqualTo(new[] { "?path=version.json" }), "the unchanged server/app.dll is not downloaded again");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task TheSameVersionWithAnotherBuildIsNotOfferedAsAnUpdateAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-same-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            var installedVersion = Encoding.UTF8.GetBytes("""{"version": "1.0.2", "build": "HNMO-x-20261204", "buildMetadata": {"schemaVersion": 1, "commitSha": "1111111111111111111111111111111111111111"}}""");
            File.WriteAllBytes(Path.Combine(root, "version.json"), installedVersion);
            File.WriteAllText(Path.Combine(root, "manifest.json"), $$"""{"version":"1.0.2","build":"HNMO-x-20261204","files":[{"path":"version.json","size":{{installedVersion.Length}},"sha256":"{{Sha(installedVersion)}}"}]}""");
            var handler = new StubHubHandler((req, _) =>
            {
                var answer = """
                    {"manifestVersion":"1.0.2","downloadBase":"https://hub.example/api/update-file","token":"tok",
                     "files":[{"path":"version.json","sha256":"9999999999999999999999999999999999999999999999999999999999999999","size":10}]}
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
            });
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var status = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(status.Available, Is.False, "same version, other build: not newer, so not offered");
            var (ok, message) = updater.Start(() => Task.CompletedTask);
            Assert.That(ok, Is.False);
            Assert.That(message, Is.EqualTo("No newer version is offered."));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task TheStatusShowsTheInstalledRunningAndOfferedBuildsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-updater-builds-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            File.WriteAllText(Path.Combine(root, "version.json"), """{"version": "1.0.2", "build": "HNMO-x-20261204"}""");
            File.WriteAllText(Path.Combine(root, "manifest.json"), """{"version":"1.0.2","build":"HNMO-x-20261204","files":[]}""");
            var handler = new StubHubHandler((_, _) =>
            {
                var answer = """
                    {"manifestVersion":"1.0.3","downloadBase":"https://hub.example/api/update-file","token":"tok",
                     "files":[{"path":"version.json","sha256":"9999999999999999999999999999999999999999999999999999999999999999","size":10}],
                     "buildMetadata":{"schemaVersion":1,"buildId":"20261205T010203Z-0123456789ab-1a2b3c4d","commitSha":"0123456789abcdef0123456789abcdef01234567","shortSha":"0123456789ab","builtAtUtc":"2026-12-05T01:02:03Z","dirty":false,"revisionState":"clean","source":"ci","packageTarget":"portable","platform":"portable","architecture":"multi","ciRunId":"1","ciRunAttempt":"1"}}
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
            });
            var updater = new HnmoUpdater(root, save, 8080, 8095, new StubClientFactory(handler), NullLogger.Instance, () => "aaaa1111bbbb2222", () => "cccc3333dddd4444");
            var status = await updater.StatusAsync(true, CancellationToken.None).ConfigureAwait(false);
            Assert.That(status.Installed!.BuildLine, Is.EqualTo("Build revision: Unknown (legacy package)"), "a legacy package never crashes the status");
            Assert.That(status.Running, Is.Not.Null);
            Assert.That(status.AvailableBuild!.ShortSha, Is.EqualTo("0123456789ab"));
            Assert.That(status.AvailableBuild.Version, Is.EqualTo("1.0.3"));
            var json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.That(json, Does.Contain("\"buildLine\":\"Build revision: Unknown (legacy package)\""));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class StubClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }
}
