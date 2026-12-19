// <copyright file="HnmoSeasonInstanceTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Seasons;

using System.IO;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// A Season 9 server program runs next to Season 6.3's with its own database, ports and save files
/// (<see cref="HnmoSeasonInstance"/>); Season 6.3 keeps everything as it is.
/// </summary>
[TestFixture]
public class HnmoSeasonInstanceTest
{
    /// <summary>Canonical keys ("s6", "s9", "arena", "classic") and empty/null map cleanly; unknown values throw.</summary>
    /// <param name="value">The environment variable's value.</param>
    /// <param name="expected">The season.</param>
    [TestCase(null, "s6")]
    [TestCase("", "s6")]
    [TestCase("  ", "s6")]
    [TestCase("s6", "s6")]
    [TestCase("S6", "s6")]
    [TestCase("S9", "s9")]
    [TestCase(" s9 ", "s9")]
    [TestCase("arena", "arena")]
    [TestCase(" ARENA ", "arena")]
    [TestCase("classic", "classic")]
    [TestCase(" CLASSIC ", "classic")]
    public void ReadsTheSeason(string? value, string expected)
    {
        Assert.That(HnmoSeasonInstance.Parse(value), Is.EqualTo(expected));
    }

    /// <summary>Unknown non-empty season keys such as <c>season9</c> or <c>unknown</c> fail closed instead of mapping to Season 6.3.</summary>
    /// <param name="value">An unsupported non-empty season value.</param>
    [TestCase("season9")]
    [TestCase("unknown")]
    public void UnknownNonEmptySeasonFailsClosed(string value)
    {
        Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.Parse(value));
    }

    /// <summary>Season 6.3 keeps its database, ports and files; Season 9 gets its own.</summary>
    [Test]
    public void SeasonSixKeepsEverythingAsItIs()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6", "hnmo"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("s6"), Is.Zero);
            var file = Path.Combine("save", "hnmo-state.json");
            Assert.That(HnmoSeasonInstance.SaveFileFor("s6", file), Is.EqualTo(file));
        });
    }

    /// <summary>Season 9's database, ports and files never meet Season 6.3's.</summary>
    [Test]
    public void SeasonNineHasItsOwnDatabasePortsAndFiles()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s9", "hnmo"), Is.EqualTo("hnmo_s9"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s9", "hnmo_s9"), Is.EqualTo("hnmo_s9"), "never twice");
            Assert.That(HnmoSeasonInstance.PortOffsetFor("s9"), Is.EqualTo(100));
            var file = Path.Combine("x", "save", "hnmo-state.json");
            var moved = HnmoSeasonInstance.SaveFileFor("s9", file);
            Assert.That(moved, Is.EqualTo(Path.Combine("x", "save", "s9", "hnmo-state.json")));
            Assert.That(HnmoSeasonInstance.SaveFileFor("s9", moved), Is.EqualTo(moved), "never twice");
        });
    }

    /// <summary>Season 9's connection string names its database and keeps the rest.</summary>
    [Test]
    public void SeasonNineConnectsToItsOwnDatabase()
    {
        const string seasonSix = "Server=localhost;Port=55432;User Id=postgres;Password=admin;Database=hnmo;Command Timeout=120;";
        Assert.That(ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString("s6", seasonSix), Is.EqualTo(seasonSix));
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString("s9", seasonSix));
        Assert.Multiple(() =>
        {
            Assert.That(builder.Database, Is.EqualTo("hnmo_s9"));
            Assert.That(builder.Port, Is.EqualTo(55432));
            Assert.That(builder.Username, Is.EqualTo("postgres"));
            Assert.That(builder.Password, Is.EqualTo("admin"));
            Assert.That(builder.CommandTimeout, Is.EqualTo(120));
        });
    }

    /// <summary>
    /// The Arena has its own database, ports 200 higher and its own save folder, and shares Season 6.3's accounts.
    /// </summary>
    [Test]
    public void TheArenaHasItsOwnDatabasePortsAndFiles()
    {
        var file = Path.Combine("x", "save", "hnmo-state.json");
        var moved = HnmoSeasonInstance.SaveFileFor("arena", file);
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("arena", "hnmo"), Is.EqualTo("hnmo_arena"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("arena", "hnmo_arena"), Is.EqualTo("hnmo_arena"), "never twice");
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_arena"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_s9"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("arena"), Is.EqualTo(200));
            Assert.That(moved, Is.EqualTo(Path.Combine("x", "save", "arena", "hnmo-state.json")));
            Assert.That(HnmoSeasonInstance.SaveFileFor("arena", moved), Is.EqualTo(moved), "never twice");
            Assert.That(new Npgsql.NpgsqlConnectionStringBuilder(ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString("arena", "Server=localhost;Port=55432;User Id=postgres;Password=admin;Database=hnmo;")).Database, Is.EqualTo("hnmo_arena"));
        });
    }

    /// <summary>
    /// Classic 0.97d has its own isolated database (_classic), ports +300 (admin +3), and save folder,
    /// while sharing Season 6.3's central accounts and coins, and HostSettings.ClassicEnabled defaults to false.
    /// </summary>
    [Test]
    public void ClassicHasItsOwnDatabasePortsAndFilesAndDefaultsDisabled()
    {
        var file = Path.Combine("x", "save", "hnmo-state.json");
        var moved = HnmoSeasonInstance.SaveFileFor(HnmoSeasonInstance.Classic, file);
        var defaultSettings = new HostSettings();
        Assert.Multiple(() =>
        {
            Assert.That(defaultSettings.ClassicEnabled, Is.False, "existing single-server setups keep identical defaults");
            Assert.That(HnmoSeasonInstance.IsEnabled(defaultSettings, HnmoSeasonInstance.Classic), Is.False);
            Assert.That(HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, "hnmo"), Is.EqualTo("hnmo_classic"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, "hnmo_classic"), Is.EqualTo("hnmo_classic"), "never twice");
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_classic"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(300));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(3));
            Assert.That(moved, Is.EqualTo(Path.Combine("x", "save", "classic", "hnmo-state.json")));
            Assert.That(HnmoSeasonInstance.SaveFileFor(HnmoSeasonInstance.Classic, moved), Is.EqualTo(moved), "never twice");
            Assert.That(
                new Npgsql.NpgsqlConnectionStringBuilder(
                    ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString(
                        HnmoSeasonInstance.Classic,
                        "Server=localhost;Port=55432;User Id=postgres;Password=admin;Database=hnmo;")).Database,
                Is.EqualTo("hnmo_classic"));
        });
    }

    /// <summary>
    /// Verifies <see cref="HnmoSeasonInstance.IsEnabled"/> reads <see cref="HostSettings.SeasonSixEnabled"/>,
    /// exposes <see cref="HnmoSeasonInstance.SupportsClassicStandalone"/> == <see langword="true"/>, and resolves Classic-only primary season cleanly.
    /// </summary>
    [Test]
    public void SeasonSixIsEnabledReadsHostSettingsAndPrimarySeasonResolvesClassicOnly()
    {
        var classicOnly = new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.IsEnabled(classicOnly, HnmoSeasonInstance.SeasonSix), Is.False);
            Assert.That(HnmoSeasonInstance.SupportsClassicStandalone, Is.True);
            var primaryMethod = typeof(HnmoSeasonInstance).GetMethod("GetPrimarySeason", [typeof(HostSettings)]);
            Assert.That(primaryMethod?.Invoke(null, [classicOnly]), Is.EqualTo(HnmoSeasonInstance.Classic));
        });
    }
}
