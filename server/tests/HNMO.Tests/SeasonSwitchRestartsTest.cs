// <copyright file="SeasonSwitchRestartsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;

/// <summary>
/// Which seasons restart when others are switched on or off (<see cref="SeasonSwitchRestarts"/>), and that the pools of
/// the programs which then run always fit PostgreSQL's limit.
/// </summary>
[TestFixture]
public class SeasonSwitchRestartsTest
{
    private static readonly string[] Seasons = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];

    /// <summary>The connections of one program, and what all together may use.</summary>
    /// <param name="serverConnections">The server's limit.</param>
    /// <param name="budget">What all programs together may use.</param>
    /// <param name="largePrimary">Season 6.3 with large pools.</param>
    /// <param name="largeSecondary">Another season with large pools.</param>
    /// <param name="smallPrimary">Season 6.3 with small pools.</param>
    /// <param name="smallSecondary">Another season with small pools.</param>
    [TestCase(300, 247, 75, 80, 51, 55)]
    [TestCase(200, 164, 47, 50, 30, 32)]
    [TestCase(150, 123, 33, 35, 23, 25)]
    [TestCase(100, 81, 24, 26, 17, 19)]
    [TestCase(350, 297, 75, 80, 51, 55)]
    public void TheConnectionsOfAProgram(int serverConnections, int budget, int largePrimary, int largeSecondary, int smallPrimary, int smallSecondary)
    {
        Assert.Multiple(() =>
        {
            Assert.That(DatabaseConnectionLimits.ProgramsBudgetFor(serverConnections), Is.EqualTo(budget));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(primary: true, 3, serverConnections), Is.EqualTo(largePrimary));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(primary: false, 3, serverConnections), Is.EqualTo(largeSecondary));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(primary: true, 4, serverConnections), Is.EqualTo(smallPrimary));
            Assert.That(DatabaseConnectionLimits.ProgramConnectionsFor(primary: false, 4, serverConnections), Is.EqualTo(smallSecondary));
        });
    }

    /// <summary>The fourth season restarts two of the three with large pools; the third keeps them, Season 6.3 if it runs.</summary>
    /// <param name="fourth">The season which is switched on.</param>
    /// <param name="expected">The seasons which restart.</param>
    [TestCase("s6", "arena", "classic")]
    [TestCase("s9", "arena", "classic")]
    [TestCase("arena", "s9", "classic")]
    [TestCase("classic", "s9", "arena")]
    public void TheFourthSeasonRestartsTwo(string fourth, params string[] expected)
    {
        var running = Seasons.Where(s => s != fourth).ToDictionary(s => s, _ => 3);
        Assert.That(SeasonSwitchRestarts.Get(running, Seasons, 300), Is.EqualTo(expected));
    }

    /// <summary>With 350 connections the fourth season fits beside three with large pools.</summary>
    /// <param name="fourth">The season which is switched on.</param>
    [Test]
    public void NothingRestartsWhenTheDatabaseHasRoom([Values("s6", "s9", "arena", "classic")] string fourth)
        => Assert.That(SeasonSwitchRestarts.Get(Seasons.Where(s => s != fourth).ToDictionary(s => s, _ => 3), Seasons, 350), Is.Empty);

    /// <summary>Switching off never restarts a running season, whatever pools it has and also if the limit isn't known.</summary>
    /// <param name="off">The season which is switched off.</param>
    /// <param name="startedFor">The number of programs the others were started for.</param>
    /// <param name="limit">The limit; 0 for not known.</param>
    [Test]
    public void SwitchingOffRestartsNone(
        [Values("s6", "s9", "arena", "classic")] string off,
        [Values(1, 3, 4)] int startedFor,
        [Values(0, 100, 300)] int limit)
        => Assert.That(
            SeasonSwitchRestarts.Get(Seasons.ToDictionary(s => s, _ => startedFor), Seasons.Where(s => s != off).ToArray(), limit == 0 ? null : limit),
            Is.Empty);

    /// <summary>With mixed pools only as many restart as it takes.</summary>
    [Test]
    public void MixedPoolsRestartOnlyWhatDoesNotFit()
    {
        IReadOnlyList<string> Get(int six, int nine, int arena, int? limit = 300, params string[] keep)
            => SeasonSwitchRestarts.Get(new Dictionary<string, int> { ["s6"] = six, ["s9"] = nine, ["arena"] = arena, ["classic"] = 0 }, Seasons, limit, keep);

        Assert.Multiple(() =>
        {
            Assert.That(Get(4, 4, 4), Is.Empty, "all small");
            Assert.That(Get(3, 4, 4), Is.Empty, "one large fits: 75 + 3 x 55 = 240");
            Assert.That(Get(4, 3, 4), Is.Empty, "one large fits: 51 + 80 + 2 x 55 = 241");
            Assert.That(Get(3, 3, 4), Is.EqualTo(new[] { "s9" }), "two large don't: 75 + 80 + 2 x 55 = 265");
            Assert.That(Get(4, 3, 3), Is.EqualTo(new[] { "arena" }), "two large don't: 51 + 2 x 80 + 55 = 266");
            Assert.That(Get(3, 3, 3, null), Is.EqualTo(new[] { "s6", "s9", "arena" }), "limit not known: the safe way");
            Assert.That(Get(3, 4, 3, null), Is.EqualTo(new[] { "s6", "arena" }), "limit not known, one small already");
            Assert.That(Get(3, 3, 3, 300, "arena"), Is.EqualTo(new[] { "s6", "s9" }), "Arena can't restart, so the others make room");
            Assert.That(Get(0, 3, 3), Is.EqualTo(new[] { "arena" }), "two start at once: 51 + 80 + 2 x 55");
        });
    }

    /// <summary>With a Shared Host two seasons keep large pools, the third starts with small ones, and the fourth restarts both large ones.</summary>
    /// <param name="limit">The server's limit.</param>
    [TestCase(300)]
    [TestCase(200)]
    [TestCase(150)]
    public void WithASharedHostEveryOrderFits(int limit)
    {
        foreach (var order in Orders(Seasons))
        {
            var name = string.Join(", ", order);
            var running = new Dictionary<string, int>();
            foreach (var season in order)
            {
                var on = running.Keys.Append(season).ToArray();
                var restarts = SeasonSwitchRestarts.Get(running, on, limit, sharedHost: true);
                if (limit == 300)
                {
                    Assert.That(restarts, on.Length < 4 ? Is.Empty : Is.EquivalentTo(running.Where(s => s.Value < 4).Select(s => s.Key)), name);
                }

                foreach (var restart in restarts)
                {
                    running.Remove(restart);
                }

                foreach (var (key, count) in SeasonSwitchRestarts.PlanStarts(running, [.. restarts, season], limit))
                {
                    running[key] = count;
                }

                AssertFitsWithSharedHost(running, limit, name);
                if (limit == 300)
                {
                    Assert.That(running.Count(s => s.Value >= 4), Is.EqualTo(running.Count switch { < 3 => 0, 3 => 1, _ => 4 }), name);
                }
            }
        }
    }

    /// <summary>When seasons start together, the small pools go to the Arena first, then Classic, Season 9 and last Season 6.3.</summary>
    /// <param name="off">The season which stays off.</param>
    /// <param name="small">The season which gets small pools.</param>
    [TestCase("s6", "arena")]
    [TestCase("s9", "arena")]
    [TestCase("arena", "classic")]
    [TestCase("classic", "arena")]
    public void ThreeSeasonsTogetherHaveOneWithSmallPools(string off, string small)
    {
        var none = new Dictionary<string, int>();
        foreach (var starting in Orders(Seasons).Select(o => o.Where(s => s != off).ToArray()))
        {
            var plan = SeasonSwitchRestarts.PlanStarts(none, starting, 300);
            Assert.That(plan.Where(s => s.Value >= 4).Select(s => s.Key), Is.EqualTo(new[] { small }), string.Join(", ", starting));
        }

        Assert.Multiple(() =>
        {
            Assert.That(SeasonSwitchRestarts.PlanStarts(none, Seasons, 300).Values, Is.All.GreaterThanOrEqualTo(4), "all four are small");
            Assert.That(SeasonSwitchRestarts.PlanStarts(none, Seasons.Where(s => s != off).ToArray(), null).Values, Is.All.GreaterThanOrEqualTo(4), "limit not known: the safe way");
            Assert.That(SeasonSwitchRestarts.PlanStarts(none, Seasons.Where(s => s != off).Take(2).ToArray(), 300).Values, Is.All.LessThan(4), "two are large");
        });
    }

    /// <summary>The numbers of the Shared Host: 27 connections, 242 with three seasons and 247 with four.</summary>
    [Test]
    public void TheConnectionsOfTheSharedHost()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DatabaseConnectionLimits.SharedHostConnectionsFor(300), Is.EqualTo(27));
            Assert.That(TotalWithSharedHost(new Dictionary<string, int> { ["s6"] = 3, ["s9"] = 3, ["arena"] = 4 }, 300), Is.EqualTo(242));
            Assert.That(TotalWithSharedHost(Seasons.ToDictionary(s => s, _ => 5), 300), Is.EqualTo(247));
        });
    }

    private static int TotalWithSharedHost(IReadOnlyDictionary<string, int> running, int limit)
        => DatabaseConnectionLimits.SharedHostConnectionsFor(limit) + running.Values.Sum(count => DatabaseConnectionLimits.ProgramConnectionsFor(primary: false, count, limit));

    private static void AssertFitsWithSharedHost(IReadOnlyDictionary<string, int> running, int limit, string name)
        => Assert.That(TotalWithSharedHost(running, limit), Is.LessThanOrEqualTo(DatabaseConnectionLimits.ProgramsBudgetFor(limit)), name);

    /// <summary>
    /// All 24 orders of switching the seasons on, and after that every season off and on again twice: the programs always
    /// fit, and once one of them is off, switching it on again restarts none at the launcher's own limit.
    /// </summary>
    /// <param name="limit">The server's limit.</param>
    [TestCase(300)]
    [TestCase(200)]
    [TestCase(150)]
    [TestCase(100)]
    public void EveryOrderFits(int limit)
    {
        foreach (var order in Orders(Seasons))
        {
            var name = string.Join(", ", order);
            var running = new Dictionary<string, int>();
            foreach (var season in order)
            {
                var restarts = SwitchOn(running, season, limit, name);
                Assert.That(restarts, running.Count < 4 ? Is.Empty : Is.Not.Empty, name);
            }

            foreach (var season in order.Concat(order))
            {
                running.Remove(season);
                Assert.That(SeasonSwitchRestarts.Get(running, running.Keys, limit), Is.Empty, $"{name}: {season} off");
                Assert.That(SwitchOn(running, season, limit, name), Is.Empty, $"{name}: {season} on again");
            }
        }
    }

    /// <summary>Any mix of switches, and of single restarts which give a program the pools for the programs running then, fits.</summary>
    /// <param name="limit">The server's limit.</param>
    [TestCase(300)]
    [TestCase(200)]
    [TestCase(150)]
    [TestCase(100)]
    public void AnySequenceFits(int limit)
    {
        var random = new Random(420);
        var running = new Dictionary<string, int>();
        for (var step = 0; step < 5000; step++)
        {
            var season = Seasons[random.Next(Seasons.Length)];
            if (!running.ContainsKey(season))
            {
                SwitchOn(running, season, limit, $"step {step}");
            }
            else if (random.Next(2) == 0)
            {
                running.Remove(season);
            }
            else
            {
                running[season] = running.Count;
                AssertFits(running, limit, $"step {step}");
            }
        }
    }

    /// <summary>
    /// The plans know the four seasons of today only: a further one is neither counted nor given the small pools, so six
    /// programs are planned with more connections than PostgreSQL has. This documents what has to change for a fifth season.
    /// </summary>
    [Test]
    public void SeasonsThePlansDoNotKnowAreLeftOut()
    {
        string[] known = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        string[] unknown = ["fifth", "sixth"];
        const int limit = DatabaseConnectionLimits.ServerMaxConnections;

        var plan = SeasonSwitchRestarts.PlanStarts(new Dictionary<string, int>(), [.. known, .. unknown], limit);
        var total = DatabaseConnectionLimits.SharedHostConnectionsFor(limit) + plan.Values.Sum(count => DatabaseConnectionLimits.ProgramConnectionsFor(primary: false, count, limit));
        var restarts = SeasonSwitchRestarts.Get(known[..3].ToDictionary(s => s, _ => 3), [.. known[..3], .. unknown], limit);

        Assert.Multiple(() =>
        {
            Assert.That(known.Select(s => DatabaseConnectionLimits.IsCompactForProgramCount(plan[s])), Is.All.True);
            Assert.That(unknown.Select(s => DatabaseConnectionLimits.IsCompactForProgramCount(plan[s])), Is.All.False);
            Assert.That(total, Is.EqualTo(407).And.GreaterThan(limit));
            Assert.That(restarts, Is.Empty);
        });
    }

    private static IReadOnlyList<string> SwitchOn(Dictionary<string, int> running, string season, int limit, string name)
    {
        var restarts = SeasonSwitchRestarts.Get(running, [.. running.Keys, season], limit);
        running[season] = 0;
        foreach (var started in restarts.Append(season))
        {
            running[started] = running.Count;
        }

        AssertFits(running, limit, name);
        return restarts;
    }

    private static void AssertFits(Dictionary<string, int> running, int limit, string name)
        => Assert.That(
            running.Sum(r => DatabaseConnectionLimits.ProgramConnectionsFor(r.Key == HnmoSeasonInstance.SeasonSix, r.Value, limit)),
            Is.LessThanOrEqualTo(DatabaseConnectionLimits.ProgramsBudgetFor(limit)),
            $"{name}: {string.Join(", ", running)}");

    private static IEnumerable<string[]> Orders(string[] seasons)
        => seasons.Length == 0 ? [[]] : seasons.SelectMany(s => Orders(seasons.Where(o => o != s).ToArray()).Select(rest => (string[])[s, .. rest]));
}
