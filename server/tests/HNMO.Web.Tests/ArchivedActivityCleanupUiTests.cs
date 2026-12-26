// <copyright file="ArchivedActivityCleanupUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.AspNetCore.Authorization;

/// <summary>
/// UI, authorization, localization, and backend-capability tests for i391 archived activity cleanup.
/// </summary>
[TestFixture]
public sealed class ArchivedActivityCleanupUiTests
{
    [Test]
    public void ActivityLogPage_IsAdministratorOnly_NotGameMaster()
    {
        var attrs = typeof(ActivityLog).GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToArray();
        Assert.That(attrs, Is.Not.Empty);
        Assert.That(attrs.Any(a => a.Policy == AdminPolicies.Administrator), Is.True);
    }

    [Test]
    public void ActivityLogRazor_ContainsCleanupControls_InEnglishAndVietnamese()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));
        var razor = File.ReadAllText(Path.Combine(serverRoot, "src", "Web", "AdminPanel", "Pages", "ActivityLog.razor"));

        Assert.That(razor, Does.Contain("id=\"al-cleanup\""));
        Assert.That(razor, Does.Contain("id=\"al-cleanup-days\""));
        Assert.That(razor, Does.Contain("value=\"90\""));
        Assert.That(razor, Does.Contain("value=\"180\""));
        Assert.That(razor, Does.Contain("value=\"365\""));
        Assert.That(razor, Does.Contain("id=\"al-cleanup-preview\""));
        Assert.That(razor, Does.Contain("id=\"al-cleanup-confirm\""));
        Assert.That(razor, Does.Contain("id=\"al-cleanup-run\""));
        Assert.That(razor, Does.Contain("id=\"al-cleanup-working\""));
        Assert.That(razor, Does.Contain("CLEANUP"));
        Assert.That(razor, Does.Contain("DONDEP"));
        Assert.That(razor, Does.Contain("<strong>Season:</strong>"));
        Assert.That(razor, Does.Not.Contain("Mùa:"));
        Assert.That(razor, Does.Contain("Dọn dẹp nhật ký lưu trữ cũ"));
    }

    [Test]
    public void InMemoryBackend_DoesNotClaimPostgresCleanupCapability()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        Assert.That(backend is IArchivedActivityCleanupBackend, Is.False);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
