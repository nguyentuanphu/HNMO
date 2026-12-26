// <copyright file="BotTestWorldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Bots;

using System.Reflection;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging;

/// <summary>
/// What keeps a bot test run apart from the servers with players: who may use it, which plug-ins work in it, its clock and
/// its list of problems.
/// </summary>
[TestFixture]
public class BotTestWorldTests
{
    /// <summary>Only a valid signed policy which names the function switches it on.</summary>
    /// <param name="status">The status of the policy.</param>
    /// <param name="isVerified">Whether its signature is right.</param>
    /// <param name="enabled">The function it names.</param>
    /// <param name="expected">Whether the host may.</param>
    [TestCase(FeaturePolicyStatus.Missing, false, null, false)]
    [TestCase(FeaturePolicyStatus.Valid, true, null, false)]
    [TestCase(FeaturePolicyStatus.Valid, true, "scale-bots", false)]
    [TestCase(FeaturePolicyStatus.Valid, true, "scale-bots:ai-bots", false)]
    [TestCase(FeaturePolicyStatus.Valid, false, "scale-bots:test-bots", false)]
    [TestCase(FeaturePolicyStatus.Expired, true, "scale-bots:test-bots", false)]
    [TestCase(FeaturePolicyStatus.Valid, true, "scale-bots:test-bots", true)]
    public void OnlyANamedFunctionIsOn(FeaturePolicyStatus status, bool isVerified, string? enabled, bool expected)
    {
        var policy = new EffectiveFeaturePolicyState(status, isVerified, false, [], enabled is null ? [] : [enabled], [], 1, null, null, string.Empty);
        Assert.That(BotTestPermission.IsSwitchedOn(policy), Is.EqualTo(expected));
    }

    /// <summary>
    /// A plug-in which keeps something for the whole server doesn't work in the world of a run. The names are those whose
    /// code opens a file of the save folder or shared data, whether they are features or not.
    /// </summary>
    /// <param name="name">The name of the plug-in.</param>
    [TestCase("AccountSafetyPlugIn")]
    [TestCase("ActivityLogPlugIn")]
    [TestCase("BotFeaturePlugIn")]
    [TestCase("CashShopFeaturePlugIn")]
    [TestCase("CommunityPlugIn")]
    [TestCase("DuplicateItemsPlugIn")]
    [TestCase("GameEventPublisherPlugIn")]
    [TestCase("GiftBoxActivityPlugIn")]
    [TestCase("GuildsPlugIn")]
    [TestCase("ItemChatCommandPlugIn")]
    [TestCase("JewelBankPlugIn")]
    [TestCase("MarketPlugIn")]
    [TestCase("MissionsPlugIn")]
    [TestCase("MountChainPlugIn")]
    [TestCase("NewsPlugIn")]
    [TestCase("PlayerRankingPlugIn")]
    [TestCase("TalismanPlugIn")]
    [TestCase("TimetablePlugIn")]
    [TestCase("TopRacesPlugIn")]
    [TestCase("TopUpMilestonesPlugIn")]
    [TestCase("VipPlugIn")]
    [TestCase("WorldBossesPlugIn")]
    public void WhatBelongsToTheServerIsOff(string name)
        => Assert.That(FindPlugIns().Where(type => type.Name == name).Select(type => BotTestPlugIns.IsAllowed(type.GUID)), Is.EqualTo(new[] { false }));

    /// <summary>The play itself works, and an unknown plug-in doesn't.</summary>
    [Test]
    public void ThePlayItselfWorks()
    {
        Assert.Multiple(() =>
        {
            foreach (var name in new[] { "LargeHealthPotionConsumeHandlerPlugIn", "ChainLightningSkillPlugIn", "MuHelperFeaturePlugIn", "LearnSkillsByLevelPlugIn", "ChaosRatesPlugIn" })
            {
                Assert.That(FindPlugIns().Where(type => type.Name == name).Select(type => BotTestPlugIns.IsAllowed(type.GUID)), Is.EqualTo(new[] { true }), name);
            }

            Assert.That(BotTestPlugIns.IsAllowed(Guid.NewGuid()), Is.False);
        });
    }

