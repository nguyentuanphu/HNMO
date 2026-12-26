// <copyright file="AdminHostErrorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Verifies <see cref="AdminHostError"/> bilingual formatting and guards Admin Panel UI files
/// against exposing raw technical <c>ex.Message</c> strings to the host.
/// </summary>
[TestFixture]
public sealed class AdminHostErrorTests
{
    [Test]
    public void ForHost_ReturnsBilingualPlainMessageForTechnicalExceptions_AndPreservesAdminOperationException()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var techEx = new InvalidOperationException("NpgsqlException: connection refused at 127.0.0.1:5432");
            var hostEx = new AdminOperationException("Supply one exact character name.", AdminOperationErrorKind.InvalidInput);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.That(AdminHostError.ForHost(techEx, NullLogger.Instance), Does.Not.Contain("NpgsqlException"));
            Assert.That(AdminHostError.ForHost(hostEx, NullLogger.Instance), Is.EqualTo("Supply one exact character name."));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            Assert.That(AdminHostError.ForHost(techEx, NullLogger.Instance), Does.Contain("Không thể thực hiện"));
            Assert.That(AdminHostError.ForHost(hostEx, NullLogger.Instance), Is.EqualTo("Supply one exact character name."));
            Assert.That(AdminHostError.ForHost(new HostSettingsUnreadableException(null), NullLogger.Instance), Does.Contain("hnmo-settings.json"));
            Assert.That(AdminHostError.ForHost(new HostVisibleException("Could not save changes to the database."), NullLogger.Instance), Is.EqualTo("Could not save changes to the database."));
            Assert.That(AdminHostError.ForHost(new System.ComponentModel.DataAnnotations.ValidationException("The account is in the game."), NullLogger.Instance), Is.EqualTo("The account is in the game."));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Test]
    public void AdminPanelUi_DoesNotExposeRawExceptionMessagesToHost()
    {
        var root = FindRepoRoot();
        var uiDirs = new[]
        {
            Path.Combine(root, "server", "src", "Web", "AdminPanel", "Pages"),
            Path.Combine(root, "server", "src", "Web", "AdminPanel", "Components"),
        };

        var offenders = new List<string>();
        foreach (var dir in uiDirs)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (file.Contains("NetworkAnalyzer", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (!line.Contains("ex.Message", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (Regex.IsMatch(line, @"Log(Error|Warning|Information|Debug)|ScrubEditorError|ScrubErrorMessage|ScrubPaths|SetError\(|FolderSeatStatus\.ScrubPaths|IsHostComputer"))
                    {
                        continue;
                    }

                    if (file.EndsWith("Install.razor.cs", StringComparison.OrdinalIgnoreCase)
                        || file.EndsWith("Setup.razor.cs", StringComparison.OrdinalIgnoreCase)
                        || file.EndsWith("Licence.razor.cs", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var hostCtxStart = Math.Max(0, i - 2);
                    var hostCtx = string.Join('\n', lines[hostCtxStart..(i + 1)]);
                    if (hostCtx.Contains("IsHostComputer", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var start = Math.Max(0, i - 6);
                    var ctx = string.Join('\n', lines[start..(i + 1)]);
                    if (Regex.IsMatch(ctx, @"catch\s*\(\s*(AdminOperationException|CashShopBannerRefusedException)\b")
                        && !Regex.IsMatch(ctx, @"catch\s*\(\s*Exception\b"))
                    {
                        continue;
                    }

                    offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: {line.Trim()}");
                }

                for (var i = 0; i < lines.Length; i++)
                {
                    if (Regex.IsMatch(lines[i], @"AdminHostError\.ForHost\([^)]*,\s*null\b"))
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: null logger passed to AdminHostError.ForHost");
                    }

                    if (Regex.Matches(lines[i], @"AdminHostError\.ForHost\(").Count > 1)
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: multiple AdminHostError.ForHost calls on one line");
                    }

                    if (lines[i].Contains("AdminHostError.ForHost(", StringComparison.Ordinal))
                    {
                        for (var j = i + 1; j < Math.Min(lines.Length, i + 4); j++)
                        {
                            if (lines[j].Contains("catch", StringComparison.Ordinal))
                            {
                                break;
                            }

                            if (lines[j].Contains("AdminHostError.ForHost(", StringComparison.Ordinal))
                            {
                                offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}..{j + 1}: two AdminHostError.ForHost calls within 3 lines");
                                break;
                            }
                        }

                        if (Regex.IsMatch(lines[i], @"AdminHostError\.ForHost\(\s*[^,()]+\s*,\s*[^,()]+\s*\)"))
                        {
                            offenders.Add($"{Path.GetRelativePath(root, file)}:{i + 1}: AdminHostError.ForHost missing actionContext");
                        }
                    }
                }

                var bytes = File.ReadAllBytes(file);
                for (var b = 1; b <= bytes.Length - 3; b++)
                {
                    if (bytes[b] == 0xEF && bytes[b + 1] == 0xBB && bytes[b + 2] == 0xBF)
                    {
                        offenders.Add($"{Path.GetRelativePath(root, file)}: mid-file UTF-8 BOM at byte {b}");
                        break;
                    }
                }
            }
        }

        Assert.That(offenders, Is.Empty, "Found raw ex.Message in Admin Panel UI:\n" + string.Join('\n', offenders));
    }

    private static string FindRepoRoot()
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "server", "src", "Web", "AdminPanel")))
        {
            dir = Directory.GetParent(dir)?.FullName;
        }

        return dir ?? throw new InvalidOperationException("Could not locate repository root.");
    }
}
