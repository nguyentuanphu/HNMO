// <copyright file="SmartDiagnosticsUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
            Assert.That(closedCut.Find("#open-custom-modules-studio-btn").GetAttribute("href"), Is.EqualTo("https://hnmo.au/studio/customs"));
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
    public async Task HBX_AL_01_SmartDiagnostics_FailsDatabaseCheckWhenDatabaseDoesNotAnswer()
    {
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton<HNMO.Persistence.IPersistenceContextProvider>(new UnreachableDatabaseContextProvider());

        var cut = ctx.Render<SmartDiagnostics>();
        await cut.Find("#quick-diagnose-btn").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var payload = cut.Find("#redacted-payload-preview").TextContent;
        Assert.That(payload, Does.Contain("\"databaseAnswers\": \"fail\""));
        Assert.That(cut.Find("#health-score-value").TextContent, Does.Contain("0 / 100"));
    }

    private sealed class UnreachableDatabaseContextProvider : HNMO.Persistence.IMigratableDatabaseContextProvider
    {
        public HNMO.Persistence.IRepositoryProvider RepositoryProvider => throw new NotSupportedException();
        public HNMO.Persistence.IContext CreateNewContext() => throw new InvalidOperationException("Should not assume healthy from CreateNewContext.");
        public HNMO.Persistence.IContext CreateNewContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => throw new NotSupportedException();
        public HNMO.Persistence.IConfigurationContext CreateNewConfigurationContext() => throw new NotSupportedException();
        public HNMO.Persistence.IContext CreateNewTradeContext() => throw new NotSupportedException();
        public HNMO.Persistence.IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => throw new NotSupportedException();
        public HNMO.Persistence.IFriendServerContext CreateNewFriendServerContext() => throw new NotSupportedException();
        public HNMO.Persistence.IGuildServerContext CreateNewGuildContext() => throw new NotSupportedException();
        public HNMO.Persistence.IContext CreateNewTypedContext(Type editType, bool useCache, HNMO.DataModel.Configuration.GameConfiguration? gameConfiguration = null) => throw new NotSupportedException();
        public Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task ApplyAllPendingUpdatesAsync() => Task.CompletedTask;
        public Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IDisposable> ReCreateDatabaseAsync(bool dropExistingDatabase = true) => throw new NotSupportedException();
        public void ResetCache() { }
    }
}