    /// <summary>The clock runs faster by the speed; a timer never gets shorter than the server can bear.</summary>
    [Test]
    public void TheClockRunsFaster()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BotTestClock.Shorten(TimeSpan.FromSeconds(3), 1), Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(BotTestClock.Shorten(TimeSpan.FromSeconds(3), 10), Is.EqualTo(TimeSpan.FromMilliseconds(300)));
            Assert.That(BotTestClock.Shorten(TimeSpan.FromMilliseconds(200), 100), Is.EqualTo(BotTestClock.MinimumPeriod));
            Assert.That(BotTestClock.Shorten(TimeSpan.Zero, 100), Is.EqualTo(TimeSpan.Zero));
        });
    }

    /// <summary>The same problem stands once in the list, errors come first, and information isn't a problem.</summary>
    [Test]
    public void TheSameProblemIsKeptOnce()
    {
        var log = new BotTestProblemLog();
        var logger = log.CreateLogger("HNMO.GameLogic.Some");
        logger.LogInformation("all is well");
        logger.LogWarning("{Name} is stuck", "A");
        logger.LogWarning("{Name} is stuck", "B");
        logger.LogError(new InvalidOperationException("broken"), "tick failed");
        Assert.That(
            log.Problems.Select(problem => (problem.IsError, problem.Source, problem.Count, problem.Text.Split(" | ")[0])),
            Is.EqualTo(new[] { (true, "Some", 1, "tick failed"), (false, "Some", 2, "A is stuck") }));
    }

    /// <summary>A problem names the bot for which the code worked, also in what was started from there, and nobody else's.</summary>
    [Test]
    public async Task AProblemNamesItsBotAsync()
    {
        var log = new BotTestProblemLog();
        var logger = log.CreateLogger("Some");
        async Task WorkForAsync(string name)
        {
            log.WorkFor(new BotTestParticipant("Class") { CharacterName = name });
            await Task.Yield();
            logger.LogWarning("problem of " + name);
        }

        await Task.WhenAll(WorkForAsync("A"), WorkForAsync("B")).ConfigureAwait(false);
        logger.LogWarning("problem of the world");
        Assert.That(log.Problems.Select(problem => (problem.Text, problem.Bot)), Is.EquivalentTo(new[] { ("problem of A", "A"), ("problem of B", "B"), ("problem of the world", (string?)null) }));
    }

    /// <summary>The report has a line for each part which the host chose, also for one which never came up, and a fault is in the list of problems too.</summary>
    [Test]
    public async Task EveryChosenPartIsInTheReportAsync()
    {
        var problems = new BotTestProblemLog();
        var log = new BotTestPartLog(problems);
        log.Work(BotTestParts.Hunt, "A");
        log.Work(BotTestParts.Hunt, "A");
        log.Work(BotTestParts.Hunt, "B");
        var bot = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        log.Fail(BotTestParts.Trade, bot, "It failed", "first");
        log.Fail(BotTestParts.Trade, bot, "It failed", "second");
        Assert.Multiple(() =>
        {
            Assert.That(
                log.GetReport(BotTestParts.Hunt | BotTestParts.Trade | BotTestParts.Quests),
                Is.EqualTo(new[]
                {
                    new BotTestPartReport(BotTestParts.Hunt, 3, 2, 0, null),
                    new BotTestPartReport(BotTestParts.Trade, 0, 0, 2, "It failed (second)"),
                    new BotTestPartReport(BotTestParts.Quests, 0, 0, 0, null),
                }));
            Assert.That(problems.Problems.Select(problem => (problem.IsError, problem.Source, problem.Text, problem.Count)), Is.EqualTo(new[] { (true, "Trade", "It failed (first)", 2) }));
        });
    }

    /// <summary>A flood of different problems doesn't fill the memory.</summary>
    [Test]
    public void TheListOfProblemsHasAnEnd()
    {
        var log = new BotTestProblemLog();
        for (var i = 0; i < BotTestProblemLog.MaximumProblems + 5; i++)
        {
            log.Add(false, "Some", $"{i}", "text", null);
        }

        Assert.That((log.Problems.Count, log.Dropped), Is.EqualTo((BotTestProblemLog.MaximumProblems, 5)));
    }

    /// <summary>A short peak is no reason to end a run, a lasting one is, whether of the processor or of the server's answers.</summary>
    [Test]
    public void TheRunEndsBeforeThePlayersNoticeIt()
    {
        var calm = TimeSpan.FromMilliseconds(5);
        var late = BotTestLoadGuard.MaximumDelay + calm;
        var guard = new BotTestLoadGuard(0.3);
        for (var i = 0; i < 20; i++)
        {
            Assert.That(guard.Look(0.75, calm), Is.EqualTo(BotTestEnd.None), "0.3 of it was there before the run");
            Assert.That(guard.Look(0.95, i % 2 == 0 ? late : calm), Is.EqualTo(BotTestEnd.None), "single peaks");
        }

        Assert.That(Enumerable.Range(0, BotTestLoadGuard.Patience).Select(_ => guard.Look(0.95, calm)).ToList()[^1], Is.EqualTo(BotTestEnd.ProcessorLimit));
        guard.Look(0.3, calm);
        Assert.That(Enumerable.Range(0, BotTestLoadGuard.Patience).Select(_ => guard.Look(0.3, late)).ToList()[^1], Is.EqualTo(BotTestEnd.ServerSlow));
        Assert.That(guard.LongestDelay, Is.EqualTo(late));
    }

    /// <summary>The items of a test world aren't written to the register of items, also not by what was started there; all others are.</summary>
    [Test]
    [NonParallelizable]
    public async Task ItemsOfATestWorldAreNotTracedAsync()
    {
        // The registry keeps everything in memory then.
        ItemTraceRegistry.ResetForTests();
        try
        {
            var (silent, later, real) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            Task started;
            using (new TestWorldScope().Enter())
            {
                ItemTraceRegistry.MarkAdminMade(silent);
                started = Task.Run(async () =>
                {
                    await Task.Delay(50).ConfigureAwait(false);
                    ItemTraceRegistry.MarkAdminMade(later);
                });
            }

            ItemTraceRegistry.MarkAdminMade(real);
            await started.ConfigureAwait(false);
            Assert.That(new[] { silent, later, real }.Select(serial => ItemTraceRegistry.IsAdminMade(serial)), Is.EqualTo(new[] { false, false, true }));
        }
        finally
        {
            ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>The rows of the players' features are the real ones in the real world only, and each test world has its own.</summary>
    [Test]
    [NonParallelizable]
    public void ATestWorldHasItsOwnRows()
    {
        const string key = "bot-test-world-tests";
        var real = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(key);
        var world = new TestWorldScope();
        HNMO.Persistence.IHnmoPlayerStateRowBackend own;
        using (world.Enter())
        {
            own = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(key);
            Assert.That(own, Is.Not.SameAs(real));
            Assert.That(HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(key), Is.SameAs(own));
        }

        using (new TestWorldScope().Enter())
        {
            Assert.That(HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(key), Is.Not.SameAs(own).And.Not.SameAs(real));
        }

        Assert.That(HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(key), Is.SameAs(real));
    }

    /// <summary>A bot which picks something up or sells it while its bag is being copied doesn't end the run.</summary>
    /// <param name="fault">What the copy of a list says, which changes at the same moment; <c>null</c>: nothing, but a place stays empty.</param>
    /// <param name="times">How often it changes in a row.</param>
    /// <param name="copied">Whether the bag can be read in the end.</param>
    [TestCase(typeof(IndexOutOfRangeException), 1, true)]
    [TestCase(typeof(ArgumentException), 1, true)]
    [TestCase(typeof(InvalidOperationException), 4, true)]
    [TestCase(typeof(IndexOutOfRangeException), 5, false)]
    [TestCase(null, 1, true)]
    [TestCase(null, 5, false)]
    public void ABagWhichChangesWhileItIsCopied(Type? fault, int times, bool copied)
    {
        var items = new Moq.Mock<ICollection<HNMO.DataModel.Entities.Item>>();
        var item = new HNMO.DataModel.Entities.Item();
        var tries = 0;
        items.Setup(list => list.Count).Returns(1);
        items.Setup(list => list.CopyTo(Moq.It.IsAny<HNMO.DataModel.Entities.Item[]>(), Moq.It.IsAny<int>())).Callback((HNMO.DataModel.Entities.Item[] copy, int index) =>
        {
            if (++tries > times)
            {
                copy[index] = item;
            }
            else if (fault is not null)
            {
                throw (Exception)Activator.CreateInstance(fault)!;
            }
        });
        var storage = new Moq.Mock<HNMO.DataModel.Entities.ItemStorage>();
        storage.Setup(s => s.Items).Returns(items.Object);

        Assert.That(BotTestParticipant.CopyItems(storage.Object), copied ? Is.EqualTo(new[] { item }) : Is.Null);
    }

    /// <summary>The coins which the seasons share are out of reach for a test world.</summary>
    [Test]
    [NonParallelizable]
    public void ATestWorldDoesNotSeeTheSharedCoins()
    {
        var before = HNMO.Persistence.SharedAccountStore.Current;
        var store = Moq.Mock.Of<HNMO.Persistence.ISharedAccountStore>();
        HNMO.Persistence.SharedAccountStore.Current = store;
        try
        {
            using (new TestWorldScope().Enter())
            {
                Assert.That(HNMO.Persistence.SharedAccountStore.Current, Is.Null);
            }

            Assert.That(HNMO.Persistence.SharedAccountStore.Current, Is.SameAs(store));
        }
        finally
        {
            HNMO.Persistence.SharedAccountStore.Current = before;
        }
    }

    /// <summary>The kill which ends a fight is judged a moment after the fight is over; it makes nobody an outlaw either.</summary>
    [Test]
    public void TheLastBlowOfAFightMakesNobodyAnOutlaw()
    {
        var (winner, loser, stranger) = (CreateBot(), CreateBot(), CreateBot());
        var rules = new BotTestFightRules();
        winner.Fight = loser.Fight = new BotTestFight(winner, loser, false);
        Assert.That(IsExempted(winner, loser), Is.True, "in the fight");

        winner.Fight = loser.Fight = null;
        Assert.Multiple(() =>
        {
            Assert.That(IsExempted(winner, loser), Is.True, "after the last blow");
            Assert.That(IsExempted(winner, stranger), Is.False);
            Assert.That(IsExempted(stranger, CreateBot()), Is.False, "two bots without a fight");
        });

        winner.Fight = stranger.Fight = new BotTestFight(winner, stranger, false);
        Assert.That(IsExempted(winner, loser), Is.False, "in its next fight");

        static BotPlayer CreateBot() => new(GameContextTestHelper.CreateGameContext());

        bool IsExempted(BotPlayer attacker, BotPlayer defender)
        {
            var args = new PlayerKillPenaltyExemptionArgs();
            rules.CheckExemption(attacker, defender, args);
            return args.IsExempted;
        }
    }

    private static IEnumerable<Type> FindPlugIns()
        => typeof(BotFeaturePlugIn).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false } && type.GetCustomAttribute<PlugInAttribute>() is not null);
}
