// <copyright file="SavedHostRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>Tests for the functions of a host as the launcher reads them from the save folder.</summary>
[TestFixture]
[NonParallelizable]
public class SavedHostRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    private string _folder = string.Empty;

    /// <summary>Gives every test its own save folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-saved-rules-").FullName;
        SavedHostRules.Forget();
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        SavedHostRules.LinkStatusForTests = null;
        SavedHostRules.Forget();
        Directory.Delete(this._folder, true);
    }

    /// <summary>Without a linked account the functions close when the notice is over, not before.</summary>
    /// <param name="daysAgo">How long ago the notice started; <c>null</c> = no start is noted.</param>
    /// <param name="isAllowed">Whether the function is open.</param>
    [TestCase(null, true)]
    [TestCase(0, true)]
    [TestCase(13, true)]
    [TestCase(14, false)]
    [TestCase(400, false)]
    public void AnOfflineHostKeepsItsFunctionsUntilTheNoticeIsOver(int? daysAgo, bool isAllowed)
    {
        this.StartNotice(daysAgo);
        SavedHostRules.LinkStatusForTests = _ => Status(false, "Not linked");

        Assert.Multiple(() =>
        {
            foreach (var key in new[] { HostFeatureKeys.PublicWebAddress, HostFeatureKeys.OwnDomain, HostFeatureKeys.OpenPorts, HostFeatureKeys.RemoteAdminPanel, HostFeatureKeys.OwnBrand })
            {
                Assert.That(SavedHostRules.IsAllowed(key, this._folder, Now), Is.EqualTo(isAllowed), key);
            }

            Assert.That(SavedHostRules.IsAllowed(HostFeatureKeys.Tailscale, this._folder, Now), Is.True);
            Assert.That(SavedHostRules.IsAllowed(HostFeatureKeys.PhonePlay, this._folder, Now), Is.True);
        });
    }

    /// <summary>A linked host has them all, with the notice long over.</summary>
    [Test]
    public void ALinkedHostHasThemAll()
    {
        this.StartNotice(400);
        SavedHostRules.LinkStatusForTests = _ => Status(true, "Linked");
        Assert.That(HostFeatureRules.All.Where(f => !SavedHostRules.IsAllowed(f.Key, this._folder, Now)), Is.Empty);
    }

    /// <summary>
    /// While another program holds the file, the last answer counts. A linked host would otherwise lose its public address
    /// for a moment, and an offline one would get it.
    /// </summary>
    /// <param name="wasLinked">Whether an account was linked before.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AStateWhichCannotBeReadChangesNothing(bool wasLinked)
    {
        this.StartNotice(400);
        SavedHostRules.LinkStatusForTests = _ => Status(wasLinked, "x");
        _ = SavedHostRules.IsAllowed(HostFeatureKeys.PublicWebAddress, this._folder, Now);

        SavedHostRules.LinkStatusForTests = _ => Status(false, HostAccountLinkStore.UnreadableReason);
        Assert.That(SavedHostRules.IsAllowed(HostFeatureKeys.PublicWebAddress, this._folder, Now), Is.EqualTo(wasLinked));
    }

    /// <summary>Every launcher feature which belongs to a function closes with it, and an unrelated one stays.</summary>
    [Test]
    public void TheLaunchersFeaturesCloseWithTheirFunction()
    {
        this.StartNotice(14);
        SavedHostRules.LinkStatusForTests = _ => Status(false, "Not linked");
        Assert.Multiple(() =>
        {
            Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", this._folder, nowUtc: Now), Is.False);
            Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", this._folder, nowUtc: Now), Is.False);
            Assert.That(BridgeRuntimeFeaturePolicy.IsFeatureAllowed("enterprise-security:shield", this._folder, nowUtc: Now), Is.True);
            Assert.That(BridgeRuntimeFeaturePolicy.IsRealmAllowed("classic", this._folder, Now), Is.True);
        });
    }

    private static HostHubLinkStatus Status(bool isLinked, string reason) => new(isLinked, null, null, [], null, reason);

    private void StartNotice(int? daysAgo)
    {
        if (daysAgo is { } days)
        {
            File.WriteAllText(
                Path.Combine(this._folder, HubFolderLimits.StateFileName),
                $$"""{"{{HostRulesNotice.StatePropertyName}}":"{{Now.AddDays(-days).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}"}""");
        }
    }
}
