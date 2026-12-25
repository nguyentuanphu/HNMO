// <copyright file="AdminEmptyStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using System.Linq;

/// <summary>Verifies every AdminPanel DataTable and standalone data table declares an empty state.</summary>
[TestFixture]
public sealed class AdminEmptyStateTests
{
    private static string PagesDirectory =>
        Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "server", "src", "Web", "AdminPanel", "Pages"));

    [Test]
    public void AllDataTables_DefineEmptyTemplate()
    {
        var filesWithDataTable = Directory.GetFiles(PagesDirectory, "*.razor")
            .Where(path => File.ReadAllText(path).Contains("<DataTable", System.StringComparison.Ordinal))
            .ToList();

        Assert.That(filesWithDataTable, Is.Not.Empty);
        foreach (var path in filesWithDataTable)
        {
            var text = File.ReadAllText(path);
            var tableCount = text.Split("<DataTable", System.StringSplitOptions.None).Length - 1;
            var emptyCount = text.Split("<EmptyTemplate>", System.StringSplitOptions.None).Length - 1;
            Assert.That(emptyCount, Is.EqualTo(tableCount), $"{Path.GetFileName(path)} has {tableCount} DataTable(s) but {emptyCount} EmptyTemplate(s).");
        }
    }

    [TestCase("AccountSafety.razor")]
    [TestCase("AdminUsers.razor")]
    [TestCase("Alliance.razor")]
    [TestCase("AuditHistory.razor")]
    [TestCase("ContentActivation.razor")]
    [TestCase("GameplayRules.razor")]
    [TestCase("RateTuning.razor")]
    public void StandaloneTables_HaveEmptyStateRows(string fileName)
    {
        var path = Path.Combine(PagesDirectory, fileName);
        var text = File.ReadAllText(path);
        Assert.That(text, Does.Contain("colspan="), $"{fileName} should render a colspan empty-state row when empty.");
    }
}
