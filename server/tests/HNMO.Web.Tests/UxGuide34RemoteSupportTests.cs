// <copyright file="UxGuide34RemoteSupportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-34: Verifies Hub Remote-Support Consent UI default-off state, opt-in validation, instant revoke, EN/VI parity, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide34RemoteSupportTests
{
    [Test]
    public void ConsentLifecycle_IsDefaultOff_ValidatesBounds_AndRevokesImmediately()
    {
        var def = RemoteSupportConsentCard.ConsentState.DefaultOff;
        Assert.That(def.IsEnabled, Is.False);
        Assert.That(def.ExpiresAtUtc, Is.Null);

        var now = new DateTimeOffset(2026, 12, 30, 6, 0, 0, TimeSpan.Zero);

        var invalidZero = RemoteSupportConsentCard.TryEnable(0, now, isVi: false);
        Assert.That(invalidZero.Ok, Is.False);
        Assert.That(invalidZero.State.IsEnabled, Is.False);
        Assert.That(invalidZero.Error, Is.Not.Null.And.Not.Empty);

        var invalidTooLong = RemoteSupportConsentCard.TryEnable(241, now, isVi: true);
        Assert.That(invalidTooLong.Ok, Is.False);
        Assert.That(invalidTooLong.Error, Is.Not.Null.And.Not.Empty);

        var enabled = RemoteSupportConsentCard.TryEnable(60, now, isVi: false);
        Assert.That(enabled.Ok, Is.True);
        Assert.That(enabled.State.IsEnabled, Is.True);
        Assert.That(enabled.State.ExpiresAtUtc, Is.EqualTo(now.AddMinutes(60)));
        Assert.That(RemoteSupportConsentCard.FormatRemaining(enabled.State.ExpiresAtUtc!.Value, now, isVi: false), Does.Contain("60"));
        Assert.That(RemoteSupportConsentCard.FormatRemaining(enabled.State.ExpiresAtUtc!.Value, now, isVi: true), Does.Contain("60"));

        var revoked = RemoteSupportConsentCard.Revoke();
        Assert.That(revoked.IsEnabled, Is.False);
        Assert.That(revoked.ExpiresAtUtc, Is.Null);
    }

    [Test]
    public void ScopesNavAndHygiene_AreBilingualValidAndClean()
    {
        Assert.That(AdminNavCatalog.FindByRoute("remote-support"), Is.Not.Null);

        var scopes = RemoteSupportConsentCard.AllowedScopes;
        Assert.That(scopes, Has.Count.EqualTo(3));
        foreach (var s in scopes)
        {
            Assert.That(s.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(s.DescriptionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.DescriptionVi, Is.Not.Null.And.Not.Empty);
        }

        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        foreach (var rel in new[]
        {
            Path.Combine("server", "src", "Web", "AdminPanel", "Components", "Dashboard", "RemoteSupportConsentCard.razor"),
            Path.Combine("server", "src", "Web", "AdminPanel", "Pages", "RemoteSupport.razor"),
        })
        {
            var fullPath = Path.Combine(repoRoot, rel);
            Assert.That(File.Exists(fullPath), Is.True, $"Expected {fullPath} to exist.");
            var content = File.ReadAllText(fullPath);
            Assert.That(content, Does.Not.Contain(("github" + ".com")));
            Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
            Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
            Assert.That(content, Does.Contain("<InfoTip"));
        }
    }
}
