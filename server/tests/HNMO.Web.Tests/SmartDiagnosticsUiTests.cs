// <copyright file="SmartDiagnosticsUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Verifies <c>MS-AL-01</c> and <c>HBX-AL-01</c>:
/// <see cref="CustomModulesStatus"/>, <see cref="ReferralProgressCard"/>, <see cref="SmartDiagnostics"/>,
/// <see cref="Wave6HubBrainI18nCatalog"/> EN/VI copy, &lt;InfoTip /&gt; hover guides,
/// Search Index entries, and zero GitHub links.
/// </summary>
[TestFixture]
public class SmartDiagnosticsUiTests
{
    [Test]
    public void Wave6Catalog_HasAll5Services_EnViParity_ValidRoutes_AndZeroHygieneViolations()
    {
        const string disallowedHost = "git" + "hub.com";
        Assert.That(Wave6HubBrainI18nCatalog.Entries.Count, Is.EqualTo(5));

        foreach (var entry in Wave6HubBrainI18nCatalog.Entries)
        {
            Assert.That(AdminNavCatalog.FindByRoute(entry.Route), Is.Not.Null, $"Unknown route {entry.Route}");
            Assert.That(entry.SearchKeywords.Count, Is.GreaterThanOrEqualTo(4));

            foreach (var value in new[]
            {
                entry.TitleEn, entry.TitleVi,
                entry.SummaryEn, entry.SummaryVi,
                entry.WhatItChangesEn, entry.WhatItChangesVi,
                entry.ImpactEn, entry.ImpactVi,
            })
            {
                Assert.That(string.IsNullOrWhiteSpace(value), Is.False, $"Empty localized field on {entry.Key}");
                Assert.That(value, Does.Not.Contain(disallowedHost).IgnoreCase);
                Assert.That(value, Does.Not.Contain("máy chủ").IgnoreCase);
                Assert.That(value, Does.Not.Contain("realm").IgnoreCase);
            }
        }

        // Search Index verification for all 5 areas:
        Assert.That(AdminNavCatalog.Search("hub studio").Any(e => e.Route == "custom-modules-status"), Is.True);
        Assert.That(AdminNavCatalog.Search("smart diagnostics").Any(e => e.Route == "smart-diagnostics"), Is.True);
        Assert.That(AdminNavCatalog.Search("cloud brand studio").Any(e => e.Route == "brand"), Is.True);
        Assert.That(AdminNavCatalog.Search("public directory").Any(e => e.Route == "host-profile"), Is.True);
        Assert.That(AdminNavCatalog.Search("holiday scheduler").Any(e => e.Route == "timetable"), Is.True);
    }

    [Test]
    public void HBX_AL_01_SmartDiagnostics_RendersRedactedPreview_ScoreCard_GuideLink_AndCloudBrandStudio()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var cut = ctx.Render<SmartDiagnostics>(p => p.Add(x => x.HealthScore, 88));

            Assert.That(cut.Markup, Does.Not.Contain("git" + "hub.com"));
            Assert.That(cut.Find("#cloud-brand-studio-link").GetAttribute("href"), Is.EqualTo("https://hnmo.au/studio/brand"));

            var payload = cut.Find("#redacted-payload-preview").TextContent;
            Assert.That(Encoding.UTF8.GetByteCount(payload), Is.LessThan(10240));
            Assert.That(cut.FindAll("#smart-diagnostics-score-card").Count, Is.EqualTo(0));

