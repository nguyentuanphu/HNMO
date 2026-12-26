// <copyright file="WorkflowStructureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Structural checks for the packaging and desktop client workflows ensuring macOS jobs never block
/// Windows or Linux build, smoke, signing, or release jobs.
/// </summary>
[TestFixture]
public sealed class WorkflowStructureTests
{
    private static readonly string[] ExpectedMacosJobs =
    [
        "postgres-macos",
        "package-macos-folder",
        "sign-macos",
        "pack-macos-folder",
        "macos-package",
        "macos-start",
        "release-macos",
    ];

    private static readonly string[] NonMacosPipelineJobs =
    [
        "postgres",
        "package",
        "package-per-os",
        "client",
        "sign-client",
        "sign",
        "sign-per-os",
        "unsigned",
        "pack-per-os-archives",
        "windows-start",
        "per-os-start",
        "linux-start",
        "linux-container-start",
        "release",
    ];

    /// <summary>
    /// Verifies that no Windows or Linux build, smoke, signing, or release job in <c>hnmo-package.yml</c>
    /// transitively depends on any macOS job, and that macOS has its own signing and release jobs.
    /// </summary>
    [Test]
    public void HnmoPackageWorkflowDecouplesMacosFromWindowsAndLinux()
    {
        var repoRoot = FindRepoRoot();
        var workflowPath = Path.Combine(repoRoot, ".github", "workflows", "hnmo-package.yml");
        Assert.That(File.Exists(workflowPath), Is.True, $"Missing workflow: {workflowPath}");

        var raw = File.ReadAllText(workflowPath);
        var (topPermissions, jobs) = ParseWorkflowJobs(raw);

        Assert.That(topPermissions, Has.Count.EqualTo(1));
        Assert.That(topPermissions["contents"], Is.EqualTo("read"));

        foreach (Match jsonMatch in Regex.Matches(raw, @"fromJSON\('([^']*)'\)"))
        {
            using var doc = JsonDocument.Parse(jsonMatch.Groups[1].Value);
            Assert.That(doc.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Array));
        }

        var macosJobs = new HashSet<string>(ExpectedMacosJobs, StringComparer.Ordinal);
        foreach (var runnerMacJob in FindMacosRunnerJobs(jobs))
        {
            macosJobs.Add(runnerMacJob);
        }

        Assert.Multiple(() =>
        {
            foreach (var expectedMac in ExpectedMacosJobs)
            {
                Assert.That(jobs.ContainsKey(expectedMac), Is.True, $"Missing macOS job '{expectedMac}'.");
            }

            Assert.That(
                FindMacosRunnerJobs(jobs).OrderBy(x => x, StringComparer.Ordinal),
                Is.EqualTo(new[] { "macos-package", "macos-start", "postgres-macos" }));
        });

