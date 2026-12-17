// <copyright file="HostScopedCssTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Verifies that host applications (<c>HNMO.Startup</c>, <c>HNMO.GameServer.Host</c>) serve
/// <c>{Host}.styles.css</c> along with <c>Sdk.Razor</c> scoped <c>.bundle.scp.css</c> assets
/// and valid relative preload headers both at <c>/</c> and behind reverse-proxy path bases.
/// </summary>
[TestFixture]
public sealed class HostScopedCssTests
{
    /// <summary>
    /// Host manifests include their own <c>{Host}.styles.css</c>, expose all referenced RCL
    /// <c>.bundle.scp.css</c> endpoints, omit nonexistent <c>_content/HNMO.Web.*.styles.css</c>
    /// endpoints, and emit valid preload headers for both root and subpath hosting.
    /// </summary>
    /// <param name="hostAssembly">The host assembly name.</param>
    /// <param name="pathBase">The path base of the host.</param>
    /// <param name="expectedBundles">Expected RCL bundle routes.</param>
    [TestCase("HNMO.Startup", "/", new[] { "HNMO.Web.AdminPanel", "HNMO.Web.ItemEditor", "HNMO.Web.Map", "HNMO.Web.Shared" })]
    [TestCase("HNMO.Startup", "/admin/", new[] { "HNMO.Web.AdminPanel", "HNMO.Web.ItemEditor", "HNMO.Web.Map", "HNMO.Web.Shared" })]
    [TestCase("HNMO.GameServer.Host", "/", new[] { "HNMO.Web.ItemEditor", "HNMO.Web.Map", "HNMO.Web.Shared" })]
    [TestCase("HNMO.GameServer.Host", "/gameServer/0/", new[] { "HNMO.Web.ItemEditor", "HNMO.Web.Map", "HNMO.Web.Shared" })]
    public void HostStylesheetsAndRclBundlesResolveWithinPathBase(string hostAssembly, string pathBase, string[] expectedBundles)
    {
        var manifestPath = Path.Combine(TestContext.CurrentContext.TestDirectory, $"{hostAssembly}.staticwebassets.endpoints.json");
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var endpoints = manifest.RootElement.GetProperty("Endpoints").EnumerateArray().ToArray();
        var routes = endpoints
            .Select(endpoint => endpoint.GetProperty("Route").GetString())
            .Where(route => route is not null)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var bundleProject in expectedBundles)
        {
            Assert.That(routes, Does.Contain($"_content/{bundleProject}/{bundleProject}.bundle.scp.css"));
            Assert.That(routes, Does.Not.Contain($"_content/{bundleProject}/{bundleProject}.styles.css"));
        }

        var hostBundles = endpoints
            .Where(endpoint => endpoint.GetProperty("Route").GetString() is { } route
                && route.StartsWith(hostAssembly, StringComparison.Ordinal)
                && route.EndsWith(".styles.css", StringComparison.Ordinal))
            .ToArray();
        Assert.That(hostBundles, Is.Not.Empty);

        var checkedPreloads = 0;
        foreach (var bundle in hostBundles)
        {
            var bundleUrl = new Uri($"https://example.test{pathBase}{bundle.GetProperty("Route").GetString()}");
            foreach (var header in bundle.GetProperty("ResponseHeaders").EnumerateArray().Where(header => header.GetProperty("Name").GetString() == "Link"))
            {
                foreach (Match match in Regex.Matches(header.GetProperty("Value").GetString()!, "<([^>]+)>"))
                {
                    var resolved = new Uri(bundleUrl, match.Groups[1].Value);
                    Assert.That(resolved.AbsolutePath, Does.StartWith(pathBase), "The preload must stay within PathBase.");
                    Assert.That(routes, Does.Contain(resolved.AbsolutePath[pathBase.Length..]), $"Broken preload: {resolved.AbsolutePath}");
                    checkedPreloads++;
                }
            }
        }

        Assert.That(checkedPreloads, Is.Positive);
    }
}
