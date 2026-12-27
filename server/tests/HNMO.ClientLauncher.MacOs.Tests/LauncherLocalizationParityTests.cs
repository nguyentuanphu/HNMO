// <copyright file="LauncherLocalizationParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Keeps Windows (<c>ClientLauncher</c>) and macOS (<c>ClientLauncher.Core</c>) player launcher EN/VI strings aligned
/// and enforces <c>server</c>/<c>Server</c> instead of <c>máy chủ</c>.
/// </summary>
[TestFixture]
public sealed class LauncherLocalizationParityTests
{
    private static readonly (string WinKey, string MacKey)[] SharedKeys =
    [
        ("Servers", "ServersHeader"),
        ("AddServer", "MenuAddByUrl"),
        ("RemoveServerShort", "MenuRemoveServer"),
        ("PlayCta", "CtaPlay"),
        ("UpdateAndPlayCta", "CtaUpdateAndPlay"),
        ("UpdatingCta", "CtaUpdating"),
        ("RetryConnectionCta", "CtaCheckAgain"),
        ("Settings", "BtnOptions"),
        ("SettingsTitle", "SettingsTitle"),
        ("ScanLan", "MenuScanLan"),
        ("SignInWebShort", "SecondaryWebSignIn"),
        ("UsePasswordInstead", "UsePasswordInstead"),
        ("HidePasswordLogin", "HidePasswordLogin"),
        ("ShowPassword", "ShowPassword"),
        ("HidePassword", "HidePassword"),
        ("SignInAndPlay", "SignInAndPlay"),
        ("PasswordLoginNoWebsite", "PasswordLoginNoWebsite"),
        ("PasswordLoginMissingFields", "PasswordLoginMissingFields"),
        ("PasswordLoginInvalidFields", "PasswordLoginInvalidFields"),
        ("PasswordLoginWrongCredentials", "PasswordLoginWrongCredentials"),
        ("PasswordLoginTooManyTries", "PasswordLoginTooManyTries"),
        ("PasswordLoginWebsiteUnavailable", "PasswordLoginWebsiteUnavailable"),
        ("PlayOnWebShort", "SecondaryPlayOnWeb"),
        ("PlayOnPhone", "PlayOnPhone"),
        ("PhoneTitle", "PhoneTitle"),
        ("PhoneHint", "PhoneHint"),
        ("PhoneHome", "PhoneHome"),
        ("PhoneHomeHint", "PhoneHomeHint"),
        ("PhoneTailscaleHint", "PhoneTailscaleHint"),
        ("Support", "BtnSupport"),
        ("Cancel", "SettingsCancel"),
        ("Online", "StatusOnline"),
        ("Offline", "StatusOffline"),
        ("Low", "PresetLow"),
        ("Medium", "PresetMedium"),
        ("High", "PresetHigh"),
        ("SoundEffects", "SettingsSound"),
        ("BackgroundMusic", "SettingsMusic"),
        ("Resolution", "SettingsResolution"),
        ("WindowMode", "SettingsWindowMode"),
        ("DeveloperCredit", "PoweredByHnmoDevelopedBy"),
        ("PasswordSignInFallback", "SupportAccountFallback"),
        ("AddServerShort", "AddServerButton"),
        ("UpdateConfirmTitle", "UpdateModalTitle"),
        ("UpdateConfirmCta", "UpdateModalProceed"),
        ("JoinSignInHint", "JoinSignInHint"),
    ];

    private static readonly Regex DictionaryEntryRegex = new(
        "\\[\"(?<key>[^\"]+)\"\\]\\s*=\\s*\\(\\s*\"(?<en>(?:\\\\.|[^\"])*)\"\\s*,\\s*\"(?<vi>(?:\\\\.|[^\"])*)\"\\s*\\)",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Every shared key between the Windows and macOS launcher dictionaries must match in both EN and VI.</summary>
    [Test]
    public void SharedKeys_MatchBetweenWindowsAndMacLaunchers()
    {
        var repoRoot = FindRepoRoot();
        var winMap = ParseDictionary(Path.Combine(repoRoot, "server", "src", "ClientLauncher", "LauncherLocalization.cs"));
        var macMap = ParseDictionary(Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"));

        Assert.Multiple(() =>
        {
            foreach (var (winKey, macKey) in SharedKeys)
            {
                Assert.That(winMap.ContainsKey(winKey), Is.True, $"Missing Windows key '{winKey}'");
                Assert.That(macMap.ContainsKey(macKey), Is.True, $"Missing macOS key '{macKey}'");
                if (!winMap.TryGetValue(winKey, out var winVal) || !macMap.TryGetValue(macKey, out var macVal))
                {
                    continue;
                }

                Assert.That(macVal.En, Is.EqualTo(winVal.En), $"EN mismatch for Windows '{winKey}' vs macOS '{macKey}'");
                Assert.That(macVal.Vi, Is.EqualTo(winVal.Vi), $"VI mismatch for Windows '{winKey}' vs macOS '{macKey}'");
            }

            // ResumeSeason uses " {0}" on Windows while macOS appends the season name to ResumePrefix.
            Assert.That(winMap.ContainsKey("ResumeSeason") && macMap.ContainsKey("ResumePrefix"), Is.True);
            Assert.That(macMap["ResumePrefix"].En + " {0}", Is.EqualTo(winMap["ResumeSeason"].En), "EN mismatch for ResumeSeason vs ResumePrefix");
            Assert.That(macMap["ResumePrefix"].Vi + " {0}", Is.EqualTo(winMap["ResumeSeason"].Vi), "VI mismatch for ResumeSeason vs ResumePrefix");
        });
    }

    /// <summary>Both launchers and their error helpers must use <c>server</c>/<c>Server</c> instead of <c>máy chủ</c>.</summary>
    [Test]
    public void LauncherFiles_DoNotUseLegacyMayChuTerm()
    {
        var repoRoot = FindRepoRoot();
        string[] files =
        [
            Path.Combine(repoRoot, "server", "src", "ClientLauncher", "LauncherLocalization.cs"),
            Path.Combine(repoRoot, "server", "src", "ClientLauncher", "PakRepairAndUpdater.cs"),
            Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"),
            Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core", "LauncherFailureMessages.cs"),
        ];

        Assert.Multiple(() =>
        {
            foreach (var file in files)
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.That(
                        lines[i],
                        Does.Not.Contain("máy chủ").IgnoreCase,
                        $"Legacy term in {Path.GetFileName(file)}:{i + 1}: {trimmed}");
                }
            }
        });
    }

    private static Dictionary<string, (string En, string Vi)> ParseDictionary(string path)
    {
        var text = File.ReadAllText(path);
        var map = new Dictionary<string, (string En, string Vi)>(StringComparer.Ordinal);
        foreach (Match m in DictionaryEntryRegex.Matches(text))
        {
            map[m.Groups["key"].Value] = (
                Regex.Unescape(m.Groups["en"].Value),
                Regex.Unescape(m.Groups["vi"].Value));
        }

        Assert.That(map.Count, Is.GreaterThan(40), $"Failed to parse dictionary entries from {path}");
        return map;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "ClientLauncher")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
