// <copyright file="AdminPanelDeadLinkGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Guard tests ensuring every internal <c>href</c> in AdminPanel pages, components,
/// <see cref="AdminNavCatalog"/>, and help texts resolves to an existing <c>@page</c> or <c>[Route]</c>.
/// </summary>
[TestFixture]
public sealed partial class AdminPanelDeadLinkGuardTests
{
    private static readonly string[] AllowedEndpointPrefixes =
    [
        "api/",
        "admin/backup/snapshot",
        "grafana/",
        "logs/",
        "_content/",
        "css/",
        "js/",
        "images/",
        "favicon",
    ];

    /// <summary>All internal hrefs in AdminPanel pages, components, nav catalog, and help resources must match a real route.</summary>
    [Test]
    public void AllAdminInternalLinksResolveToExistingRoutes()
    {
        var adminRoot = FindRepoPath("server/src/Web/AdminPanel");
        var routeRegexes = CollectRouteRegexes(adminRoot);
        Assert.That(routeRegexes, Is.Not.Empty, "Expected AdminPanel @page / [Route] definitions.");

        var deadLinks = new List<string>();

        foreach (var subdir in new[] { "Pages", "Components", "Services" })
        {
            var dir = Path.Combine(adminRoot, subdir);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                var rel = Path.GetRelativePath(adminRoot, file).Replace('\\', '/');
                foreach (Match match in HrefAttributeRegex().Matches(text))
                {
                    var href = match.Groups[1].Value;
                    if (ShouldSkipHref(href))
                    {
                        continue;
                    }

                    if (!IsKnownRoute(href, routeRegexes))
                    {
                        deadLinks.Add($"{rel} -> href=\"{href}\"");
                    }
                }
            }
        }

        foreach (var entry in AdminNavCatalog.Entries)
        {
            if (!IsKnownRoute(entry.Route, routeRegexes))
            {
                deadLinks.Add($"AdminNavCatalog.Entries -> \"{entry.Route}\"");
            }
        }

        var propsDir = Path.Combine(adminRoot, "Properties");
        if (Directory.Exists(propsDir))
        {
            foreach (var resx in Directory.EnumerateFiles(propsDir, "*.resx", SearchOption.TopDirectoryOnly))
            {
                var text = File.ReadAllText(resx);
                var rel = Path.GetRelativePath(adminRoot, resx).Replace('\\', '/');
                foreach (Match match in HrefAttributeRegex().Matches(text))
                {
                    var href = match.Groups[1].Value;
                    if (ShouldSkipHref(href))
                    {
                        continue;
                    }

                    if (!IsKnownRoute(href, routeRegexes))
                    {
                        deadLinks.Add($"{rel} -> href=\"{href}\"");
                    }
                }
            }
        }

        Assert.That(deadLinks, Is.Empty, "Dead internal links found in AdminPanel:\n" + string.Join('\n', deadLinks));
    }

    /// <summary>Negative control: a dead internal route is rejected while parameterized and case-insensitive routes match.</summary>
    [Test]
    public void RouteMatcherRejectsDeadLinkAndMatchesParameterizedRoutesCaseInsensitively()
    {
        var adminRoot = FindRepoPath("server/src/Web/AdminPanel");
        var routeRegexes = CollectRouteRegexes(adminRoot);

        Assert.Multiple(() =>
        {
            Assert.That(IsKnownRoute("/HOST-SETTINGS", routeRegexes), Is.True);
            Assert.That(IsKnownRoute("/classic-quirks#c97-muhelper", routeRegexes), Is.True);
            Assert.That(IsKnownRoute("/edit-config/GameConfiguration/00000000-0000-0000-0000-000000000001", routeRegexes), Is.True);
            Assert.That(IsKnownRoute("/does-not-exist-404", routeRegexes), Is.False);
        });
    }

    private static List<Regex> CollectRouteRegexes(string adminRoot)
    {
        var routes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(adminRoot, "*.*", SearchOption.AllDirectories))
        {
            if (!file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (Match m in PageDirectiveRegex().Matches(text))
            {
                routes.Add(m.Groups[1].Value);
            }

            foreach (Match m in RouteAttributeRegex().Matches(text))
            {
                routes.Add(m.Groups[1].Value);
            }
        }

        var result = new List<Regex>(routes.Count);
        foreach (var route in routes)
        {
            var trimmed = route.Trim().TrimStart('/');
            if (trimmed.Length == 0)
            {
                result.Add(new Regex("^$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                continue;
            }

            var parts = trimmed.Split('/');
            var patternParts = new string[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                patternParts[i] = part.StartsWith('{') && part.EndsWith('}')
                    ? "[^/]+"
                    : Regex.Escape(part);
            }

            result.Add(new Regex("^" + string.Join('/', patternParts) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        return result;
    }

    private static bool ShouldSkipHref(string href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return true;
        }

        var trimmed = href.Trim();
        if (trimmed is "." or "#")
        {
            return true;
        }

        return trimmed.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("tel:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith('#')
            || trimmed.StartsWith('@')
            || trimmed.StartsWith('$')
            || trimmed.StartsWith('{');
    }

    private static bool IsKnownRoute(string href, IReadOnlyList<Regex> routeRegexes)
    {
        var withoutQueryOrHash = href.Split(['?', '#'], 2)[0].Trim().TrimStart('/');
        if (withoutQueryOrHash.Contains('@', StringComparison.Ordinal)
            || withoutQueryOrHash.Contains('{', StringComparison.Ordinal))
        {
            // Razor interpolated segment like logs/@entry.Name: check prefix or strip dynamic tail.
            var prefix = withoutQueryOrHash.Split(['@', '{'], 2)[0];
            foreach (var allowed in AllowedEndpointPrefixes)
            {
                if (prefix.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        foreach (var allowed in AllowedEndpointPrefixes)
        {
            if (withoutQueryOrHash.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(withoutQueryOrHash, allowed.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        for (var i = 0; i < routeRegexes.Count; i++)
        {
            if (routeRegexes[i].IsMatch(withoutQueryOrHash))
            {
                return true;
            }
        }

        return false;
    }

    private static string FindRepoPath(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException($"Could not locate '{relativePath}' from '{AppContext.BaseDirectory}'.");
    }

    [GeneratedRegex(@"href\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HrefAttributeRegex();

    [GeneratedRegex(@"^\s*@page\s+""([^""]+)""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PageDirectiveRegex();

    [GeneratedRegex(@"\[Route\(""([^""]+)""\)\]", RegexOptions.CultureInvariant)]
    private static partial Regex RouteAttributeRegex();
}
