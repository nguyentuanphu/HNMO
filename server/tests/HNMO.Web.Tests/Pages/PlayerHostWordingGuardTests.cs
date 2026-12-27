// <copyright file="PlayerHostWordingGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Guards player- and host-facing AdminPanel, Tray, HostWindow, Bridge, and plug-in texts
/// against the retired terms (<c>cụm</c>, <c>máy chủ</c>, <c>realm</c>/<c>realms</c>),
/// while explicitly listing the approved exceptions (banned phrases <c>cụm từ</c>, jewel bundles
/// <c>Cụm Ngọc</c>/<c>Cụm Bless</c>, world names <c>Thế giới 1 …</c>, physical computer names
/// <c>máy chạy HNMO</c>, and verbatim <c>HostAgreement</c> copy).
/// </summary>
[TestFixture]
public sealed partial class PlayerHostWordingGuardTests
{
    private static readonly string[] TargetDirectories =
    [
        "server/src/Web/AdminPanel/Pages",
        "server/src/Web/AdminPanel/Components",
        "server/src/Web/AdminPanel/Services",
        "client/web/hostwindow",
    ];

    private static readonly string[] TargetFiles =
    [
        "client/web/tray/TrayState.cs",
        "client/web/bridge/AdminGateway.cs",
        "client/web/bridge/ControlV2RemoteActions.cs",
        "client/web/bridge/ControlV2Endpoints.cs",
        "client/web/bridge/GameLauncher.cs",
        "server/src/Interfaces/HostSettingsValidator.cs",
        "server/src/Interfaces/HostSettingsUnreadableException.cs",
        "server/src/Interfaces/CrashWatchPolicy.cs",
        "server/src/GameLogic/PlugIns/Escrow/EscrowContractsPlugIn.cs",
        "server/src/GameLogic/PlugIns/S6Events/S6EventsPlugIn.cs",
        "server/src/GameLogic/PlugIns/S6Events/LmsChatCommandPlugIn.cs",
        "server/src/GameLogic/PlugIns/S6Events/MiningSystemEngine.cs",
        "server/src/GameLogic/PlugIns/S6Events/MuRummyEngine.cs",
    ];

    /// <summary>
    /// Approved wording exceptions that must stay intact per project wording rules:
    /// jewel bundles (<c>Cụm Ngọc</c>, <c>Cụm Bless</c>), multi-word phrases (<c>cụm từ</c>),
    /// and verbatim <c>HostAgreement</c> copy (<c>chủ máy chủ</c>/<c>máy chủ game</c>).
    /// Physical computer wording (<c>máy chạy HNMO</c>, <c>máy này</c>, <c>máy game</c>) and
    /// world names (<c>Thế giới 1 …</c>) are also preserved by design.
    /// </summary>
    private static readonly string[] ApprovedPointTwoPhrases =
    [
        "cụm từ",
        "Cụm từ",
        "Cụm Ngọc",
        "Cụm Bless",
        "Bản cam kết của chủ máy chủ",
        "Chủ máy chủ cần đọc và đồng ý bản cam kết này một lần thì mới dùng được trang quản trị. Trong lúc đó, máy chủ game và người chơi vẫn hoạt động bình thường.",
        "Hãy mở trang quản trị và đồng ý bản cam kết của chủ máy chủ trước.",
    ];

    /// <summary>
    /// Exact non-user-facing code tokens, CSS classes, element IDs, API keys/routes,
    /// legacy event matchers, or shared website banner copy exempted from the wording check.
    /// </summary>
    private static readonly HashSet<string> AllowedExactLiterals = new(StringComparer.Ordinal)
    {
        "realm",
        "realms",
        "realm.",
        " realm.",
        "unknownRealm",
        "invalid_realm",
        "restoreMissingRealms",
        "restore_missing_realms",
        "restoreRealmsStillRunning",
        "arena-requires-running-realms",
        "realmStatuses",
        "realmSwitches",
        "server-control-realms",
        "server-control-realms-empty",
        "server-control-backup-realms",
        "encrypted-restore-missing-realms",
        "hn-pill-realms",
        "hn-realm-chips",
        "Explore the realm", // WebsiteBannerPreview.razor: mirrors client/web/src/website.ts ("Khám phá vương quốc" / PlayerTextsTests)
    };

    private static readonly string[] TechnicalTokenPrefixes =
    [
        "realm-",
        "restart-realm-",
        "/api/control/",
        "http://127.0.0.1:",
        "Starting ",
        "Restarting ",
        "Stopped ",
    ];

