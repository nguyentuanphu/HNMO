// <copyright file="Batch56CastleSiegeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.CastleSiege;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Castle Siege atomicity, NPC checks, crown pause clamping, and single-leader election.</summary>
[TestFixture]
internal class Batch56CastleSiegeTests : CastleSiegeBattleTestBase
{
    [TearDown]
    public void ResetPlayerMessageCulture() => PlayerMessage.Culture = null;

    [TestCase("en")]
    [TestCase("vi")]
    public async Task WithdrawRefusesWhenAtomicPairedSaveIsUnsupportedAsync(string culture)
    {
        PlayerMessage.Culture = culture == "vi" ? CultureInfo.GetCultureInfo("vi-VN") : CultureInfo.InvariantCulture;
        var expectedMessage = PlayerMessage.CastleSiegeAtomicSaveRequired;
        await this.StoreAsync((data, _) => data.TributeMoney = 1000).ConfigureAwait(false);
        var wrapped = this.WrapProvider(throwNotSupportedOnPair: true);
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Sunday, "12:01").ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Master", Owner, money: 5).ConfigureAwait(false);
        views.TakeLog();

        await this.Siege.WithdrawAsync(master, 600).ConfigureAwait(false);

        var log = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(wrapped.AtomicPairCalls, Is.EqualTo(1));
            Assert.That(log, Does.Contain("tribute Failed 0"));
            Assert.That(log.Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
            Assert.That(master.Money, Is.EqualTo(5));
        });
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).TributeMoney, Is.EqualTo(1000L));
    }

    [TestCase("en")]
    [TestCase("vi")]
    public async Task PendingRewardRefusesWhenAtomicPairedSaveIsUnsupportedAsync(string culture)
    {
        PlayerMessage.Culture = culture == "vi" ? CultureInfo.GetCultureInfo("vi-VN") : CultureInfo.InvariantCulture;
        var expectedMessage = PlayerMessage.CastleSiegeAtomicSaveRequired;
        this.WrapProvider(throwNotSupportedOnPair: true);
        await this.ReplaceGameAsync(0, RealmKind.Classic).ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Winner").ConfigureAwait(false);
        var kind = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(kind);
        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration))
        {
            var reward = context.CreateNew<CastleSiegePendingReward>();
            (reward.CharacterId, reward.ItemDefinitionId) = (player.SelectedCharacter!.Id, kind.Id);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        views.TakeLog();
        await new CastleSiegePendingRewardPlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var log = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items, Is.Empty);
            Assert.That(log, Has.None.StartsWith("new "));
            Assert.That(log.Any(x => x.Contains(expectedMessage, StringComparison.Ordinal)), Is.True);
        });
        using var stored = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration);
        Assert.That(await stored.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false), Has.Exactly(1).Items);
    }

    [Test]
    public async Task FinishStoresRewardsBeforeIncreasingGuildScoresAsync()
    {
        var rewardItem = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardItem);
        this.Settings.RewardItemDefinition = rewardItem;
        this.Settings.GuildScoreCastleSiege = 50;
        this.Settings.ParticipantRewardMinSeconds = 0;

        var order = new List<string>();
        var wrapped = this.WrapProvider(onSave: type =>
        {
            if (type == typeof(CastleSiegePendingReward))
            {
                order.Add("reward");
            }
        });
        this.World.Servers.Answers["IncreaseGuildScoreAsync"] = _ =>
        {
            order.Add("score");
            return null;
        };

        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        await this.FightAsync("Guard", Owner, new(100, 100)).ConfigureAwait(false);
        await this.TickAsync(1).ConfigureAwait(false);
        await this.EndAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(wrapped.RewardSaves, Is.GreaterThanOrEqualTo(1));
            Assert.That(order, Does.Contain("reward"));
            Assert.That(order, Does.Contain("score"));
            Assert.That(order.IndexOf("reward"), Is.LessThan(order.IndexOf("score")));
        });
    }

    [Test]
    public void FinishDoesNotIncreaseGuildScoresWhenRewardSaveFails()
    {
        var rewardItem = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardItem);
        this.Settings.RewardItemDefinition = rewardItem;
        this.Settings.GuildScoreCastleSiege = 50;
        this.Settings.ParticipantRewardMinSeconds = 0;

        var scoreIncreased = false;
        this.World.Servers.Answers["IncreaseGuildScoreAsync"] = _ =>
        {
            scoreIncreased = true;
            return null;
        };

        var wrapped = this.WrapProvider(failRewardSave: true);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await this.ReplaceGameAsync(0).ConfigureAwait(false);
            await this.BeginAsync().ConfigureAwait(false);
            await this.FightAsync("Guard", Owner, new(100, 100)).ConfigureAwait(false);
            await this.TickAsync(1).ConfigureAwait(false);
            await this.EndAsync().ConfigureAwait(false);
        });

        Assert.Multiple(() =>
        {
            Assert.That(wrapped.RewardSaves, Is.EqualTo(1));
            Assert.That(scoreIncreased, Is.False);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RegistrationOperationsRequireGuardsmanNpcAsync(bool openWrongNpc)
    {
        PlayerMessage.Culture = CultureInfo.InvariantCulture;
        var lions = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        await this.RegisterAsync((lions.Id, 2)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Lion", 5).ConfigureAwait(false);
        var mark = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 21, Width = 1, Height = 1, Durability = 1 });
        mark.Level = 3;
        Assert.That(await master.Inventory!.AddItemAsync(12, mark).ConfigureAwait(false), Is.True);

        if (openWrongNpc)
        {
            await TalkAsync(master, 251, NpcWindow.LegacyQuest).ConfigureAwait(false);
        }

        views.TakeLog();
        await this.Siege.RegisterAsync(master).ConfigureAwait(false);
        var regLog = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(regLog.Any(x => x.Contains(PlayerMessage.CastleSiegeTalkToGuardsman, StringComparison.Ordinal)), Is.True);
            Assert.That(regLog.Select(x => x.Trim()), Does.Contain("siege register Failed"));
        });

        await this.Siege.UnregisterAsync(master, true).ConfigureAwait(false);
        var unregLog = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(unregLog.Any(x => x.Contains(PlayerMessage.CastleSiegeTalkToGuardsman, StringComparison.Ordinal)), Is.True);
            Assert.That(unregLog.Select(x => x.Trim()), Does.Contain("siege unregister Failed True"));
        });

        await this.GoToAsync(DayOfWeek.Wednesday, "15:00").ConfigureAwait(false);
        await this.Siege.RegisterMarkAsync(master, 12).ConfigureAwait(false);
        var markLog = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(markLog.Any(x => x.Contains(PlayerMessage.CastleSiegeTalkToGuardsman, StringComparison.Ordinal)), Is.True);
            Assert.That(markLog, Does.Contain("siege mark Failed  0"));
            Assert.That(master.Inventory.GetItem(12), Is.Not.Null);
        });
        Assert.That((await this.Siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.EqualTo(2));
    }

    [TestCase("en")]
    [TestCase("vi")]
    public async Task UnregisterWithMarksWarnsPlayerBeforeDeletingAsync(string culture)
    {
        PlayerMessage.Culture = culture == "vi" ? CultureInfo.GetCultureInfo("vi-VN") : CultureInfo.InvariantCulture;
        var expectedWarning = string.Format(PlayerMessage.Culture, PlayerMessage.CastleSiegeUnregisterLosesMarks, 3);
        var lions = await this.AddGuildAsync("Lions").ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Monday, "08:00").ConfigureAwait(false);
        await this.RegisterAsync((lions.Id, 3)).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Lion", 5).ConfigureAwait(false);
        await TalkAsync(master, Guardsman).ConfigureAwait(false);
        views.TakeLog();

        await this.Siege.UnregisterAsync(master, true).ConfigureAwait(false);

        var log = views.TakeLog().ToList();
        var warningIndex = log.FindIndex(x => x.Contains(expectedWarning, StringComparison.Ordinal));
        var resultIndex = log.FindIndex(x => x.StartsWith("siege unregister Success True Lions", StringComparison.Ordinal));
        Assert.Multiple(() =>
        {
            Assert.That(warningIndex, Is.GreaterThanOrEqualTo(0), () => $"Log: {string.Join(" | ", log)} | Expected: {expectedWarning}");
            Assert.That(resultIndex, Is.GreaterThan(warningIndex), () => $"Log: {string.Join(" | ", log)}");
        });
        Assert.That(await this.Siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
    }

    [Test]
    public async Task CrownHoldAfterLongServerPauseGrowsByAtMostOneStepAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        await this.FightAsync("Wolf1", Wolves, FirstSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        await this.FightAsync("Wolf2", Wolves, SecondSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        await this.FightAsync("Master", Wolves, CrownPlace).ConfigureAwait(false);
        await this.TickAsync(1).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));

        // Simulate a 1-hour server stall while both switches and the crown remain held.
        this.World.Clock.Shift += TimeSpan.FromHours(1);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Battle.CrownTime, Is.EqualTo(CastleSiegeCrown.LongestStep));
            Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(this.Siege.Guilds.Single(x => x.GuildName == "Wolves").Side, Is.EqualTo(CastleSiegeJoinSide.Attack1));
        });
    }

    [Test]
    public void LeaderLeaseAllowsOnlyOneOwnerPerDatabaseKey()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-batch56-{Guid.NewGuid():N}");
        try
        {
            using var first = new CastleSiegeLeaderLease("localhost:5432/mu_s6", tempDir);
            using var second = new CastleSiegeLeaderLease("localhost:5432/mu_s6", tempDir);
            using var otherDb = new CastleSiegeLeaderLease("localhost:5432/mu_s9", tempDir);

            Assert.Multiple(() =>
            {
                Assert.That(first.TryAcquire(), Is.True);
                Assert.That(second.TryAcquire(), Is.False);
                Assert.That(otherDb.TryAcquire(), Is.True);
            });

            first.Release();
            Assert.That(second.TryAcquire(), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task TwoIndependentProcessesOnlyOneDecidesUntilLeaderReleasesAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-batch56-proc-{Guid.NewGuid():N}");
        var previousFactory = CastleSiegeContext.LeaderLeaseFactory;
        var created = new List<CastleSiegeLeaderLease>();
        try
        {
            CastleSiegeContext.LeaderLeaseFactory = _ =>
            {
                var lease = new CastleSiegeLeaderLease("localhost:5432/shared_siege_db", tempDir);
                created.Add(lease);
                return lease;
            };

            var world1 = new PlayerWorld();
            var world2 = new PlayerWorld();
            world1.PersistenceContextProvider = new InMemoryPersistenceContextProvider();
            world2.PersistenceContextProvider = new InMemoryPersistenceContextProvider();
            world1.Configuration.CastleSiegeConfiguration = this.Settings;
            world2.Configuration.CastleSiegeConfiguration = this.Settings;
            world1.ServerConfiguration.Maps.Add(this.Castle);
            world2.ServerConfiguration.Maps.Add(this.Castle);

            await using var proc1Game = new ServerGame(world1, 0, RealmKind.SeasonSix) { ServerTimeZone = TimeZoneInfo.Utc };
            await using var proc2Game = new ServerGame(world2, 0, RealmKind.SeasonSix) { ServerTimeZone = TimeZoneInfo.Utc };
            var process1 = new CastleSiegeContext(proc1Game);
            var process2 = new CastleSiegeContext(proc2Game);

            Assert.Multiple(() =>
            {
                Assert.That(process1.IsDeciding, Is.True);
                Assert.That(process2.IsDeciding, Is.False);
            });

            await process2.UpdateAsync().ConfigureAwait(false);
            Assert.That(process2.IsDeciding, Is.False);

            process1.ReleaseProcessLease();
            Assert.That(process1.IsDeciding, Is.False);

            await process2.UpdateAsync().ConfigureAwait(false);
            Assert.That(process2.IsDeciding, Is.True);
        }
        finally
        {
            CastleSiegeContext.LeaderLeaseFactory = previousFactory;
            foreach (var lease in created)
            {
                lease.Dispose();
            }

            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private GuardProvider WrapProvider(bool throwNotSupportedOnPair = false, bool failRewardSave = false, Action<Type>? onSave = null)
    {
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, GuardProvider>();
        var guard = (GuardProvider)(object)proxy;
        guard.Inner = this.World.PersistenceContextProvider;
        guard.ThrowNotSupportedOnPair = throwNotSupportedOnPair;
        guard.FailRewardSave = failRewardSave;
        guard.OnSave = onSave;
        this.World.PersistenceContextProvider = proxy;
        return guard;
    }

    /// <summary>Proxy wrapping <see cref="IPersistenceContextProvider"/> to intercept atomic saves and typed saves.</summary>
    public class GuardProvider : DispatchProxy
    {
        /// <summary>Gets or sets the wrapped provider.</summary>
        public IPersistenceContextProvider Inner { get; set; } = null!;

        /// <summary>Gets or sets a value indicating whether <see cref="IContext.SavePairAtomicallyAsync"/> throws <see cref="NotSupportedException"/>.</summary>
        public bool ThrowNotSupportedOnPair { get; set; }

        /// <summary>Gets or sets a value indicating whether saving <see cref="CastleSiegePendingReward"/> returns <c>false</c>.</summary>
        public bool FailRewardSave { get; set; }

        /// <summary>Gets or sets a callback invoked before saving a typed context.</summary>
        public Action<Type>? OnSave { get; set; }

        /// <summary>Gets or sets the number of atomic pair save attempts.</summary>
        public int AtomicPairCalls { get; set; }

        /// <summary>Gets or sets the number of <see cref="CastleSiegePendingReward"/> save attempts.</summary>
        public int RewardSaves { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this.Inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerContext)
            {
                return this.WrapContext<IPlayerContext>(playerContext, null);
            }

            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewTypedContext) && result is IContext typedContext)
            {
                var editType = args?[0] as Type;
                return this.WrapContext<IContext>(typedContext, editType);
            }

            return result;
        }

        private T WrapContext<T>(T inner, Type? editType)
            where T : class, IContext
        {
            var proxy = DispatchProxy.Create<T, GuardContext>();
            var guard = (GuardContext)(object)proxy;
            guard.Inner = inner;
            guard.Owner = this;
            guard.EditType = editType;
            return proxy;
        }
    }

    /// <summary>Proxy wrapping <see cref="IContext"/> to intercept atomic saves and reward saves.</summary>
    public class GuardContext : DispatchProxy
    {
        /// <summary>Gets or sets the wrapped context.</summary>
        public IContext Inner { get; set; } = null!;

        /// <summary>Gets or sets the owning provider proxy.</summary>
        public GuardProvider Owner { get; set; } = null!;

        /// <summary>Gets or sets the edited entity type for typed contexts.</summary>
        public Type? EditType { get; set; }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SavePairAtomicallyAsync))
            {
                this.Owner.AtomicPairCalls++;
                if (this.Owner.ThrowNotSupportedOnPair)
                {
                    throw new NotSupportedException("Atomic paired saves are disabled in test.");
                }

                // Unwrap partner proxy if wrapped so InMemorySavePair receives real context instance.
                if (args is { Length: > 0 } && args[0] is GuardContext partner)
                {
                    args[0] = partner.Inner;
                }

                return targetMethod.Invoke(this.Inner, args);
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync) && this.EditType == typeof(CastleSiegePendingReward))
            {
                this.Owner.RewardSaves++;
                this.Owner.OnSave?.Invoke(this.EditType);
                if (this.Owner.FailRewardSave)
                {
                    return new ValueTask<bool>(false);
                }
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }
}
