// <copyright file="AdminTableButtonWrapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using NUnit.Framework;

/// <summary>
/// Verifies that admin table action buttons never wrap or break inside words (i525).
/// </summary>
[TestFixture]
public sealed class AdminTableButtonWrapTests
{
    /// <summary>
    /// Verifies that <c>forms.css</c> overrides <c>.table td { overflow-wrap: anywhere; }</c> for <c>.table .btn</c>
    /// and that <c>ItemDefinitions.razor</c> keeps its action cell <c>text-nowrap</c>.
    /// </summary>
    [Test]
    public void TableButtons_DoNotBreakInsideWords()
    {
        var repoRoot = TestContext.CurrentContext.TestDirectory;
        while (!File.Exists(Path.Combine(repoRoot, "server", "src", "Web", "Shared", "wwwroot", "css", "forms.css")) && Directory.GetParent(repoRoot) is { } parent)
        {
            repoRoot = parent.FullName;
        }

        var formsCss = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "Shared", "wwwroot", "css", "forms.css"));
        Assert.That(formsCss, Does.Contain(".table .btn { white-space: nowrap; overflow-wrap: normal; word-break: normal; }"));

        var itemDefs = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages", "ItemDefinitions.razor"));
        Assert.That(itemDefs, Does.Contain("class=\"text-end text-nowrap\""));
    }
}