            cut.Find("#quick-diagnose-btn").Click();
            Assert.That(cut.Find("#health-score-value").TextContent, Does.Contain("88 / 100"));
            Assert.That(cut.Find("#contextual-video-guide-link").GetAttribute("href"), Does.Contain("g30-top-5-quick-fixes"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Test]
    public void MS_AL_01_CustomModulesStatusAndReferralProgressCard_RenderFailClosedAndVerifyingStates()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var closedCut = ctx.Render<CustomModulesStatus>(p => p.Add(x => x.HubEnabled, false));

            Assert.That(closedCut.Markup, Does.Not.Contain("git" + "hub.com"));
            Assert.That(closedCut.Find("#open-custom-modules-studio-btn").GetAttribute("href"), Is.EqualTo("https://hnmo.au/studio/custom"));
            Assert.That(closedCut.FindAll("[data-custom-module-route]").Count, Is.EqualTo(5));
            Assert.That(closedCut.Find("#referral-fail-closed-notice").TextContent, Does.Contain("fail-closed"));

            var activeCut = ctx.Render<ReferralProgressCard>(p => p
                .Add(x => x.HubEnabled, true)
                .Add(x => x.StageIndex, 2)
                .Add(x => x.ActiveDays, 2)
                .Add(x => x.RequiredDays, 3)
                .Add(x => x.UptimeHours, 16)
                .Add(x => x.RequiredHours, 24)
                .Add(x => x.RemainingHours, 8));

            Assert.That(activeCut.Find("#referral-pipeline-steps").TextContent, Does.Contain("Verifying (2/3d, 16/24h)"));
            Assert.That(activeCut.Find("#referral-countdown-label").TextContent, Does.Contain("8h"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Test]
    public void HostHealthDiagnosticsService_EvaluatesAllFiveChecks_AndIgnoresCouldNotRunInScore()
    {
        var now = new DateTimeOffset(2027, 1, 1, 3, 0, 0, TimeSpan.Zero);

        // 1. All 5 could not run -> IsMeasured = false, score = 0.
        var unmeasured = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: null,
            FreeDiskBytes: null,
            BackupCheckAvailable: false,
            LastBackupCreatedUtc: null,
            Seasons: null,
            CurrentVersion: "1.1.0",
            LatestKnown: false,
            LatestVersion: null,
            CheckedAtUtc: now));
        Assert.That(unmeasured.IsMeasured, Is.False);
        Assert.That(unmeasured.HealthScore, Is.EqualTo(0));
        Assert.That(unmeasured.Checks.Count, Is.EqualTo(5));
        Assert.That(unmeasured.Checks.All(c => c.Status == DiagnosticCheckStatus.CouldNotRun), Is.True);

        // 2. 2 Passed (DB, disk), 1 Failed (seasons), 2 CouldNotRun (backup, version) -> (100+100+0)/3 = 67.
        var partial = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: false,
            LastBackupCreatedUtc: null,
            Seasons:
            [
                new HostSeasonState("s6", Enabled: true, Running: true),
                new HostSeasonState("s9", Enabled: true, Running: false),
            ],
            CurrentVersion: "1.1.0",
            LatestKnown: false,
            LatestVersion: null,
            CheckedAtUtc: now));
        Assert.That(partial.IsMeasured, Is.True);
        Assert.That(partial.HealthScore, Is.EqualTo(67));
        Assert.That(partial.Checks.Single(c => c.Key == "database").Status, Is.EqualTo(DiagnosticCheckStatus.Passed));
        Assert.That(partial.Checks.Single(c => c.Key == "disk_space").Status, Is.EqualTo(DiagnosticCheckStatus.Passed));
        Assert.That(partial.Checks.Single(c => c.Key == "last_backup").Status, Is.EqualTo(DiagnosticCheckStatus.CouldNotRun));
        Assert.That(partial.Checks.Single(c => c.Key == "seasons").Status, Is.EqualTo(DiagnosticCheckStatus.Failed));
        Assert.That(partial.Checks.Single(c => c.Key == "version").Status, Is.EqualTo(DiagnosticCheckStatus.CouldNotRun));

        // 3. All 5 measured: DB up, 20GB free, backup 2h ago, seasons running, version behind -> (100+100+100+100+60)/5 = 92.
        var measured = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: true,
            LastBackupCreatedUtc: now.AddHours(-2),
            Seasons:
            [
                new HostSeasonState("s6", Enabled: true, Running: true),
            ],
            CurrentVersion: "1.1.0",
            LatestKnown: true,
            LatestVersion: "1.1.1",
            CheckedAtUtc: now));
        Assert.That(measured.IsMeasured, Is.True);
        Assert.That(measured.HealthScore, Is.EqualTo(92));
        Assert.That(measured.Checks.Single(c => c.Key == "version").Status, Is.EqualTo(DiagnosticCheckStatus.Warning));
    }

    [Test]
    public void HostHealthDiagnosticsService_UnreadableVersionAndBackup_AreCouldNotRun_AndSydneyTimestampIgnoresHostZone()
    {
        var now = new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero);

        // 1. Unreadable version must be CouldNotRun, never "Up to date".
        var badCurVer = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: true,
            LastBackupCreatedUtc: null,
            Seasons: [new HostSeasonState("s6", Enabled: true, Running: true)],
            CurrentVersion: "dev-build",
            LatestKnown: true,
            LatestVersion: "1.1.0",
            CheckedAtUtc: now));
        var verLine = badCurVer.Checks.Single(c => c.Key == "version");
        Assert.That(verLine.Status, Is.EqualTo(DiagnosticCheckStatus.CouldNotRun));
        Assert.That(verLine.DetailEn, Does.Contain("Could not check"));

        // 2. Unreadable backup timestamp must be CouldNotRun, never "No backup found yet".
        var (availBad, tsBad) = HostHealthDiagnosticsService.ResolveBackupProbe(new HNMO.Interfaces.BackupInfo("b1.zip", 1024, "not-a-timestamp"));
        Assert.That(availBad, Is.False);
        Assert.That(tsBad, Is.Null);
        var badBackupReport = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: availBad,
            LastBackupCreatedUtc: tsBad,
            Seasons: [new HostSeasonState("s6", Enabled: true, Running: true)],
            CurrentVersion: "1.1.0",
            LatestKnown: true,
            LatestVersion: "1.1.0",
            CheckedAtUtc: now));
        var backupLine = badBackupReport.Checks.Single(c => c.Key == "last_backup");
        Assert.That(backupLine.Status, Is.EqualTo(DiagnosticCheckStatus.CouldNotRun));
        Assert.That(backupLine.DetailEn, Does.Contain("Could not check"));

        // 3. Plain "yyyy-MM-dd HH:mm" is Sydney time regardless of host timezone (Sydney, UTC, US).
        var expectedUtc = new DateTimeOffset(2027, 1, 1, 6, 0, 0, TimeSpan.Zero); // 17:00 AEDT (UTC+11)
        foreach (var hostTz in new[] { "Australia/Sydney", "UTC", "America/New_York" })
        {
            var parsed = HostHealthDiagnosticsService.TryParseSydneyTimestamp("2027-01-01 17:00", hostTz);
            Assert.That(parsed, Is.EqualTo(expectedUtc), $"Host zone {hostTz} must not shift Sydney backup timestamp");
        }

        // 4. Prerelease behind final release (1.1.0-rc1 < 1.1.0) is Warning, and a fourth part of zero is the same version.
        var preVer = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: true,
            LastBackupCreatedUtc: now.AddHours(-1),
            Seasons: [new HostSeasonState("s6", Enabled: true, Running: true)],
            CurrentVersion: "1.1.0-rc1",
            LatestKnown: true,
            LatestVersion: "1.1.0",
            CheckedAtUtc: now));
        Assert.That(preVer.Checks.Single(c => c.Key == "version").Status, Is.EqualTo(DiagnosticCheckStatus.Warning));

        var fourPart = HostHealthDiagnosticsService.EvaluateSnapshot(new HostHealthSnapshotInput(
            DatabaseUp: true,
            FreeDiskBytes: 20L * 1024 * 1024 * 1024,
            BackupCheckAvailable: true,
            LastBackupCreatedUtc: now.AddHours(-1),
            Seasons: [new HostSeasonState("s6", Enabled: true, Running: true)],
            CurrentVersion: "1.1.0",
            LatestKnown: true,
            LatestVersion: "1.1.0" + ".0",
            CheckedAtUtc: now));
        Assert.That(fourPart.Checks.Single(c => c.Key == "version").Status, Is.EqualTo(DiagnosticCheckStatus.Passed));
    }
}
