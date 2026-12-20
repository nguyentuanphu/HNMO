// <copyright file="BuildSeasonsPayloadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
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
            Assert.That(root.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo("off"));
        });
    }

    /// <summary>Verifies <c>s9</c> is false when Season 9 is enabled but <c>Data_S9</c> is unavailable.</summary>
    [Test]
    public void BuildSeasonsPayload_EnabledSeasonNineWithoutDataPack_ReportsFalse()
    {
        var options = new LauncherOptions { SeasonSixEnabled = true, SeasonNineEnabled = true };
        var payload = ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: false);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));

        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("s9").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("connect").GetProperty("s9").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(doc.RootElement.GetProperty("realms").GetProperty("s9").GetProperty("state").GetString(), Is.EqualTo("off"));
            Assert.That(doc.RootElement.GetProperty("realms").GetProperty("s9").GetProperty("ready").GetBoolean(), Is.False);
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
}
