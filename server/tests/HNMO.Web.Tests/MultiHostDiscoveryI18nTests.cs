// <copyright file="MultiHostDiscoveryI18nTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies EN/VI i18n parity and hygiene rules for <c>LMD-AL-01</c> (Local/LAN auto-discovery, Hub directory toggles, and takeover protection).
/// </summary>
[TestFixture]
public sealed class MultiHostDiscoveryI18nTests
{
    private static readonly string[] ExpectedLauncherKeys =
    [
        "ServerTabSaved",
        "ServerTabLocalLan",
        "ServerTabCommunity",
        "ServerBadgeLocal",
        "ServerBadgeLan",
        "ServerBadgePublic",
        "RefreshingServers",
        "DirectoryOfflineEmpty",
        "AuthModeDirect",
        "AuthModeWeb",
        "AuthModeBothHint",
        "JoinUntrustedHostTitle",
        "JoinUntrustedHostPrompt",
        "JoinUntrustedHostWarning",
        "JoinUnsafeUrlBlocked",
        "TakeoverProtectionHint",
    ];

    /// <summary>AdminPanel MultiHostDiscovery EN/VI resx files must stay in 1:1 parity without forbidden terms.</summary>
    [Test]
    public void MultiHostDiscoveryResx_HasFullEnViParityAndCleanCopy()
    {
        var repoRoot = FindRepoRoot();
        var enPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Resources", "MultiHostDiscovery.en.resx");
        var viPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Resources", "MultiHostDiscovery.vi.resx");

        var enKeys = ReadResx(enPath);
        var viKeys = ReadResx(viPath);

        Assert.That(enKeys.Keys, Is.EquivalentTo(viKeys.Keys));
        Assert.That(enKeys, Contains.Key("LanDiscovery_Enabled_Label"));
        Assert.That(enKeys, Contains.Key("HubDirectory_PublicListing_Label"));
        Assert.That(enKeys, Contains.Key("TakeoverProtection_Warning"));

        foreach (var (key, val) in enKeys.Concat(viKeys))
        {
            Assert.That(val, Is.Not.Empty, key);
            Assert.That(val, Does.Not.Contain("máy chủ").IgnoreCase, key);
            Assert.That(val, Does.Not.Contain(string.Concat("git", "hub.com")).IgnoreCase, key);
            Assert.That(val, Does.Not.Contain("realm").IgnoreCase, key);
        }
    }

    /// <summary>Help entries cover LanDiscovery:Enabled, HubDirectory:PublicListing, and takeover protection in EN and VI.</summary>
    [Test]
    public void MultiHostDiscoveryHelpEntries_CoversRequiredTogglesInEnAndVi()
    {
        Assert.That(MultiHostDiscoveryHelpEntries.All.Select(x => x.Key), Is.EquivalentTo(new[]
        {
            "LanDiscovery:Enabled",
            "HubDirectory:PublicListing",
            "LauncherTakeoverProtection",
        }));

        foreach (var entry in MultiHostDiscoveryHelpEntries.All)
        {
            Assert.That(entry.TitleEn, Is.Not.Empty);
            Assert.That(entry.TitleVi, Is.Not.Empty);
            Assert.That(entry.WhatItChangesEn, Is.Not.Empty);
            Assert.That(entry.WhatItChangesVi, Is.Not.Empty);
            Assert.That(entry.ImpactEn, Is.Not.Empty);
            Assert.That(entry.ImpactVi, Is.Not.Empty);
            Assert.That(entry.TitleVi + entry.WhatItChangesVi + entry.ImpactVi, Does.Not.Contain("máy chủ").IgnoreCase);
        }
    }

    /// <summary>Both Windows and macOS LauncherLocalization dictionaries expose all LMD-AL-01 keys identically.</summary>
    [Test]
    public void LauncherDictionaries_ExposeAllMultiHostKeysWithEnViParity()
    {
        var repoRoot = FindRepoRoot();
        var winText = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "ClientLauncher", "LauncherLocalization.cs"));
        var coreText = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"));

        foreach (var key in ExpectedLauncherKeys)
        {
            Assert.That(winText, Does.Contain($"[\"{key}\"]"), $"Missing Windows launcher key: {key}");
            Assert.That(coreText, Does.Contain($"[\"{key}\"]"), $"Missing Core launcher key: {key}");
        }

        Assert.That(winText, Does.Not.Contain("máy chủ").IgnoreCase);
        Assert.That(coreText, Does.Not.Contain("máy chủ").IgnoreCase);
    }

    private static System.Collections.Generic.Dictionary<string, string> ReadResx(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root!
            .Elements("data")
            .ToDictionary(
                e => (string)e.Attribute("name")!,
                e => (string?)e.Element("value") ?? string.Empty,
                StringComparer.Ordinal);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
