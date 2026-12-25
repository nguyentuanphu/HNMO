// <copyright file="I312OverLimitGraceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using HNMO.GameLogic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Requirements tests for i312 H3: over-limit grace is retired for unlicensed hosts; player capacity
/// caps apply immediately at 10 (free tier) or the valid licence's MaxPlayers limit.
/// </summary>
[TestFixture]
[NonParallelizable]
public class I312OverLimitGraceTests
{
    private string _tempDir = string.Empty;
    private string? _previousStateFile;
    private string? _previousHubEnv;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i312-h3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.ResetMemoryState();
        LicensedPlayerLimit.Reset();
    }

    [TearDown]
    public void TearDown()
    {
        LicensedPlayerLimit.ResetVerification();
        LicensedPlayerLimit.Reset();
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._previousStateFile;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Verifies <see cref="DeveloperHub.AllowOverLimit"/> always returns false and never records a grace start timestamp.</summary>
    [Test]
    public void AllowOverLimitAlwaysReturnsFalse()
    {
        var now = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.AllowOverLimit(now), Is.False);
            Assert.That(DeveloperHub.AllowOverLimit(now.AddMinutes(5)), Is.False);
            Assert.That(DeveloperHub.ReadState().GraceStartedUtc, Is.Null);
        });
    }

    /// <summary>Verifies the 11th distinct non-bot login is refused immediately on the free tier with zero grace.</summary>
    [Test]
    public void FreeTierRefusesEleventhLoginImmediately()
    {
        for (var i = 1; i <= LicensedPlayerLimit.DefaultMaximum; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"free{i}"), Is.True, $"Login {i} must be admitted.");
        }

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "free11"), Is.False);
        Assert.That(DeveloperHub.ReadState().GraceStartedUtc, Is.Null);

        // An already-admitted account reconnecting still takes no extra seat.
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "free1"), Is.True);
    }

    /// <summary>Verifies a valid licence enforces its own MaxPlayers limit immediately with no over-limit grace.</summary>
    [Test]
    public void LicensedHostRefusesOverMaxPlayersImmediately()
    {
        LicensedPlayerLimit.ConfigureBuildIntegrity(
            () => HNMO.Integrity.IntegrityStatus.Ok,
            (_, _) => new HNMO.Integrity.PlayerLicense(true, 12, "Test Host", DateOnly.MaxValue, "ok", Folders: 1));
        LicensedPlayerLimit.ApplyLicence([1, 2, 3]);

        for (var i = 1; i <= 12; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"paid{i}"), Is.True, $"Licensed login {i} must be admitted.");
        }

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "paid13"), Is.False);
    }

    /// <summary>Verifies unreachability past grace continues to downgrade cleanly via <see cref="DeveloperHub.IsHubUnreachablePastGrace"/>.</summary>
    [Test]
    public void UnreachablePastGraceStillDowngrades()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var t0 = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0), Is.False);
        Assert.That(DeveloperHub.IsHubUnreachablePastGrace(t0.AddDays(DeveloperHub.HubOfflineGraceDays)), Is.True);
    }
}
