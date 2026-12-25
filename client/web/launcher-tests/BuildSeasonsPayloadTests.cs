// <copyright file="BuildSeasonsPayloadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
using HNMO.Network;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying top-level <c>s9</c> in <c>/data/seasons.json</c> requires both
/// <see cref="LauncherOptions.SeasonNineEnabled"/> and <c>seasonNineDataAvailable</c>.
/// </summary>
[TestFixture]
public sealed class BuildSeasonsPayloadTests
{
    /// <summary>Verifies <c>s9</c> is false when Season 9 is disabled even if <c>Data_S9</c> is present.</summary>
    [Test]
    public void BuildSeasonsPayload_DisabledSeasonNineWithDataPack_ReportsFalseAndOff()
    {
        var options = new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = false };
        var payload = ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: true);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));
        var root = doc.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo("off"));
        });
    }

    /// <summary>
    /// Verifies <c>s9</c>, <c>chat.s9</c>, and dependent <c>arena</c> are disabled when <c>Data_S9</c> is unavailable
    /// and Season 9 is Arena's only other season (i324: Arena needs any one of S6.3, S9 or Classic).
    /// </summary>
    [Test]
    public void BuildSeasonsPayload_EnabledSeasonNineWithoutDataPack_ReportsFalseAndNullChatAndDisablesArena()
    {
        var options = new LauncherOptions
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
            SettingsFilePath = string.Empty,
        };
        var sources = new[]
        {
            new RealmSource("s6", "http://127.0.0.1:1", true, 44406),
            new RealmSource("s9", "http://127.0.0.1:2", true, 44506),
            new RealmSource("arena", "http://127.0.0.1:3", true, 44606),
        };
        var catalog = new RealmEndpointCatalog(() => sources, null, () => null);
        var readiness = new RealmReadiness(new UnusedChannelFactory(), catalog, NullLogger.Instance, new ProxyHeader.OffsetSetting(10_000, null));
        readiness.Store(new RealmReadinessState("s9", ReadinessStates.Ready, true, true, true, 44506, DateTime.UtcNow, DateTime.UtcNow, null, [], [], null, null, 10_000, null));
        readiness.Store(new RealmReadinessState("arena", ReadinessStates.Ready, true, true, true, 44606, DateTime.UtcNow, DateTime.UtcNow, null, [], [], null, null, 10_000, null));

        var payload = ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: readiness, seasonNineDataAvailable: false);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));
        var root = doc.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("arena").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("connect").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("chat").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo("off"));
            Assert.That(root.GetProperty("realms").GetProperty("s9").GetProperty("ready").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("realms").GetProperty("arena").GetProperty("state").GetString(), Is.EqualTo("off"));
            Assert.That(root.GetProperty("realms").GetProperty("arena").GetProperty("ready").GetBoolean(), Is.False);
        });
    }

    /// <summary>Verifies <c>Classic</c> satisfies Arena dependencies (#712) even when Season 9 data is absent.</summary>
    [Test]
    public void BuildSeasonsPayload_ClassicWithArenaWithoutS9Data_KeepsArenaEnabled()
    {
        var options = new LauncherOptions
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            SettingsFilePath = string.Empty,
        };
        var payload = ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: false);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));
        var root = doc.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("chat").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(root.GetProperty("classic").GetBoolean(), Is.True);
            Assert.That(root.GetProperty("arena").GetBoolean(), Is.True);
            Assert.That(root.GetProperty("chat").GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Number));
        });
    }

    /// <summary>Verifies <c>s9</c> is true only when both Season 9 is enabled and <c>Data_S9</c> is available.</summary>
    [Test]
    public void BuildSeasonsPayload_EnabledSeasonNineWithDataPack_ReportsTrue()
    {
        var options = new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = true };
        var payload = ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: true);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));

        Assert.That(doc.RootElement.GetProperty("s9").GetBoolean(), Is.True);
    }

    private sealed class UnusedChannelFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No relay connection is expected in this test.");
    }
}
