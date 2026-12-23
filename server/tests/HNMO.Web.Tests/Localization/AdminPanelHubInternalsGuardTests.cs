// <copyright file="AdminPanelHubInternalsGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// Guardrail ensuring host-facing AdminPanel UI files never expose internal Hub feature-gating flags,
/// kill-switch names, or raw feature catalog identifiers.
/// </summary>
[TestFixture]
public sealed partial class AdminPanelHubInternalsGuardTests
{
    private static readonly string[] UiFolders =
    [
        "server/src/Web/AdminPanel/Pages",
        "server/src/Web/AdminPanel/Components",
        "server/src/Web/AdminPanel/Properties",
    ];

    private static readonly string[] ForbiddenTokens =
    [
        "enforceFeatureGates",
        "globalDisable",
        "Feature Switches & Host Policy",
        "Local Pause Only",
        "Hub kill-switch",
        "Hub feature gates",
        "View hub policy on Server plan",
        "server-plan-feature-switches",
        "server-plan-override-pause",
    ];

    private static readonly string[] ForbiddenRenderedFeatureIds =
    [
        "whitelabel-classic:auto-tunnel",
        "directory:listing",
    ];

    /// <summary>No host-facing AdminPanel page, component, or resource file exposes Hub internals.</summary>
    [Test]
    public void AdminPanelUiFilesExposeNoHubInternals()
    {
        var hits = new List<string>();
        var scanned = 0;

        foreach (var folder in UiFolders)
        {
            var root = FindRepositoryDirectory(folder);
            foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".razor", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".resx", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;
                var text = File.ReadAllText(file);
                hits.AddRange(FindViolations(Relative(file), ext, text));
            }
        }

        Assert.That(scanned, Is.GreaterThan(100), "AdminPanel UI files were not found.");
        Assert.That(hits, Is.Empty, "Hub internal flags or raw feature IDs leaked into host-facing AdminPanel UI:\n" + string.Join('\n', hits));
    }

    /// <summary>Negative control: scanner catches every forbidden token and raw feature ID inside localized UI text.</summary>
    [Test]
    public void GuardCatchesForbiddenHubInternalsAndFeatureIds()
    {
        const string razorSample = """
            <div>
              <h2>Feature Switches & Host Policy</h2>
              <span>enforceFeatureGates = false</span>
              <span>globalDisable</span>
              <summary>Local Pause Only</summary>
              <p>@L("Disabled (whitelabel-classic:auto-tunnel)", "Tắt")</p>
            </div>
            """;
        var hits = FindViolations("Pages/Sample.razor", ".razor", razorSample);
        Assert.That(hits.Any(h => h.Contains("enforceFeatureGates", StringComparison.Ordinal)), Is.True);
        Assert.That(hits.Any(h => h.Contains("globalDisable", StringComparison.Ordinal)), Is.True);
        Assert.That(hits.Any(h => h.Contains("Feature Switches & Host Policy", StringComparison.Ordinal)), Is.True);
        Assert.That(hits.Any(h => h.Contains("Local Pause Only", StringComparison.Ordinal)), Is.True);
        Assert.That(hits.Any(h => h.Contains("whitelabel-classic:auto-tunnel", StringComparison.Ordinal)), Is.True);
        Assert.That(FindViolations("Pages/HostProfile.razor.cs", ".cs", "bool Ok => gate.IsFeatureAllowed(\"directory:listing\");"), Is.Empty);
        Assert.That(FindViolations("Pages/HostProfile.razor.cs", ".cs", "var msg = L(\"Off (directory:listing)\", \"Tắt\");"), Is.Not.Empty);
    }

    private static List<string> FindViolations(string relativePath, string ext, string content)
    {
        var hits = new List<string>();
        foreach (var token in ForbiddenTokens)
        {
            if (content.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                hits.Add($"{relativePath}: contains forbidden token '{token}'");
            }
        }

        if (ext.Equals(".razor", StringComparison.OrdinalIgnoreCase) || ext.Equals(".resx", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var id in ForbiddenRenderedFeatureIds)
            {
                if (content.Contains(id, StringComparison.OrdinalIgnoreCase))
                {
                    hits.Add($"{relativePath}: renders forbidden feature id '{id}'");
                }
            }
        }
        else if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            foreach (Match match in LocalizedCallRegex().Matches(content))
            {
                var call = match.Value;
                foreach (var id in ForbiddenRenderedFeatureIds)
                {
                    if (call.Contains(id, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add($"{relativePath}: localized string renders forbidden feature id '{id}'");
                    }
                }
            }
        }

        return hits;
    }

    [GeneratedRegex(@"\bL\s*\([^;]*?\)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex LocalizedCallRegex();

    private static string Relative(string path) =>
        Path.GetRelativePath(FindRepositoryDirectory("server"), path).Replace('\\', '/');

    private static string FindRepositoryDirectory(string relativePath)
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "server", "src", "HNMO.sln")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(relativePath);
    }
}
