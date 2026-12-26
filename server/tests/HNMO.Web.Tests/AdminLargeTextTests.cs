// <copyright file="AdminLargeTextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Runtime.CompilerServices;

/// <summary>Verifies responsive wrapping for 320px width and 200% zoom.</summary>
[TestFixture]
public class AdminLargeTextTests
{
    [Test]
    public void AccountsTrashToolbar_UsesFlexWrap_SoPurgeButtonDoesNotOverflowAt320px()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var razor = File.ReadAllText(Path.Combine(serverRoot, "src", "Web", "AdminPanel", "Pages", "Accounts.razor"));
        Assert.That(razor, Does.Contain("<div class=\"d-flex flex-wrap align-items-center gap-2\">"));
    }

    private static string Here([CallerFilePath] string file = "") => file;
}
