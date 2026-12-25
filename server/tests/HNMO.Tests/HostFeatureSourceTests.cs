// <copyright file="HostFeatureSourceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Startup;

/// <summary>Tests for the functions of a host without a linked account in the running server.</summary>
[TestFixture]
[NonParallelizable]
public class HostFeatureSourceTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    private string _folder = string.Empty;
    private string? _stateFile;
    private string _folderCode = string.Empty;

    /// <summary>Gives every test its own save folder and record folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-host-rules-").FullName;
        (this._stateFile, this._folderCode) = (DeveloperHub.StateFile, DeveloperHub.FolderCode);
        DeveloperHub.StateFile = Path.Combine(this._folder, "developer-hub.json");
        DeveloperHub.FolderCode = "TESTFOLDER";
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._folder, "records");
        LicenceHighWaterStore.ClearReadCache();
        LicensedPlayerLimit.Maximum = LicensedPlayerLimit.DefaultMaximum;
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = null;
        LicenceHighWaterStore.ClearReadCache();
        (DeveloperHub.StateFile, DeveloperHub.FolderCode) = (this._stateFile, this._folderCode);
        Directory.Delete(this._folder, true);
    }

    /// <summary>Without a source (tests, the demo) nothing is held back.</summary>
    [Test]
    public void NothingIsHeldBackWithoutASource()
    {
        Assert.That(HostFeatureSource.Current(), Is.Null);
        Assert.That(HubFeatureGate.Default.IsRouteAllowed("item-definitions"), Is.True);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));
    }

    /// <summary>A new host without a linked account: pages, features and the player limit.</summary>
    [Test]
    public void OfflineHostHasClosedPagesAndThreePlaces()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        var gate = HubFeatureGate.Default;

        foreach (var route in HostFeatureMap.Routes.Keys.Concat(["bank-topups", "vip", "stripe", "cash-shop-catalog", "market", "escrow-contracts", "brand", "accounts/1/cash-shop"]))
        {
            Assert.That(gate.ResolveRouteFeatureId(route), Does.StartWith(HostFeatureSource.IdPrefix), route);
        }

        foreach (var route in new[] { string.Empty, "servers", "rate-tuning", "bots", "gift-box", "gift-codes", "castle-siege", "team", "users", "bans", "updates", "db-log-retention", "server-plan", "anti-cheat", "banned-words", "account-safety", "host-profile" })
        {
            Assert.That(gate.IsRouteAllowed(route), Is.True, route);
        }

        Assert.That(gate.IsFeatureAllowed("ultimate-autoplay:offlevel"), Is.False);
        Assert.That(gate.IsFeatureAllowed("enterprise-security:anti-cheat"), Is.True);
        Assert.That(gate.IsFeatureAllowed("enterprise-security:duplicate-freeze"), Is.True);
        Assert.That(gate.IsOperationAllowed("drops_update"), Is.False);
        Assert.That(gate.IsOperationAllowed("vip_grant"), Is.False);
        Assert.That(gate.IsOperationAllowed("rates_set"), Is.True);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(3));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(3));
    }

    /// <summary>With a linked account the places come back without a restart.</summary>
    [Test]
    public void LinkingGivesThePlacesBack()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(3));

        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        Assert.That(HubFeatureGate.Default.IsRouteAllowed("item-definitions"), Is.True);
    }

    /// <summary>Every key the map names exists, and every page and feature it names is a real one.</summary>
    [Test]
    public void TheMapNamesOnlyKnownKeysAndFeatures()
    {
        var known = HostFeatureRules.All.Select(f => f.Key).ToHashSet();
        Assert.That(HostFeatureMap.Features.Values.Concat(HostFeatureMap.Routes.Values).Concat(HostFeatureMap.Operations.Values).Where(k => !known.Contains(k)), Is.Empty);
        Assert.That(HostFeatureMap.Features.Keys.Except(FeatureGateCatalog.AllSubFeatureIds), Is.Empty);
    }

    /// <summary>A server in use has 14 days, and removing the state file doesn't start them again.</summary>
    [Test]
    public void NoticeTimeSurvivesALostStateFile()
    {
        DeveloperHub.NoteHostRulesStart(Now, wasInUse: true);
        Assert.That(DeveloperHub.HostRulesNoticeEndsUtc(), Is.EqualTo(Now.AddDays(14)));

        File.Delete(DeveloperHub.StateFile!);
        LicenceHighWaterStore.ClearReadCache();
        DeveloperHub.NoteHostRulesStart(Now.AddDays(10), wasInUse: true);

        Assert.That(DeveloperHub.HostRulesNoticeEndsUtc(), Is.EqualTo(Now.AddDays(14)));
        Assert.That(DeveloperHub.EvaluateHostRules(Now.AddDays(13)).IsNoticeTime, Is.True);
        Assert.That(DeveloperHub.EvaluateHostRules(Now.AddDays(14)).IsNoticeTime, Is.False);
    }

    /// <summary>A new server has no notice time, also when its state file is lost much later.</summary>
    [Test]
    public void NewServerHasNoNoticeTime()
    {
        DeveloperHub.NoteHostRulesStart(Now, wasInUse: false);
        Assert.That(DeveloperHub.EvaluateHostRules(Now).IsNoticeTime, Is.False);

        File.Delete(DeveloperHub.StateFile!);
        LicenceHighWaterStore.ClearReadCache();
        DeveloperHub.NoteHostRulesStart(Now.AddDays(60), wasInUse: true);

        Assert.That(DeveloperHub.EvaluateHostRules(Now.AddDays(60)).IsNoticeTime, Is.False);
    }

    /// <summary>A server counts as in use by the age of its database.</summary>
    [Test]
    public void ServerInUseIsKnownByItsDatabase()
    {
        var state = new DeveloperHubState();
        Assert.That(HostRulesStart.WasInUse(this._folder, state, Now), Is.False);

        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(this._folder, "database")).FullName, "PG_VERSION");
        File.WriteAllText(file, "16");
        File.SetLastWriteTimeUtc(file, Now.UtcDateTime.AddMinutes(-3));
        Assert.That(HostRulesStart.WasInUse(this._folder, state, Now), Is.False);

        File.SetLastWriteTimeUtc(file, Now.UtcDateTime.AddDays(-3));
        Assert.That(HostRulesStart.WasInUse(this._folder, state, Now), Is.True);
    }
}