    /// <summary>
    /// Ensures retired wording does not appear in player- or host-facing text literals.
    /// </summary>
    [Test]
    public void UserFacingCopy_DoesNotUseRetiredRealmOrServerTerms()
    {
        var repoRoot = FindRepoRoot();
        var files = CollectTargetFiles(repoRoot);
        Assert.That(files, Is.Not.Empty, "Expected target files to scan.");

        var violations = new List<string>();
        foreach (var fullPath in files)
        {
            var relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
            var lines = File.ReadAllLines(fullPath);
            var inLoggerStatement = false;
            var inRazorComment = false;

            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                var trimmed = line.Trim();

                if (inRazorComment)
                {
                    if (trimmed.Contains("*@", StringComparison.Ordinal))
                    {
                        inRazorComment = false;
                    }

                    continue;
                }

                if (trimmed.StartsWith("@*", StringComparison.Ordinal))
                {
                    if (!trimmed.Contains("*@", StringComparison.Ordinal))
                    {
                        inRazorComment = true;
                    }

                    continue;
                }

                if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("///", StringComparison.Ordinal))
                {
                    continue;
                }

                if (IsLoggerCallStart(trimmed))
                {
                    inLoggerStatement = !trimmed.EndsWith(';');
                    continue;
                }

                if (inLoggerStatement)
                {
                    if (trimmed.EndsWith(';'))
                    {
                        inLoggerStatement = false;
                    }

                    continue;
                }

                foreach (Match match in DoubleQuotedLiteralRegex().Matches(line))
                {
                    var rawLiteral = match.Groups[1].Value;
                    if (AllowedExactLiterals.Contains(rawLiteral)
                        || TechnicalTokenPrefixes.Any(prefix => rawLiteral.StartsWith(prefix, StringComparison.Ordinal))
                        || IsCodeExpressionLiteral(rawLiteral))
                    {
                        continue;
                    }

                    var scrubbed = InterpolationRegex().Replace(rawLiteral, " ");
                    foreach (var approved in ApprovedPointTwoPhrases)
                    {
                        scrubbed = scrubbed.Replace(approved, string.Empty, StringComparison.OrdinalIgnoreCase);
                    }

                    if (RetiredTermRegex().IsMatch(scrubbed))
                    {
                        violations.Add($"{relPath}:{index + 1}: \"{rawLiteral}\"");
                    }
                }
            }
        }

        Assert.That(
            violations,
            Is.Empty,
            "Found retired 'cụm', 'máy chủ', or 'realm(s)' wording in player/host-facing strings (use 'season'/'server'/'thế giới' unless listed in ApprovedPointTwoPhrases):"
            + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// Ensures GameLogic player-facing strings and Vietnamese resource files use <c>server</c> rather than retired <c>máy chủ</c>.
    /// </summary>
    [Test]
    public void GameLogicVietnameseCopy_DoesNotUseRetiredServerTerm()
    {
        var repoRoot = FindRepoRoot();
        var gameLogicDir = Path.Combine(repoRoot, "server", "src", "GameLogic");
        Assert.That(Directory.Exists(gameLogicDir), Is.True, "Expected server/src/GameLogic directory.");

        var violations = new List<string>();
        foreach (var fullPath in Directory.EnumerateFiles(gameLogicDir, "*.*", SearchOption.AllDirectories)
                     .OrderBy(static p => p, StringComparer.Ordinal))
        {
            if (fullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                var relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
                var lines = File.ReadAllLines(fullPath);
                var inLoggerStatement = false;
                for (var index = 0; index < lines.Length; index++)
                {
                    var line = lines[index];
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("///", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (IsLoggerCallStart(trimmed))
                    {
                        inLoggerStatement = !trimmed.EndsWith(';');
                        continue;
                    }

                    if (inLoggerStatement)
                    {
                        if (trimmed.EndsWith(';'))
                        {
                            inLoggerStatement = false;
                        }

                        continue;
                    }

                    foreach (Match match in DoubleQuotedLiteralRegex().Matches(line))
                    {
                        var scrubbed = InterpolationRegex().Replace(match.Groups[1].Value, " ");
                        if (RetiredVietnameseServerRegex().IsMatch(scrubbed))
                        {
                            violations.Add($"{relPath}:{index + 1}: \"{match.Groups[1].Value}\"");
                        }
                    }
                }
            }
            else if (fullPath.EndsWith(".vi.resx", StringComparison.OrdinalIgnoreCase))
            {
                var relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
                var lines = File.ReadAllLines(fullPath);
                for (var index = 0; index < lines.Length; index++)
                {
                    var scrubbed = InterpolationRegex().Replace(lines[index], " ");
                    if (RetiredVietnameseServerRegex().IsMatch(scrubbed))
                    {
                        violations.Add($"{relPath}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        Assert.That(
            violations,
            Is.Empty,
            "Found retired 'máy chủ' wording in server/src/GameLogic (use 'server' or 'máy chạy HNMO' as appropriate):"
            + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }

    private static List<string> CollectTargetFiles(string repoRoot)
    {
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relDir in TargetDirectories)
        {
            var fullDir = Path.Combine(repoRoot, relDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(fullDir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(fullDir, "*.*", SearchOption.AllDirectories))
            {
                if (file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(file);
                }
            }
        }

        foreach (var relFile in TargetFiles)
        {
            var fullFile = Path.Combine(repoRoot, relFile.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(fullFile))
            {
                files.Add(fullFile);
            }
        }

        return files.OrderBy(static p => p, StringComparer.Ordinal).ToList();
    }

    private static bool IsLoggerCallStart(string trimmed)
        => trimmed.Contains("logger.Log", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("this.Logger", StringComparison.Ordinal)
            || trimmed.Contains(".LogWarning(", StringComparison.Ordinal)
            || trimmed.Contains(".LogError(", StringComparison.Ordinal)
            || trimmed.Contains(".LogInformation(", StringComparison.Ordinal)
            || trimmed.Contains(".LogDebug(", StringComparison.Ordinal)
            || trimmed.Contains(".LogTrace(", StringComparison.Ordinal);

    private static bool IsCodeExpressionLiteral(string rawLiteral)
        => rawLiteral.StartsWith("@", StringComparison.Ordinal)
            || rawLiteral.Contains("realm.{", StringComparison.Ordinal)
            || rawLiteral.Contains("realm-{", StringComparison.Ordinal)
            || rawLiteral.Contains("realms/{", StringComparison.Ordinal)
            || rawLiteral.Contains("?realm=", StringComparison.Ordinal)
            || rawLiteral.Contains("&realm=", StringComparison.Ordinal)
            || rawLiteral.Contains("data-realm", StringComparison.Ordinal)
            || rawLiteral.Contains("RealmBadgeClass(", StringComparison.Ordinal)
            || rawLiteral.Contains("IsRealmStartDisabledByHubLimit(", StringComparison.Ordinal)
            || rawLiteral.Contains("ShowRealmAgainAsync(", StringComparison.Ordinal)
            || rawLiteral.Contains("realms.Select(", StringComparison.Ordinal)
            || rawLiteral.Contains("realms.Count", StringComparison.Ordinal);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server"))
                && Directory.Exists(Path.Combine(dir.FullName, "client")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    [GeneratedRegex("\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex DoubleQuotedLiteralRegex();

    [GeneratedRegex("\\{[^}]*\\}", RegexOptions.CultureInvariant)]
    private static partial Regex InterpolationRegex();

    [GeneratedRegex("(?<![\\p{L}\\p{N}_])(cụm|máy\\s+chủ|realms?)(?![\\p{L}\\p{N}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredTermRegex();

    [GeneratedRegex("(?<![\\p{L}\\p{N}_])máy\\s+chủ(?![\\p{L}\\p{N}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredVietnameseServerRegex();

    /// <summary>
    /// Ensures <c>BotConfiguration_MapsForbiddenForBots_Description</c> matches <c>BotMiniGameHandler</c>
    /// (bots stay out of events everywhere, so the forbidden-map help text does not imply otherwise).
    /// </summary>
    [Test]
    public void BotForbiddenMapsDescription_DoesNotClaimEventParticipation()
    {
        var repoRoot = FindRepoRoot();
        foreach (var file in new[] { "PlugInResources.resx", "PlugInResources.vi.resx", "PlugInResources.de.resx", "PlugInResources.zh-CN.resx" })
        {
            var path = Path.Combine(repoRoot, "server", "src", "GameLogic", "Properties", file);
            var content = File.ReadAllText(path);
            var marker = "name=\"BotConfiguration_MapsForbiddenForBots_Description\"";
            var start = content.IndexOf(marker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), $"Missing {marker} in {file}");
            var end = content.IndexOf("</data>", start, StringComparison.Ordinal);
            var block = content[start..end];
            Assert.That(block, Does.Not.Contain("events").IgnoreCase, $"{file} should not claim bots join events.");
            Assert.That(block, Does.Not.Contain("sự kiện").IgnoreCase, $"{file} should not claim bots join events.");
            Assert.That(block, Does.Not.Contain("活动"), $"{file} should not claim bots join events.");
        }
    }
}
