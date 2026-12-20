// <copyright file="UriSchemeAndProfileTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

[TestFixture]
public sealed class UriSchemeAndProfileTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Test]
    public void TryParseJoinUri_ParsesAllFieldsAndSeasonsCleanly()
    {
        var ok = UriSchemeRegistrar.TryParseJoinUri(
            "hnmo://join?host=play.hnmo.example&port=44706&name=Hoai+Niem&season=classic&url=https://hnmo.example/home&serverId=srv1&user=knight&ticket=tok123",
            out var req);

        Assert.That(ok, Is.True);
        Assert.That(req, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(req!.Host, Is.EqualTo("play.hnmo.example"));
            Assert.That(req.Port, Is.EqualTo(44706));
            Assert.That(req.Name, Is.EqualTo("Hoai Niem"));
            Assert.That(req.Season, Is.EqualTo("classic"));
            Assert.That(req.WebsiteUrl, Is.EqualTo("https://hnmo.example"));
            Assert.That(req.ServerId, Is.EqualTo("srv1"));
            Assert.That(req.Username, Is.EqualTo("knight"));
            Assert.That(req.Ticket, Is.EqualTo("tok123"));
        });
    }

    [TestCase("hnmo://join?host=127.0.0.1&password=secret")]
    [TestCase("hnmo://join?host=127.0.0.1&pass=secret")]
    [TestCase("hnmo://join?host=127.0.0.1&pwd=secret")]
    [TestCase("hnmo://join?host=127.0.0.1&ticket=only-ticket")]
    [TestCase("hnmo://join?host=bad host&port=44406")]
    [TestCase("hnmo://join?host=127.0.0.1&port=70000")]
    [TestCase("https://join?host=127.0.0.1")]
    public void TryParseJoinUri_RejectsUnsafeOrMalformedUris(string raw)
    {
        Assert.That(UriSchemeRegistrar.TryParseJoinUri(raw, out var req), Is.False);
        Assert.That(req, Is.Null);
    }

    [Test]
    public void IsPathInsideUpdateStaging_DetectsStagingPaths()
    {
        var tempStaging = Path.Combine(_tempDir, ".hnmo-update-staging", "runner", "HNMO.exe");
        var backslashStaging = tempStaging.Replace('/', '\\');
        Assert.That(UriSchemeRegistrar.IsPathInsideUpdateStaging("/Applications/HNMO.app/.hnmo-update-staging/job1/HNMO"), Is.True);
        Assert.That(UriSchemeRegistrar.IsPathInsideUpdateStaging(backslashStaging), Is.True);
        Assert.That(UriSchemeRegistrar.IsPathInsideUpdateStaging(@"\HNMO\.hnmo-update-staging\runner\HNMO.exe"), Is.True);
        Assert.That(UriSchemeRegistrar.IsPathInsideUpdateStaging("/Applications/HNMO.app/Contents/MacOS/HNMO"), Is.False);
    }

    [Test]
    public async Task SingleInstanceJoinIpc_ForwardsJoinUriToPrimaryAsync()
    {
        var endpoint = OperatingSystem.IsWindows()
            ? "hnmo-test-pipe-" + Guid.NewGuid().ToString("N")[..12]
            : Path.Combine("/tmp", "hnmo-t-" + Guid.NewGuid().ToString("N")[..8] + ".sock");

        using var primary = SingleInstanceJoinIpc.TryAcquirePrimary(endpoint);
        Assert.That(primary, Is.Not.Null);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listenerTask = primary!.ListenAsync(uri => tcs.TrySetResult(uri), cts.Token);

        const string sample = "hnmo://join?host=127.0.0.1&port=44406&season=s9";
        var sent = await SingleInstanceJoinIpc.TrySendToPrimaryAsync(sample, endpoint, cts.Token);
        Assert.That(sent, Is.True);

        var received = await tcs.Task.WaitAsync(cts.Token);
        Assert.That(received, Is.EqualTo(sample));

        cts.Cancel();
        await listenerTask;
    }

    [Test]
    public void HostProfileLoader_PrefersBundleParentOverEmbeddedResources()
    {
        var parentDir = Path.Combine(_tempDir, "PlayerDownloads");
        var appMacOsDir = Path.Combine(parentDir, "HNMO.app", "Contents", "MacOS");
        var appResourcesDir = Path.Combine(parentDir, "HNMO.app", "Contents", "Resources");
        Directory.CreateDirectory(appMacOsDir);
        Directory.CreateDirectory(Path.Combine(appResourcesDir, "Data"));
        File.WriteAllBytes(Path.Combine(appResourcesDir, "Data", "hnmo.pak"), new byte[] { 1, 2, 3 });

        File.WriteAllText(
            Path.Combine(appResourcesDir, HostProfileLoader.ProfileFileName),
            """{"schemaVersion":1,"displayName":"Embedded Realm","host":"embedded.example","port":44406,"season":"s6"}""");
        File.WriteAllText(
            Path.Combine(parentDir, HostProfileLoader.ProfileFileName),
            """{"schemaVersion":1,"displayName":"Sibling Classic","host":"sibling.example","port":44406,"season":"classic"}""");

        var loaded = HostProfileLoader.Load(appMacOsDir);
        Assert.That(loaded.Status, Is.EqualTo(HostProfileStatus.Loaded));
        Assert.That(loaded.Profile!.DisplayName, Is.EqualTo("Sibling Classic"));
        Assert.That(loaded.Profile.Host, Is.EqualTo("sibling.example"));
        Assert.That(loaded.Profile.Season, Is.EqualTo("classic"));

        var dataRoot = HostProfileLoader.ResolveClientDataDirectory(appMacOsDir);
        Assert.That(dataRoot, Is.EqualTo(Path.GetFullPath(appResourcesDir)));
    }
}
