// <copyright file="StaticAssetCacheTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System.IO;
using HNMO.Web.AdminPanel;
using NUnit.Framework;

/// <summary>Tests for <see cref="WebApplicationExtensions.IsImmutableStaticAssetRequest"/>.</summary>
[TestFixture]
public sealed class StaticAssetCacheTests
{
    [Test]
    public void OrdinaryExistingWwwrootFilesWithoutQueryVersion_AreNotMarkedImmutable()
    {
        var sharedRoot = FindSharedWwwroot();
        Assert.That(File.Exists(Path.Combine(sharedRoot, "css", "theme.css")), Is.True);
        Assert.That(File.Exists(Path.Combine(sharedRoot, "css", "dark-contrast.css")), Is.True);
        Assert.That(File.Exists(Path.Combine(sharedRoot, "css", "navigation.css")), Is.True);

        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/theme.css", false), Is.False);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/dark-contrast.css", false), Is.False);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/navigation.css", false), Is.False);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/js/cash-shop-catalog.js", false), Is.False);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/theme.abcdefgh.css", false), Is.False);
    }

    [Test]
    public void VersionQueryAndRealBuildFingerprintWithDigit_AreMarkedImmutable()
    {
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/theme.css", true), Is.True);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/_framework/dotnet.a1b2c3d4.js", false), Is.True);
        Assert.That(WebApplicationExtensions.IsImmutableStaticAssetRequest("/css/app.9f8e7d6c.css", false), Is.True);
    }

    private static string FindSharedWwwroot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "Web", "Shared", "wwwroot");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate server/src/Web/Shared/wwwroot.");
    }
}
