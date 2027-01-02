// <copyright file="Batch119TopologyAndAdmissionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>Batch 119 Item 4 tests for <see cref="HostExtensions.GetAdmission"/>, <see cref="RealmAdmission"/>, and 4-realm topology.</summary>
[TestFixture]
internal sealed class Batch119TopologyAndAdmissionTests
{
    private static readonly string[] AllSeasons = ["s6", "s9", "arena", "classic"];

    /// <summary>Verifies <see cref="HostExtensions.GetAdmission"/> returns <c>null</c> by default and admits every realm.</summary>
    [Test]
    public void HostExtensionsDefaultGetAdmissionReturnsNullAndAllowsAllRealms()
    {
        var extensions = new HostExtensions();

        Assert.That(extensions.GetAdmission(), Is.Null);

        foreach (var season in AllSeasons)
        {
            var realm = new RealmProfile(season);
            var settings = extensions.GetServerSettings(realm);

            Assert.Multiple(() =>
            {
                Assert.That(settings.PortOffset, Is.EqualTo(realm.PortOffset));
                Assert.That(settings.ShouldStartGameServers, Is.True);
            });
        }
    }

    /// <summary>Verifies configured <see cref="RealmAdmission"/> enforces <c>hasSeasonNineData</c>, <c>previousRealms</c>, and <c>soleRealmWithCharacters</c> rules through <see cref="HostExtensions.GetServerSettings"/>.</summary>
    [Test]
    public void HostExtensionsConfiguredAdmissionEnforcesRealmAdmissionRules()
    {
        var allOn = new RealmSwitches(SeasonSix: true, SeasonNine: true, Arena: true, Classic: true);

        // Missing Season 9 data excludes s9 even when hub-linked.
        var missingS9Extensions = new ConfiguredHostExtensions(
            new RealmAdmission(allOn, isLinked: true, isGrandfathered: false, hasSeasonNineData: false));
        var s9Cancelled = Assert.Throws<StartupCancelledException>(
            () => missingS9Extensions.GetServerSettings(new RealmProfile("s9")));
        Assert.Multiple(() =>
        {
            Assert.That(s9Cancelled!.Message, Does.Contain("data is missing"));
            Assert.That(missingS9Extensions.GetServerSettings(new RealmProfile("s6")).ShouldStartGameServers, Is.True);
            Assert.That(missingS9Extensions.GetServerSettings(new RealmProfile("arena")).ShouldStartGameServers, Is.True);
            Assert.That(missingS9Extensions.GetServerSettings(new RealmProfile("classic")).ShouldStartGameServers, Is.True);
        });

        // Grandfathered unlinked host with previousRealms keeps only those previously run realms (and refuses arena).
        var previousExtensions = new ConfiguredHostExtensions(
            new RealmAdmission(
                allOn,
                isLinked: false,
                isGrandfathered: true,
                previousRealms: [RealmKind.SeasonNine, RealmKind.Classic]));
        Assert.Multiple(() =>
        {
            Assert.That(previousExtensions.GetServerSettings(new RealmProfile("s6")).ShouldStartGameServers, Is.False);
            Assert.That(previousExtensions.GetServerSettings(new RealmProfile("s9")).ShouldStartGameServers, Is.True);
            Assert.That(previousExtensions.GetServerSettings(new RealmProfile("classic")).ShouldStartGameServers, Is.True);
            var arenaEx = Assert.Throws<StartupCancelledException>(
                () => previousExtensions.GetServerSettings(new RealmProfile("arena")));
            Assert.That(arenaEx!.Message, Does.Contain("link to the hub"));
        });

        // Unlinked non-grandfathered host keeps only soleRealmWithCharacters.
        var soleExtensions = new ConfiguredHostExtensions(
            new RealmAdmission(
                allOn,
                isLinked: false,
                isGrandfathered: false,
                soleRealmWithCharacters: RealmKind.Classic));
        Assert.Multiple(() =>
        {
            Assert.That(soleExtensions.GetServerSettings(new RealmProfile("s6")).ShouldStartGameServers, Is.False);
            Assert.That(soleExtensions.GetServerSettings(new RealmProfile("classic")).ShouldStartGameServers, Is.True);
            Assert.Throws<StartupCancelledException>(() => soleExtensions.GetServerSettings(new RealmProfile("s9")));
            Assert.Throws<StartupCancelledException>(() => soleExtensions.GetServerSettings(new RealmProfile("arena")));
        });

        // A single-entry previousRealms list does not grant grandfathered multi-realm rights; falls through to soleRealmWithCharacters.
        var singlePreviousExtensions = new ConfiguredHostExtensions(
            new RealmAdmission(
                allOn,
                isLinked: false,
                isGrandfathered: true,
                previousRealms: [RealmKind.SeasonSix],
                soleRealmWithCharacters: RealmKind.SeasonNine));
        Assert.Multiple(() =>
        {
            Assert.That(singlePreviousExtensions.GetServerSettings(new RealmProfile("s6")).ShouldStartGameServers, Is.False);
            Assert.That(singlePreviousExtensions.GetServerSettings(new RealmProfile("s9")).ShouldStartGameServers, Is.True);
            Assert.Throws<StartupCancelledException>(() => singlePreviousExtensions.GetServerSettings(new RealmProfile("classic")));
            Assert.Throws<StartupCancelledException>(() => singlePreviousExtensions.GetServerSettings(new RealmProfile("arena")));
        });
    }

