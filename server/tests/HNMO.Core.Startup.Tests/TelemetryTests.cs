// <copyright file="TelemetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

/// <summary>Tests what a realm sends to a collector.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class TelemetryTests
{
    private readonly ConcurrentQueue<(string Path, string Body)> _received = [];
    private readonly TestExtensions _extensions = new(_ => new PlayableContent());
    private HttpListener _collector = null!;
    private Task _receiving = null!;
    private string _address = null!;
    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        this._received.Clear();
        this._extensions.Log.Clear();
        this._extensions.Refusal = null;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            this._address = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}";
        }

        this._collector = new();
        this._collector.Prefixes.Add(this._address + "/");
        this._collector.Start();
        this._receiving = this.ReceiveAsync();
        this._folder = Directory.CreateTempSubdirectory("hnmo").FullName;
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        this._collector.Close();
        await this._receiving.ConfigureAwait(false);
        Directory.Delete(this._folder, true);
    }

    /// <summary>Each realm sends its log and its numbers, all with the same name of the service.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task CollectorGetsEverythingAsync(string season)
    {
        await this.WriteSettingsAsync(this._address).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, this._extensions, RunningRealm.FindPortOffset(), settingsFolder: this._folder, args: "-demo").ConfigureAwait(false))
        {
            await realm.ConnectAsync(45901, 4).ConfigureAwait(false);
            using (realm.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Test").BeginScope(new Dictionary<string, object> { ["account"] = "ScopeOfTest" }))
            {
                realm.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Test").LogInformation("Said {What}.", "SomethingSpecial");
            }

            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        var logs = this.GetAll("/v1/logs");
        var numbers = this.GetAll("/v1/metrics");
        Assert.Multiple(() =>
        {
            Assert.That(logs, Does.Contain("service.name").And.Contain("hnmo").And.Contain("SomethingSpecial").And.Contain("ScopeOfTest"));
            Assert.That(logs, Does.Contain($"The realm {season} starts.").Or.Contain($"The realm \"{season}\" starts."), "Also what comes before the servers.");
            Assert.That(numbers, Does.Contain("service.name").And.Contain("hnmo"));
            foreach (var name in new[] { "HNMO.Network.Connection", "ConnectionCount", "OutgoingBytes", "HNMO.GameLogic.GameContext", "PlayerCount", "System.Runtime" })
            {
                Assert.That(numbers, Does.Contain(name));
            }
        });
        Assert.That(this._extensions.Log.Count(x => x.RenderMessage(null).Contains("SomethingSpecial", StringComparison.Ordinal)), Is.EqualTo(1), "The usual log has it, too, and only once.");
    }

    /// <summary>Without an address, nothing of this is there.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t")]
    public async Task NothingWithoutAddressAsync(string? address)
    {
        await this.WriteSettingsAsync(address).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), settingsFolder: this._folder, args: "-demo").ConfigureAwait(false);
        Assert.That((realm.Services.GetService<MeterProvider>(), realm.Services.GetService<TracerProvider>()), Is.EqualTo(((MeterProvider?)null, (TracerProvider?)null)));
        Assert.That(realm.Services.GetServices<ILoggerProvider>(), Is.Empty);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        Assert.That(this._received, Is.Empty);
    }

    /// <summary>A collector which isn't there doesn't disturb the realm.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingCollectorAsync()
    {
        this._collector.Stop();
        await this.WriteSettingsAsync(this._address).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), settingsFolder: this._folder, args: "-demo").ConfigureAwait(false);
        Assert.That(await realm.ConnectAsync(45901, 4).ConfigureAwait(false), Has.Length.EqualTo(4));
        Assert.That(await realm.EndAsync().WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>A start which fails still tells the reason in the usual log.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedStartAsync()
    {
        await this.WriteSettingsAsync(this._address).ConfigureAwait(false);
        this._extensions.Refusal = "NotToday";
        Assert.That(await new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = this._folder }.RunAsync(["-demo"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this._extensions.Problems.Single(), Does.Contain("NotToday"));

        this._extensions.Refusal = null;
        var other = new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = this._folder };
        Assert.That(await other.RunAsync(["-demo", "-version:unknown"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this.GetAll("/v1/logs"), Does.Contain("There is no version").And.Not.Contain("NotToday"), "The first one ended before anybody knew the collector.");
    }

    /// <summary>The name of the service wins over the variable. The specification says the opposite, but the calls it names have this effect.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NameStaysAsync()
    {
        await this.WriteSettingsAsync(this._address, "OtherName").ConfigureAwait(false);
        Assert.That(await new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = this._folder }.RunAsync(["-demo", "-version:unknown"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this.GetAll("/v1/logs"), Does.Contain("hnmo").And.Not.Contain("OtherName"));
    }

    private Task WriteSettingsAsync(string? address, string? name = null)
        => File.WriteAllTextAsync(
            Path.Combine(this._folder, "appsettings.json"),
            JsonSerializer.Serialize(new Dictionary<string, string?> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = address, ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf", ["OTEL_SERVICE_NAME"] = name }));

    private string GetAll(string path) => string.Concat(this._received.Where(x => x.Path == path).Select(x => x.Body));

    private async Task ReceiveAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await this._collector.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            using var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body).ConfigureAwait(false);
            this._received.Enqueue((context.Request.Url!.AbsolutePath, Encoding.UTF8.GetString(body.ToArray())));
            context.Response.Close();
        }
    }
}
