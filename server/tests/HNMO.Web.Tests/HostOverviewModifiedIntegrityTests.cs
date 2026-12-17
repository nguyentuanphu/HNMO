// <copyright file="HostOverviewModifiedIntegrityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Failing-first test ensuring HostOverview warns admins when build integrity reports modified files.
/// </summary>
[TestFixture]
public class HostOverviewModifiedIntegrityTests
{
    [Test]
    public void HostOverviewService_Problems_IncludesAdminWarningWhenBuildIntegrityIsModified()
    {
        var previousIntegrity = DeveloperHub.Integrity;
        try
        {
            DeveloperHub.Integrity = "modified";
            var overview = new HostOverview(
                DatabaseUp: true,
                ConnectServerUp: true,
                Seasons: [],
                PlayersOnline: 0,
                Uptime: TimeSpan.FromMinutes(1),
                Addresses: new HostAddresses("http://127.0.0.1:8080", string.Empty, "http://127.0.0.1:8095", string.Empty, string.Empty, true, string.Empty, 300, string.Empty),
                Licence: new LicenseStatusInfo(10, "Free plan (up to 10 players).", "mach-1", string.Empty, false, false, null, null, [], 1),
                FolderSeat: FolderSeatStatus.Off,
                Version: "1.0.8",
                LastBackup: null,
                Problems: []);

            var problems = HostOverviewService.Problems(overview, []);

            Assert.That(problems, Is.Not.Empty);
            Assert.That(
                problems.Any(p =>
                    p.TextEn.Contains("10 players", StringComparison.OrdinalIgnoreCase)
                    || p.TextEn.Contains("modified", StringComparison.OrdinalIgnoreCase)),
                Is.True,
                $"Expected build integrity problem warning, got: {string.Join(" | ", problems.Select(p => p.TextEn))}");
        }
        finally
        {
            DeveloperHub.Integrity = previousIntegrity;
        }
    }
}
