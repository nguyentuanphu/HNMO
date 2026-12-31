// <copyright file="AntiOrphanWiringGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Permanent CI regression guard preventing 1.1.0 services, endpoints, and Desktop drivers
/// from becoming orphan classes disconnected from live DI / endpoints / UI entrypoints.
/// </summary>
[TestFixture]
public class AntiOrphanWiringGuardTests
{
    private static readonly HashSet<string> KnownPendingDiServices = new(StringComparer.Ordinal)
    {
        // Tracked by SCAN 8233771284 / AntiOrphanWiringGuard: pending DI registration.
        "QuirksAndFunAdminService",
        "HubBrainLaunchpadService",
        "MapStudioLaunchpadService",
    };

    private static readonly HashSet<string> FrameworkProvidedServices = new(StringComparer.Ordinal)
    {
        "AuthenticationStateProvider",
        "IToastService",
        "IHttpContextAccessor",
    };

    /// <summary>Verifies core 1.1.0 endpoints and services remain wired in both Startup and WebApplicationExtensions.</summary>
    [Test]
    public void LiveEndpointsAndServices_AreRegisteredInBothStartupAndWebApplicationExtensions()
    {
        var repoRoot = FindRepoRoot();
        var startupText = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Startup.cs"));
        var webExtText = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "WebApplicationExtensions.cs"));

        var requiredCalls = new[]
        {
            "PlayerInspectEndpoints.AddPortalQolServices",
            "PlayerInspectEndpoints.MapPlayerInspectEndpoints",
            "EventsTimetableEndpoints.MapEventsTimetableEndpoints",
            "PublicItemTrailEndpoints.AddPublicItemTrailServices",
            "PublicItemTrailEndpoints.MapPublicItemTrailEndpoints",
        };

        foreach (var call in requiredCalls)
        {
            Assert.That(startupText, Does.Contain(call), $"Missing {call} in Startup.cs");
            Assert.That(webExtText, Does.Contain(call), $"Missing {call} in WebApplicationExtensions.cs");
        }
    }

    /// <summary>Verifies Desktop DevQaBotStudio remains wired into live Desktop UI entrypoints.</summary>
    [Test]
    public void DesktopDevQaBotStudio_IsWiredIntoLiveDesktopUi()
    {
        var repoRoot = FindRepoRoot();
        var nameWindow = File.ReadAllText(Path.Combine(repoRoot, "client", "src", "source", "UI", "Character", "NameWindow.cpp"));
        var hotKey = File.ReadAllText(Path.Combine(repoRoot, "client", "src", "source", "UI", "HUD", "HotKey.cpp"));

        Assert.That(nameWindow, Does.Contain("DevQaBotStudio.h"));
        Assert.That(hotKey, Does.Contain("DevQaBotStudio.h"));
    }

    /// <summary>Verifies AdminPanel Razor pages do not introduce new unregistered GetService calls.</summary>
    [Test]
    public void AdminPages_DoNotIntroduceNewUnregisteredGetServiceCalls()
    {
        var repoRoot = FindRepoRoot();
        var pagesDir = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages");
        var diCorpus = string.Join(
            "\n",
            File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Startup.cs")),
            File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "WebApplicationExtensions.cs")),
            File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel.Operations", "AdminOperationsExtensions.cs")),
            File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "Shared", "Services", "ToastServiceCollectionExtensions.cs")),
            File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Auth", "AdminPanelAuthExtensions.cs")));

        var serviceCallRegex = new Regex(@"GetService<([A-Za-z0-9_]+)>\(\)");
        var unregistered = new List<string>();

        foreach (var file in Directory.GetFiles(pagesDir, "*.razor"))
        {
            var content = File.ReadAllText(file);
            foreach (Match match in serviceCallRegex.Matches(content))
            {
                var serviceName = match.Groups[1].Value;
                if (KnownPendingDiServices.Contains(serviceName) || FrameworkProvidedServices.Contains(serviceName))
                {
                    continue;
                }

                if (!diCorpus.Contains(serviceName, StringComparison.Ordinal))
                {
                    unregistered.Add($"{Path.GetFileName(file)} -> {serviceName}");
                }
            }
        }

        Assert.That(unregistered, Is.Empty, $"Found new unregistered AdminPanel services: {string.Join(", ", unregistered)}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION"))
                && Directory.Exists(Path.Combine(dir.FullName, "server"))
                && Directory.Exists(Path.Combine(dir.FullName, "client")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repository root from TestDirectory.");
    }
}
