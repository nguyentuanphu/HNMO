// <copyright file="PublicItemTrailRedirectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Ensures <c>/public-item-trail</c> redirects to the single management section on Community
/// and leaves the admin menu while remaining searchable under Community.
/// </summary>
[TestFixture]
public sealed class PublicItemTrailRedirectTests
{
    [Test]
    public void OldRouteRedirectsToCommunityWebsiteWithNoControls()
    {
        using var context = new BunitContext();
        var cut = context.Render<PublicItemTrail>();
        var nav = context.Services.GetRequiredService<NavigationManager>();

        Assert.That(nav.Uri, Does.EndWith(PublicItemTrail.TargetUrl));
        Assert.That(cut.FindAll("#sit-enabled"), Is.Empty);
        Assert.That(cut.FindAll("#sit-save-btn"), Is.Empty);
    }

    [Test]
    public void MenuRemovesPublicItemTrailAndSearchFindsCommunity()
    {
        Assert.That(AdminNavCatalog.FindByRoute("public-item-trail"), Is.Null);

        var community = AdminNavCatalog.FindByRoute("community");
        Assert.That(community, Is.Not.Null);
        Assert.That(community!.SearchKeywords, Does.Contain("recent highlights").IgnoreCase);
        Assert.That(community.SearchKeywords, Does.Contain("public item trail").IgnoreCase);
        Assert.That(community.SearchKeywords, Does.Contain("tin noi bat").IgnoreCase);
    }
}
