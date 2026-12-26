// <copyright file="SeasonsPageWorldDataMoveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Bunit;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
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
}
