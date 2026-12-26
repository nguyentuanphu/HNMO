// <copyright file="SeasonsPageWorldDataMoveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Tests for Seasons page data-move completion banner, Season 6.3 primary badge text, and <see cref="HostClock"/> date/time spacing.
/// </summary>
[TestFixture]
public sealed class SeasonsPageWorldDataMoveTests
{
    [TestCase("en")]
    [TestCase("vi")]
    public void HostClock_RendersSpaceBetweenDateAndTime(string culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            using var ctx = new BunitContext();
            ctx.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
            var cut = ctx.Render<HostClock>();
            var timeEl = cut.Find("#host-clock time");
            var spans = timeEl.QuerySelectorAll("span");
            Assert.That(spans, Has.Count.EqualTo(2));
            Assert.That(spans[0].ClassName, Does.Contain("me-1"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Test]
    public void SeasonsPrimaryBadge_IsTrueAcrossEnAndVi()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.That(Resources.SeasonsPrimaryBadge, Is.EqualTo("Primary"));
            Assert.That(Resources.SeasonsPrimaryBadge, Does.Not.Contain("always on"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            Assert.That(Resources.SeasonsPrimaryBadge, Is.EqualTo("Chính"));
            Assert.That(Resources.SeasonsPrimaryBadge, Does.Not.Contain("luôn bật"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Test]
    public void WorldDataMoveStatus_Read_HandlesDoneAndNewServer()
    {
        using var newServerDoc = JsonDocument.Parse("{}");
        Assert.That(WorldDataMoveStatus.Read(newServerDoc.RootElement), Is.Null);

        using var doneDoc = JsonDocument.Parse("""{"worldDataMove":{"state":"done"}}""");
        var status = WorldDataMoveStatus.Read(doneDoc.RootElement);
        Assert.That(status, Is.Not.Null);
        Assert.That(status!.IsDone, Is.True);
        Assert.That(status.IsRunning, Is.False);
        Assert.That(status.TextEn, Is.EqualTo("The Season 6.3 data now has its own database. Nothing was lost; the old copy is kept."));
        Assert.That(status.TextVi, Is.EqualTo("Dữ liệu Season 6.3 đã có cơ sở dữ liệu riêng. Không mất gì; bản cũ vẫn được giữ."));
    }

    [Test]
    public void SeasonsPage_MoveDoneBanner_RemembersCloseInLocalStorage()
    {
        using (var ctx = CreateSeasonsContext(dismissedValue: null))
        {
            ctx.JSInterop.SetupVoid("localStorage.setItem", "hnmo.seasons.s6DataMoveDoneDismissed", "1").SetVoidResult();
            var cut = RenderDoneSeasonsPage(ctx);
            Assert.That(cut.FindAll("#seasons-data-move-done"), Has.Count.EqualTo(1));

            cut.Find("#seasons-data-move-done-close").Click();
            Assert.That(cut.FindAll("#seasons-data-move-done"), Is.Empty);
            ctx.JSInterop.VerifyInvoke("localStorage.setItem");
        }

        using (var ctx2 = CreateSeasonsContext(dismissedValue: "1"))
        {
            var cut2 = RenderDoneSeasonsPage(ctx2);
            cut2.WaitForAssertion(() => Assert.That(cut2.FindAll("#seasons-data-move-done"), Is.Empty));
        }
    }

    private static BunitContext CreateSeasonsContext(string? dismissedValue)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Setup<string?>("localStorage.getItem", "hnmo.seasons.s6DataMoveDoneDismissed")
            .SetResult(dismissedValue);
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        ctx.Services.AddSingleton<NavigationHistory>();
        return ctx;
    }

    private static IRenderedComponent<HNMO.Web.AdminPanel.Pages.SeasonsPage> RenderDoneSeasonsPage(BunitContext ctx)
    {
        var cut = ctx.Render<HNMO.Web.AdminPanel.Pages.SeasonsPage>();
        var field = typeof(HNMO.Web.AdminPanel.Pages.SeasonsPage).GetField("_worldDataMove", BindingFlags.Instance | BindingFlags.NonPublic)!;
        using var doc = JsonDocument.Parse("""{"worldDataMove":{"state":"done"}}""");
        var status = WorldDataMoveStatus.Read(doc.RootElement);
        cut.InvokeAsync(() =>
        {
            field.SetValue(cut.Instance, status);
            typeof(HNMO.Web.AdminPanel.Pages.SeasonsPage).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        private readonly HostSettings _settings = new() { DatabasePassword = "pw" };
        public string SettingsFilePath => "save/hnmo-settings.json";
        public HostSettings Load() => this._settings;
        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) => [];
        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsHubAccountLinked() => false;
        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);
        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeRestartService : IServerRestartService
    {
        public bool IsSupported => true;
        public Task RequestRestartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
