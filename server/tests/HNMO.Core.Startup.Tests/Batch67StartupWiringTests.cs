// <copyright file="Batch67StartupWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Character;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests startup wiring helpers added for Batch #67: restart baseline capture and startup character-slot repair planning.</summary>
[TestFixture]
internal sealed class Batch67StartupWiringTests
{
    /// <summary>CaptureStartupRestartBaseline captures startup-only keys once and hides banner until changed.</summary>
    [Test]
    public void CaptureStartupRestartBaselineTracksStartupChanges()
    {
        var tracker = new HostRestartTracker();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_URLS"] = "http://127.0.0.1:8080",
                ["Database:Host"] = "127.0.0.1",
                ["Database:Port"] = "5432",
                ["TimeZone"] = "UTC",
                ["ActiveSeasons"] = "s6",
            })
            .Build();
        var realm = new RealmProfile("s6");

        RealmHost.CaptureStartupRestartBaseline(tracker, config, realm);

        var same = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["ListenUrls"] = "http://127.0.0.1:8080",
            ["NetworkPorts"] = string.Empty,
            ["GameAddress"] = string.Empty,
            ["GameAddressRefreshInterval"] = string.Empty,
            ["ManagementPort"] = string.Empty,
            ["DatabaseHost"] = "127.0.0.1",
            ["DatabaseName"] = string.Empty,
            ["DatabaseUser"] = string.Empty,
            ["DatabasePort"] = "5432",
            ["DatabaseSharedHostMode"] = string.Empty,
            ["HostTimeZone"] = "UTC",
            ["ActiveSeasons"] = "s6",
            ["HiddenSeasons"] = string.Empty,
            ["LauncherToggle"] = string.Empty,
        };
        var changed = new Dictionary<string, string?>(same, StringComparer.OrdinalIgnoreCase)
        {
            ["DatabaseHost"] = "10.0.0.5",
            ["DatabasePort"] = "5433",
        };

        Assert.Multiple(() =>
        {
            Assert.That(tracker.EvaluateBanner(same).ShowBanner, Is.False);
            var banner = tracker.EvaluateBanner(changed);
            Assert.That(banner.ShowBanner, Is.True);
            Assert.That(banner.ChangedDomains, Is.EqualTo(new[] { "database" }));
        });
    }

    /// <summary>PlanStartupCharacterSlotRepair computes duplicate moves and flags unresolved overflows across accounts.</summary>
    [Test]
    public void PlanStartupCharacterSlotRepairAggregatesMovesAndOverflows()
    {
        var acc1 = Guid.NewGuid();
        var acc2 = Guid.NewGuid();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var accounts = new Dictionary<Guid, IReadOnlyList<CharacterSlotRecord>>
        {
            [acc1] =
            [
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0),
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0.AddMinutes(1)),
            ],
            [acc2] =
            [
                new CharacterSlotRecord(Guid.NewGuid(), 0, t0),
                new CharacterSlotRecord(Guid.NewGuid(), 1, t0.AddMinutes(1)),
                new CharacterSlotRecord(Guid.NewGuid(), 2, t0.AddMinutes(2)),
            ],
        };

        var result = RealmHost.PlanStartupCharacterSlotRepair(accounts, maxSlots: 2, NullLogger.Instance);
        Assert.That(result, Is.EqualTo((AccountsChecked: 2, TotalMoves: 1, TotalUnresolved: 1)));
    }
}
