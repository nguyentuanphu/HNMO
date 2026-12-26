// <copyright file="AdminReducedMotionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Runtime.CompilerServices;

/// <summary>Verifies reduced-motion CSS rules for the Admin Panel.</summary>
[TestFixture]
public class AdminReducedMotionTests
{
    [Test]
    public void CommonCss_DisablesMotionUnderPrefersReducedMotion()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var css = File.ReadAllText(Path.Combine(serverRoot, "src", "Web", "Shared", "wwwroot", "css", "common.css"));
        Assert.That(css, Does.Contain("@media (prefers-reduced-motion: reduce)"));
        Assert.That(css, Does.Contain("animation-duration: 0.01ms !important;"));
        Assert.That(css, Does.Contain("transition-duration: 0.01ms !important;"));
        Assert.That(css, Does.Contain("scroll-behavior: auto !important;"));
        Assert.That(css, Does.Contain("hn-reduced-pulse 2.5s ease-in-out infinite !important;"));
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