    /// <summary>Verifies the 4-realm topology (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) has non-overlapping ports and distinct databases and log paths.</summary>
    [Test]
    public void FourRealmTopologyHasDistinctPortsDatabasesAndLogPaths()
    {
        var profiles = AllSeasons.Select(s => new RealmProfile(s)).ToArray();

        var portOffsets = profiles.Select(p => p.PortOffset).ToArray();
        var adminPortOffsets = profiles.Select(p => p.AdminPortOffset).ToArray();
        var databaseNames = AllSeasons.Select(s => HnmoSeasonInstance.DatabaseNameFor(s)).ToArray();
        var profileDatabaseNames = profiles.Select(p => p.DatabaseName).ToArray();
        var logPaths = profiles.Select(p => p.GetLogPath()).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(portOffsets, Is.Unique);
            Assert.That(portOffsets, Is.EqualTo(new[] { 0, 100, 200, 300 }));
            Assert.That(adminPortOffsets, Is.Unique);
            Assert.That(adminPortOffsets, Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(databaseNames, Is.Unique);
            Assert.That(databaseNames, Is.EqualTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));
            Assert.That(profileDatabaseNames, Is.EqualTo(databaseNames));
            Assert.That(logPaths, Is.Unique);
            Assert.That(logPaths, Is.EqualTo(new[] { "logs/log.txt", "logs/log-s9.txt", "logs/log-arena.txt", "logs/log-classic.txt" }));
            Assert.That(profiles.Select(p => p.Kind), Is.EqualTo(new[] { RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena, RealmKind.Classic }));
            Assert.That(profiles.Select(p => p.IsSecondary), Is.EqualTo(new[] { false, true, true, true }));
        });
    }

    /// <summary>Verifies <see cref="RealmProfile.GetLogPath"/> suffixes backslash default paths for secondary realms and leaves custom paths unchanged.</summary>
    [Test]
    public void GetLogPathLeavesCustomPathsUnchangedAndHandlesBackslashes()
    {
        var primary = new RealmProfile("s6");
        var secondary = new RealmProfile("arena");

        Assert.Multiple(() =>
        {
            Assert.That(primary.GetLogPath(@"logs\log.txt"), Is.EqualTo(@"logs\log.txt"));
            Assert.That(secondary.GetLogPath(@"logs\log.txt"), Is.EqualTo(@"logs\log-arena.txt"));
            Assert.That(secondary.GetLogPath("logs/custom.txt"), Is.EqualTo("logs/custom.txt"));
        });
    }

    private sealed class ConfiguredHostExtensions(RealmAdmission admission) : HostExtensions
    {
        public override RealmAdmission GetAdmission() => admission;
    }
}