        var needsGraph = jobs.ToDictionary(kvp => kvp.Key, kvp => (IReadOnlyList<string>)kvp.Value.Needs, StringComparer.Ordinal);
        foreach (var nonMacJob in NonMacosPipelineJobs)
        {
            Assert.That(jobs.ContainsKey(nonMacJob), Is.True, $"Missing non-macOS job '{nonMacJob}'.");
            var closure = ComputeTransitiveNeeds(needsGraph, nonMacJob);
            var overlap = closure.Where(macosJobs.Contains).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.That(overlap, Is.Empty, $"Job '{nonMacJob}' transitively depends on macOS job(s): {string.Join(", ", overlap)}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(jobs["postgres"].Raw, Does.Not.Contain("macos").IgnoreCase);
            Assert.That(jobs["package-per-os"].Raw, Does.Not.Contain("macos").IgnoreCase);
            Assert.That(jobs["per-os-start"].Raw, Does.Not.Contain("macos").IgnoreCase);
            Assert.That(jobs["release"].Raw, Does.Contain("HNMO_SKIP_MACOS: \"1\""));
            Assert.That(jobs["release"].Raw, Does.Not.Match(@"name:\s*HNMO-macos\b"));
            Assert.That(jobs["release"].Raw, Does.Not.Match(@"files=\([^)]*HNMO-macos\.zip"));

            var signMacos = jobs["sign-macos"];
            Assert.That(signMacos.Environment, Is.EqualTo("release-signing"));
            Assert.That(signMacos.Raw, Does.Contain("github.ref == 'refs/heads/main'"));
            Assert.That(signMacos.Raw, Does.Contain("github.event_name == 'push' || github.event_name == 'workflow_dispatch'"));
            Assert.That(signMacos.Raw, Does.Contain("--target macos"));

            var releaseMacos = jobs["release-macos"];
            Assert.That(releaseMacos.Permissions.TryGetValue("contents", out var perm) ? perm : null, Is.EqualTo("write"));
            Assert.That(releaseMacos.Raw, Does.Contain("github.ref == 'refs/heads/main'"));
            Assert.That(releaseMacos.Raw, Does.Contain("github.event_name == 'push' || github.event_name == 'workflow_dispatch'"));
            Assert.That(releaseMacos.Raw, Does.Contain("HNMO_MACOS_ONLY: \"1\""));
            Assert.That(releaseMacos.Raw, Does.Contain("verify-macos-zip.py --zip HNMO-macos.zip --folder per-os/macos/HNMO"));
            Assert.That(releaseMacos.Raw, Does.Contain("publish-latest-macos.sh"));
            Assert.That(releaseMacos.Raw, Does.Contain("per-os/macos/HNMO/manifest.json"));
            Assert.That(releaseMacos.Raw, Does.Contain("steps.hub.outcome == 'success' && steps.hub.outputs.hub_accepted == 'true'"));
            Assert.That(releaseMacos.Raw, Does.Contain("mirror-macos-release.sh"));
            Assert.That(releaseMacos.Raw, Does.Contain("steps.hub.outputs.accepted_manifest_sha256"));

            var hubScript = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "publish-latest-macos.sh"));
            var mirrorScript = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "mirror-macos-release.sh"));
            var publishScript = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "publish-latest.sh"));
            Assert.That(hubScript, Does.Contain("publish-latest.sh"));
            Assert.That(hubScript, Does.Contain("--macos-manifest-sha256"));
            Assert.That(hubScript, Does.Contain("--commit-sha"));
            Assert.That(publishScript, Does.Contain("resp_commit_sha"));
            Assert.That(mirrorScript, Does.Contain("release upload"));
            Assert.That(mirrorScript, Does.Contain("--clobber"));
            Assert.That(mirrorScript, Does.Contain("behind|ahead|diverged"));
            Assert.That(mirrorScript, Does.Contain("accepted_manifest_sha256"));
            Assert.That(mirrorScript, Does.Contain("verify-macos-zip.py"));

            var releaseMacosClosure = ComputeTransitiveNeeds(needsGraph, "release-macos");
            Assert.That(releaseMacosClosure, Does.Contain("sign-macos"));
            Assert.That(releaseMacosClosure, Does.Contain("macos-package"));
            Assert.That(releaseMacosClosure, Does.Contain("macos-start"));
        });
    }

    /// <summary>
    /// Verifies that the Windows build in <c>desktop-client.yml</c> does not depend on the macOS build.
    /// </summary>
    [Test]
    public void DesktopClientWorkflowWindowsJobDoesNotNeedMacos()
    {
        var repoRoot = FindRepoRoot();
        var workflowPath = Path.Combine(repoRoot, ".github", "workflows", "desktop-client.yml");
        Assert.That(File.Exists(workflowPath), Is.True, $"Missing workflow: {workflowPath}");

        var (_, jobs) = ParseWorkflowJobs(File.ReadAllText(workflowPath));
        var macosJobs = FindMacosRunnerJobs(jobs);
        Assert.That(macosJobs, Is.EquivalentTo(new[] { "macos", "mac-intel-trial" }));

        var needsGraph = jobs.ToDictionary(kvp => kvp.Key, kvp => (IReadOnlyList<string>)kvp.Value.Needs, StringComparer.Ordinal);
        var closure = ComputeTransitiveNeeds(needsGraph, "windows-x64");
        Assert.That(closure.Where(macosJobs.Contains), Is.Empty);
    }

    /// <summary>
    /// Negative control: verifies that transitive <c>needs:</c> traversal flags an indirect dependency on a macOS job.
    /// </summary>
    [Test]
    public void TransitiveNeedsTraversalCatchesIndirectMacosDependency_NegativeControl()
    {
        var fakeGraph = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["postgres-macos"] = Array.Empty<string>(),
            ["package"] = ["postgres-macos"],
            ["sign"] = ["package"],
            ["release"] = ["sign"],
        };

        var closure = ComputeTransitiveNeeds(fakeGraph, "release");
        Assert.That(closure, Does.Contain("postgres-macos"));
    }

    private static HashSet<string> ComputeTransitiveNeeds(IReadOnlyDictionary<string, IReadOnlyList<string>> graph, string start)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>(graph[start]);
        while (stack.Count > 0)
        {
            var dep = stack.Pop();
            if (!visited.Add(dep))
            {
                continue;
            }

            Assert.That(graph.ContainsKey(dep), Is.True, $"Job '{start}' depends on unknown job '{dep}'.");
            foreach (var next in graph[dep])
            {
                stack.Push(next);
            }
        }

        return visited;
    }

    private static HashSet<string> FindMacosRunnerJobs(IReadOnlyDictionary<string, JobInfo> jobs)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, info) in jobs)
        {
            if (info.RunsOn.Contains("macos", StringComparison.OrdinalIgnoreCase)
                || (info.RunsOn.Contains("matrix.", StringComparison.OrdinalIgnoreCase)
                    && Regex.IsMatch(info.Raw, @"[""'\[\s:]macos-\d", RegexOptions.IgnoreCase)))
            {
                found.Add(name);
            }
        }

        return found;
    }

    private static (Dictionary<string, string> TopPermissions, Dictionary<string, JobInfo> Jobs) ParseWorkflowJobs(string text)
    {
        var topPermissions = new Dictionary<string, string>(StringComparer.Ordinal);
        var jobs = new Dictionary<string, JobInfo>(StringComparer.Ordinal);
        var section = string.Empty;
        string? currentJob = null;
        var inNeedsList = false;
        var inJobPermissions = false;
        var inTopPermissions = false;
        var jobLines = new List<string>();

        void FinishJob()
        {
            if (currentJob is not null)
            {
                jobs[currentJob].Raw = string.Join('\n', jobLines);
            }

            currentJob = null;
            jobLines.Clear();
        }

        foreach (var rawLine in text.Split(["\r\n", "\n"], StringSplitOptions.None))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                if (currentJob is not null)
                {
                    jobLines.Add(rawLine);
                }

                continue;
            }

            var indent = rawLine.Length - rawLine.TrimStart(' ').Length;
            if (indent == 0)
            {
                FinishJob();
                inNeedsList = false;
                inJobPermissions = false;
                inTopPermissions = false;
                var colon = trimmed.IndexOf(':');
                section = colon >= 0 ? trimmed[..colon].Trim() : trimmed;
                if (section == "permissions")
                {
                    inTopPermissions = true;
                }

                continue;
            }

            if (section == "permissions" && inTopPermissions && indent == 2)
            {
                var colon = trimmed.IndexOf(':');
                if (colon >= 0)
                {
                    topPermissions[trimmed[..colon].Trim()] = StripQuotes(trimmed[(colon + 1)..]);
                }

                continue;
            }

            if (section != "jobs")
            {
                continue;
            }

            if (indent == 2 && trimmed.EndsWith(':'))
            {
                FinishJob();
                currentJob = trimmed[..^1].Trim();
                jobs[currentJob] = new JobInfo();
                inNeedsList = false;
                inJobPermissions = false;
                continue;
            }

            if (currentJob is null)
            {
                continue;
            }

            jobLines.Add(rawLine);
            var job = jobs[currentJob];

            if (indent == 4)
            {
                inNeedsList = false;
                inJobPermissions = false;
                var colon = trimmed.IndexOf(':');
                if (colon >= 0)
                {
                    var key = trimmed[..colon].Trim();
                    var value = trimmed[(colon + 1)..].Trim();
                    switch (key)
                    {
                        case "needs":
                            if (value.Length == 0)
                            {
                                inNeedsList = true;
                            }
                            else if (value.StartsWith('[') && value.EndsWith(']'))
                            {
                                job.Needs.AddRange(value[1..^1].Split(',').Select(StripQuotes).Where(s => s.Length > 0));
                            }
                            else
                            {
                                job.Needs.Add(StripQuotes(value));
                            }

                            break;
                        case "runs-on":
                            job.RunsOn = StripQuotes(value);
                            break;
                        case "environment":
                            job.Environment = StripQuotes(value);
                            break;
                        case "permissions" when value.Length == 0:
                            inJobPermissions = true;
                            break;
                    }
                }
            }
            else if (indent == 6)
            {
                if (inNeedsList && trimmed.StartsWith("- ", StringComparison.Ordinal))
                {
                    job.Needs.Add(StripQuotes(trimmed[2..]));
                }
                else if (inJobPermissions)
                {
                    var colon = trimmed.IndexOf(':');
                    if (colon >= 0)
                    {
                        job.Permissions[trimmed[..colon].Trim()] = StripQuotes(trimmed[(colon + 1)..]);
                    }
                }
            }
        }

        FinishJob();
        return (topPermissions, jobs);
    }

    private static string StripQuotes(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && ((trimmed[0] == '\'' && trimmed[^1] == '\'') || (trimmed[0] == '"' && trimmed[^1] == '"')))
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "HNMO.sln")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repository root from test base directory.");
        return dir!.FullName;
    }

    private sealed class JobInfo
    {
        public List<string> Needs { get; } = [];

        public string RunsOn { get; set; } = string.Empty;

        public string Environment { get; set; } = string.Empty;

        public Dictionary<string, string> Permissions { get; } = new(StringComparer.Ordinal);

        public string Raw { get; set; } = string.Empty;
    }
}
