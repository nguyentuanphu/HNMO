// <copyright file="HostFeatureSourceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Startup;
using HNMO.Web.AdminPanel.Operations;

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
        GrandfatherSealStore.StoreDirectoryOverrideForTests = Path.Combine(this._folder, "seals");
        LicensedPlayerLimit.Maximum = LicensedPlayerLimit.DefaultMaximum;
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = null;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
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

        foreach (var route in HostFeatureMap.Routes.Where(route => !new HostFeatureRules(false, null, Now).IsAllowed(route.Value)).Select(route => route.Key).Concat(["bank-topups", "vip", "stripe", "cash-shop-catalog", "market", "escrow-contracts", "brand", "accounts/1/cash-shop"]))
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

    /// <summary>Each function which every host has can be switched off by the Hub, too: its page closes and its operations are refused.</summary>
    /// <param name="key">The function.</param>
    /// <param name="route">Its page.</param>
    /// <param name="operation">Its operation.</param>
    [TestCase(HostFeatureKeys.Rates, "rate-tuning", "rates_set")]
    [TestCase(HostFeatureKeys.OwnEvents, "events", "events_start")]
    [TestCase(HostFeatureKeys.OwnEvents, "events", "events_schedule")]
    [TestCase(HostFeatureKeys.Gifts, "gift-box", "gift_box_send")]
    [TestCase(HostFeatureKeys.Gifts, "gift-codes", "gift_code_save")]
    [TestCase(HostFeatureKeys.CastleSiege, "castle-siege", null)]
    [TestCase(HostFeatureKeys.AdminTeam, null, "gm_manager_assign")]
    public void ASwitchOfTheHubClosesTheFunction(string key, string? route, string? operation)
    {
        var off = new HostFeatureSwitches(new Dictionary<string, bool> { [key] = false });
        foreach (var isOff in new[] { false, true })
        {
            HostFeatureSource.Use(now => new HostFeatureRules(true, null, now, hostSwitches: isOff ? off : null));

            Assert.That(route is null || HubFeatureGate.Default.IsRouteAllowed(route) == !isOff, Is.True, $"{route} {isOff}");
            Assert.That(operation is null || HubFeatureGate.Default.IsOperationAllowed(operation) == !isOff, Is.True, $"{operation} {isOff}");
        }
    }

    /// <summary>An operation of a closed function is refused also when it's called without its page.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnOperationOfAClosedFunctionIsRefusedAsync()
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("id", "test-admin", "panel", [AdminRoles.Administrator]));
        var executor = new AdminOperationExecutor(caller.Object, new Mock<IAdminAuditRepository>().Object, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings { IsDemo = false });
        var calls = 0;

        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        var refusal = Assert.ThrowsAsync<AdminOperationException>(async () => await RunAsync().ConfigureAwait(false));
        Assert.That(refusal!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        Assert.That(refusal.Message, Does.Contain(HostFeatureKeys.GameDataEditing));
        Assert.That(calls, Is.Zero);

        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));
        await RunAsync().ConfigureAwait(false);
        Assert.That(calls, Is.EqualTo(1));

        async ValueTask<int> RunAsync()
            => await executor.ExecuteAsync(AdminRoles.Administrator, "drops_update", new { }, _ => ValueTask.FromResult(++calls), CancellationToken.None).ConfigureAwait(false);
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

        DeleteFileWithRetry(DeveloperHub.StateFile!);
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

        DeleteFileWithRetry(DeveloperHub.StateFile!);
        LicenceHighWaterStore.ClearReadCache();
        DeveloperHub.NoteHostRulesStart(Now.AddDays(60), wasInUse: true);

        Assert.That(DeveloperHub.EvaluateHostRules(Now.AddDays(60)).IsNoticeTime, Is.False);
    }

    private static void DeleteFileWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Delete(path);
                break;
            }
            catch (Exception ex) when (attempt < 11 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(10 * (attempt + 1));
            }
        }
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

    /// <summary>
    /// A server whose database is on another computer has no database files here. The record of its earlier start shows that it
    /// isn't new: it keeps its days of notice.
    /// </summary>
    /// <param name="hadSeasons">Whether the record names seasons with characters.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ServerInUseWithADatabaseElsewhereIsKnownByItsRecord(bool hadSeasons)
    {
        GrandfatherSealStore.EvaluateOrRecordFirstStart(this._folder, _ => hadSeasons ? [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine] : []);

        var state = new DeveloperHubState();
        var now = DateTimeOffset.UtcNow;
        Assert.That(HostRulesStart.WasInUse(this._folder, state, now), Is.EqualTo(hadSeasons), "the first start");
        Assert.That(HostRulesStart.WasInUse(this._folder, state, now.AddDays(3)), Is.True, "a later start");
    }
}
