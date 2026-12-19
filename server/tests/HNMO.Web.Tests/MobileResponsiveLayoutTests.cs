// <copyright file="MobileResponsiveLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;

/// <summary>
/// Regression guards for mobile/tablet Portal HEAD support and AdminPanel responsive fixes.
/// </summary>
[TestFixture]
public sealed class MobileResponsiveLayoutTests
{
    [Test]
    public void PortalSupportsHeadOnWebsiteSettings()
    {
        var portal = File.ReadAllText(FindRepositoryFile("client/web/bridge/Portal.cs"));
        Assert.That(portal, Does.Contain("MapMethods(\"/website/settings\", new[] { \"GET\", \"HEAD\" }"));
    }

    [Test]
    public void AdminServersTableIsHorizontallyScrollableAndActionsWrap()
    {
        var servers = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/Servers.razor"));
        Assert.That(servers, Does.Contain("<div class=\"table-responsive\">\n  <table class=\"table table-striped table-hover\">").Or.Contain("<div class=\"table-responsive\">\r\n  <table class=\"table table-striped table-hover\">"));
        Assert.That(servers, Does.Contain("d-flex flex-wrap gap-1"));
        Assert.That(servers, Does.Contain("d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2"));
    }

    [Test]
    public void AdminIndexTimezoneWrapsCleanlyAndGiftTableIsResponsive()
    {
        var index = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Pages/Index.razor"));
        Assert.That(index, Does.Contain("d-flex flex-wrap align-items-center gap-2"));
        Assert.That(index, Does.Contain("max-width:min(20rem, 100%);"));
        Assert.That(index, Does.Contain("<div class=\"table-responsive\">"));
    }

    [Test]
    public void SidebarBrandWrapsInsideSidebarWidth()
    {
        var navCss = File.ReadAllText(FindRepositoryFile("server/src/Web/Shared/wwwroot/css/navigation.css"));
        Assert.That(navCss, Does.Contain(".sidebar .hn-brand"));
        Assert.That(navCss, Does.Contain("white-space: normal;"));
        Assert.That(navCss, Does.Contain("flex-shrink: 0;"));
        Assert.That(navCss, Does.Contain(".hn-brand__text"));
        Assert.That(navCss, Does.Contain("overflow-wrap: anywhere;"));
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }
}
