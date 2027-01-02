// <copyright file="ClientPackUpdateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;
using HNMO.ClientLauncher.Tests;
using NUnit.Framework;

/// <summary>
/// The data of the game in several packs, in the launcher for macOS, whose updated files lie beside the app.
/// </summary>
[TestFixture]
public sealed class ClientPackUpdateTests
{
    private string _app = null!;
    private string _updated = null!;

    /// <summary>Creates the folders.</summary>
    [SetUp]
    public void SetUp()
    {
        var root = Path.Combine(Path.GetTempPath(), $"hnmo-mac-packs-{Guid.NewGuid():N}");
        this._app = Path.Combine(root, "app");
        this._updated = Path.Combine(root, "updated");
        Directory.CreateDirectory(this._app);
        Directory.CreateDirectory(this._updated);
    }

    /// <summary>Removes the folders.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(this._app)!, recursive: true);

    /// <summary>The updated files are played unless a newer app was installed; an app alone is always played.</summary>
    [TestCase("1.0.9", "1.1.0", true)]
    [TestCase("1.1.0", "1.1.0", true)]
    [TestCase("1.1.0", "1.0.9", false)]
    public void ANewerAppWinsOverOlderUpdatedFiles(string app, string updated, bool usesUpdated)
    {
        File.WriteAllText(Path.Combine(this._app, "version.txt"), app);
        File.WriteAllText(Path.Combine(this._updated, "version.txt"), updated);
        Assert.That(ClientHostUpdater.ResolveActiveRoot(this._app, this._updated), Is.EqualTo(this._app), "there are no updated files");

        TestClientPacks.Write(this._updated, new Dictionary<string, byte[]> { ["hnmo.pak"] = [1] });
        Assert.That(ClientHostUpdater.ResolveActiveRoot(this._app, this._updated), Is.EqualTo(usesUpdated ? this._updated : this._app));
        Assert.That(ClientHostUpdater.ResolveActiveRoot(this._app, this._app), Is.EqualTo(this._app));
    }

    /// <summary>The manifest must name exactly the packs of this launcher, each with a plausible size and hash.</summary>
    [Test]
    public void AManifestWithOtherPacksIsRefused()
    {
        var good = Encoding.UTF8.GetString(TestClientPacks.BuildManifest(TestClientPacks.BuildPack([1, 2, 3])));
        Assert.That(ClientPacks.TryParseManifest(Encoding.UTF8.GetBytes(good)), Has.Count.EqualTo(6));
        var bad = new Dictionary<string, string>
        {
            ["the manifest of 1.0.9"] = good[..good.IndexOf(",\"packs\"", StringComparison.Ordinal)] + "}",
            ["an unknown name"] = good.Replace("hnmo-map.pak", "../map.pak", StringComparison.Ordinal),
            ["a pack twice"] = good.Replace("hnmo-map.pak", "hnmo-sound.pak", StringComparison.Ordinal),
            ["another format"] = good.Replace("HNMOPAK1", "HNMOPAK2", StringComparison.Ordinal),
            ["no hash"] = good.Replace("\"sha256\"", "\"sha\"", StringComparison.Ordinal),
            ["a size below zero"] = good.Replace("\"size\":", "\"size\":-", StringComparison.Ordinal),
            ["no JSON"] = good[..^1],
        };
        foreach (var (reason, manifest) in bad)
        {
            Assert.That(ClientPacks.TryParseManifest(Encoding.UTF8.GetBytes(manifest)), Is.Null, reason);
        }
    }

    /// <summary>After a broken connection the finished packs stay, and what the app holds already isn't downloaded at all.</summary>
    [Test]
    public async Task OnlyWhatIsMissingIsDownloadedAsync()
    {
        var files = ClientPacks.Names.ToDictionary(name => "Data/" + name, name => TestClientPacks.BuildPack(Encoding.UTF8.GetBytes(name)));
        TestClientPacks.Write(this._app, new Dictionary<string, byte[]> { ["hnmo-season9.pak"] = files["Data/hnmo-season9.pak"], ["hnmo.pak"] = files["Data/hnmo-map.pak"] });
        var plan = new ClientUpdatePlan(
            "1.1.0",
            "generation",
            [.. files.Select(file => new ClientManifestFileEntry(file.Key, Convert.ToHexString(SHA256.HashData(file.Value)).ToLowerInvariant(), file.Value.Length, "https://srv.test/" + file.Key))],
            files.Values.Sum(content => content.LongLength));
        using var site = new Site(files) { Broken = "/Data/hnmo-sound.pak" };
        using var http = new HttpClient(site, disposeHandler: false);

        Assert.That(async () => await PakRepairAndUpdater.ExecuteUpdateAsync(this._updated, plan, http, installedRoot: this._app), Throws.Exception);
        Assert.That(File.Exists(Path.Combine(this._updated, "Data", "hnmo.pak")), Is.False);
        site.Broken = null;
        Assert.That(await PakRepairAndUpdater.ExecuteUpdateAsync(this._updated, plan, http, installedRoot: this._app), Is.True);

        foreach (var (path, content) in files)
        {
            Assert.That(await File.ReadAllBytesAsync(Path.Combine(this._updated, path)), Is.EqualTo(content), path);
        }

        Assert.That(
            site.Served,
            Is.EquivalentTo(files.Keys.Where(path => path != "Data/hnmo-season9.pak").Select(path => "/" + path)),
            "every pack once, and the one which the app holds not at all");
    }

    private sealed class Site(IReadOnlyDictionary<string, byte[]> files) : HttpMessageHandler
    {
        public string? Broken { get; set; }

        public List<string> Served { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == this.Broken)
            {
                throw new HttpRequestException("The connection was closed.");
            }

            this.Served.Add(path);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(files[path[1..]]) });
        }
    }
}
