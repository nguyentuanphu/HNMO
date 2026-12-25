// Unit tests for the databases the launcher makes before it starts a season's game server program.
using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class GameLauncherDatabaseTests
{
    // A fresh save folder has only "hnmo"; Season 9 and the Arena get their own databases made before they start,
    // the same names their server programs open (HnmoSeasonInstance.DatabaseNameFor).
    [TestCase(HnmoSeasonInstance.SeasonSix, "hnmo")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "hnmo_s9")]
    [TestCase(HnmoSeasonInstance.Arena, "hnmo_arena")]
    [TestCase(HnmoSeasonInstance.Classic, "hnmo_classic")]
    public void EachSeasonGetsTheDatabaseItsServerOpens(string season, string expected)
    {
        Assert.That(GameLauncher.SeasonDatabaseName(season), Is.EqualTo(expected));
        Assert.That(GameLauncher.SeasonDatabaseName(season), Is.EqualTo(HnmoSeasonInstance.DatabaseNameFor(season, "hnmo")));
    }
}
