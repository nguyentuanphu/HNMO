// <copyright file="AdminFieldNamesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using NUnit.Framework;

/// <summary>
/// Verifies that every input, select, textarea, button, and link across the audited AdminPanel pages
/// and shared form components has an accessible name (<c>aria-label</c>, <c>aria-labelledby</c>,
/// <c>&lt;label for=...&gt;</c>, enclosing <c>&lt;label&gt;</c>, inner text, or <c>title</c>).
/// </summary>
[TestFixture]
public sealed class AdminFieldNamesTests
{
    private static readonly string[] TargetRelativePaths =
    [
        "server/src/Web/AdminPanel/Pages/EditItemDrops.razor",
        "server/src/Web/AdminPanel/Pages/S9Events.razor",
        "server/src/Web/AdminPanel/Pages/ResetsRelife.razor",
        "server/src/Web/AdminPanel/Pages/Timetable.razor",
        "server/src/Web/AdminPanel/Pages/Accounts.razor",
        "server/src/Web/AdminPanel/Pages/AntiCheat.razor",
        "server/src/Web/AdminPanel/Pages/CashShopCatalog.razor",
        "server/src/Web/AdminPanel/Pages/Servers.razor",
        "server/src/Web/AdminPanel/Pages/RateTuning.razor",
        "server/src/Web/AdminPanel/Pages/QolSettings.razor",
        "server/src/Web/AdminPanel/Pages/Guilds.razor",
        "server/src/Web/AdminPanel/Pages/ItemDefinitions.razor",
        "server/src/Web/AdminPanel/Pages/GiftCodes.razor",
        "server/src/Web/AdminPanel/Pages/AdminGuide.razor",
        "server/src/Web/AdminPanel/Components/ServerItem.razor",
        "server/src/Web/AdminPanel/Components/ItemDrops/DropItemGroupTable.razor",
        "server/src/Web/AdminPanel/Components/ItemDrops/DropTestCard.razor",
        "server/src/Web/AdminPanel/Components/EasyForm/AmountField.razor",
        "server/src/Web/AdminPanel/Components/EasyForm/DailyTimesField.razor",
        "server/src/Web/AdminPanel/Components/EasyForm/ExtraPrizeField.razor",
        "server/src/Web/AdminPanel/Components/EasyForm/MapsField.razor",
        "server/src/Web/AdminPanel/Components/EasyForm/PrizeBagField.razor",
        "server/src/Web/Shared/Components/Form/MultiLookupField.razor",
    ];

    /// <summary>
    /// Fails for any visible input, select, textarea, button, or link without an accessible name.
    /// </summary>
    [Test]
    public void AllAuditedAdminPages_EveryInputSelectButtonAndLink_HasAccessibleName()
    {
        var repoRoot = FindRepoRoot();
        var parser = new HtmlParser();
        var failures = new List<string>();

        foreach (var relPath in TargetRelativePaths)
        {
            var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(fullPath), Is.True, $"Missing file: {fullPath}");
            var content = File.ReadAllText(fullPath);
            var doc = parser.ParseDocument($"<body>{content}</body>");

            var labelFors = doc.QuerySelectorAll("label[for]")
                .Select(l => l.GetAttribute("for"))
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var field in doc.QuerySelectorAll("input, select, textarea"))
            {
                if (string.Equals(field.GetAttribute("type"), "hidden", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var id = field.GetAttribute("id");
                var hasForLabel = !string.IsNullOrWhiteSpace(id) && labelFors.Contains(id);
                var hasWrappingLabel = field.Closest("label") is not null;
                var hasAria = !string.IsNullOrWhiteSpace(field.GetAttribute("aria-label"))
                    || !string.IsNullOrWhiteSpace(field.GetAttribute("aria-labelledby"));

                if (!hasForLabel && !hasWrappingLabel && !hasAria)
                {
                    failures.Add($"{relPath}: <{field.TagName.ToLowerInvariant()}> missing accessible name (id='{id}', outer='{Truncate(field.OuterHtml)}')");
                }
            }

            foreach (var action in doc.QuerySelectorAll("button, a, navlink"))
            {
                var hasText = !string.IsNullOrWhiteSpace(action.TextContent);
                var hasAria = !string.IsNullOrWhiteSpace(action.GetAttribute("aria-label"))
                    || !string.IsNullOrWhiteSpace(action.GetAttribute("aria-labelledby"))
                    || !string.IsNullOrWhiteSpace(action.GetAttribute("title"));

                if (!hasText && !hasAria)
                {
                    failures.Add($"{relPath}: <{action.TagName.ToLowerInvariant()}> missing accessible name (outer='{Truncate(action.OuterHtml)}')");
                }
            }
        }

        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    private static string Truncate(string s) => s.Length <= 100 ? s.ReplaceLineEndings(" ") : s[..100].ReplaceLineEndings(" ") + "...";

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server")) && Directory.Exists(Path.Combine(dir.FullName, "client")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
