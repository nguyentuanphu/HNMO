// <copyright file="PlayerRaceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what comes at the same moment, or right after a deadly hit.</summary>
[TestFixture]
internal class PlayerRaceTests
{
    private PlayerWorld _world = null!;

    [SetUp]
    public void SetUp()
    {
        this._world = new();
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 100f), (Stats.PointsPerLevelUp, 5f) })
        {
            this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }
    }

    [TearDown]
    public void TearDown() => Assert.That(this._world.Logger.Errors, Is.Empty);

    /// <summary>Who lives again at once, because of a warp, isn't treated as dead afterwards.</summary>
    [Test]
    public async Task WarpRightAfterDeathAsync()
    {
        for (var i = 0; i < 60; i++)
        {
            var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
            var hit = player.TakeHitAsync(Hit(500), TestCombatant.Monster()).AsTask();
            await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await this.AssertLivesAsync(player).ConfigureAwait(false);
            await hit.ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What a player gets after a warp has brought it back to life isn't taken away by what still had to be done for the dead one.</summary>
    [Test]
    public async Task NothingIsLostAfterTheWarpAsync()
    {
        var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var kind = ModelBuilder.Definition();
        (kind.Width, kind.Height) = (1, 1);
        var item = ModelBuilder.Item(kind);
        Task hit = null!;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                hit = Task.Run(() => player.TakeHitAsync(Hit(500), TestCombatant.Monster()).AsTask());
            }

            // The rest of the death waits now until this turn ends.
            Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
            await Task.Delay(30).ConfigureAwait(false);
            await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);
            player.OpenVault();
            await player.MagicEffectList!.AddEffectAsync(new MagicEffect(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 55, StopByDeath = true }, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);
        }).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await hit.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(player.TemporaryStorage!.Items, Is.EqualTo(new[] { item }));
        Assert.That(player.Vault, Is.Not.Null);
        Assert.That(player.MagicEffectList!.ActiveEffects, Has.Count.EqualTo(1));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A death which comes after the first one, and after a warp, isn't disturbed by the first one.</summary>
    [Test]
    public async Task DiesTwiceAsync()
    {
        for (var i = 0; i < 60; i++)
        {
            var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
            var hit = player.TakeHitAsync(Hit(500), TestCombatant.Monster()).AsTask();
            await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Thread.SpinWait(i * 50);
            await player.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
            await Task.Delay(5).ConfigureAwait(false);
            Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5), $"Round {i}");
            await hit.ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The same for who leaves the game, and enters it again with the same character.</summary>
    [Test]
    public async Task ComesBackRightAfterDeathAsync()
    {
        for (var i = 0; i < 60; i++)
        {
            var character = this.CreateCharacter();
            var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
            var hit = player.TakeHitAsync(Hit(500), TestCombatant.Monster()).AsTask();
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await player.RemoveFromGameAsync().ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await player.EnterWorldAsync(character).ConfigureAwait(false);
            await this.AssertLivesAsync(player).ConfigureAwait(false);
            await hit.ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The killer of an outlaw has no penalty, even if the outlaw leaves the game at once.</summary>
    [Test]
    public async Task OutlawLeavesAtTheDeathAsync()
    {
        for (var i = 0; i < 40; i++)
        {
            var (killer, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
            var (victim, _) = await this._world.EnterAsync(this.CreateCharacter(HeroState.PlayerKiller2ndStage)).ConfigureAwait(false);
            var hit = victim.TakeHitAsync(Hit(500), killer).AsTask();
            await victim.RemoveFromGameAsync().ConfigureAwait(false);
            await hit.ConfigureAwait(false);
            await Task.Delay(3).ConfigureAwait(false);
            Assert.That(killer.SelectedCharacter!.PlayerKillCount, Is.Zero, $"Round {i}");
            await victim.DisposeAsync().ConfigureAwait(false);
            await killer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The killer of a harmless player doesn't escape the penalty by leaving the game at once.</summary>
    [Test]
    public async Task KillerLeavesAsync()
    {
        for (var i = 0; i < 40; i++)
        {
            var character = this.CreateCharacter();
            var (killer, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
            var (victim, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
            var hit = victim.TakeHitAsync(Hit(500), killer).AsTask();
            await killer.RemoveFromGameAsync().ConfigureAwait(false);
            await hit.ConfigureAwait(false);
            await Task.Delay(3).ConfigureAwait(false);
            Assert.That(character.PlayerKillCount, Is.EqualTo(1), $"Round {i}");
            await victim.DisposeAsync().ConfigureAwait(false);
            await killer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Nobody else can save or change the stored data between a new level and its points.</summary>
    [Test]
    public async Task NoHalfLevelAsync()
    {
        var character = this.CreateCharacter();
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        Task? save = null;
        int? savedPoints = null;
        player.Attributes!.GetOrCreateAttribute(Stats.Level).ValueChanged += (_, _) =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                save ??= Task.Run(async () => await player.RunPersistenceExclusiveAsync(() =>
                {
                    savedPoints = character.LevelUpPoints;
                    return default;
                }).ConfigureAwait(false));
            }

            Thread.Sleep(50);
        };
        await player.AddExperienceAsync((int)ExperienceTables.CreateNormal(10)[3] + 1).ConfigureAwait(false);
        await save!.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(savedPoints, Is.EqualTo(10));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Who gives experience doesn't wait for somebody who changes the stored data of the player. Two of them would wait for each other.</summary>
    [Test]
    public async Task ExperienceDuringAChangeAsync()
    {
        var (first, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var (second, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        await Task.WhenAll(GiveAsync(first, second), GiveAsync(second, first)).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => (first.SelectedCharacter!.Experience, second.SelectedCharacter!.Experience), Is.EqualTo((10L, 10L)).After(2000, 5));
        await first.DisposeAsync().ConfigureAwait(false);
        await second.DisposeAsync().ConfigureAwait(false);

        static async Task GiveAsync(Player from, Player to) => await from.RunPersistenceExclusiveAsync(async () =>
        {
            await Task.Delay(20).ConfigureAwait(false);
            await to.AddExperienceAsync(10).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Within its own turn a player gets experience at once.</summary>
    [Test]
    public async Task ExperienceWithinOwnTurnAsync()
    {
        var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            await player.AddExperienceAsync(10).ConfigureAwait(false);
            Assert.That(player.SelectedCharacter!.Experience, Is.EqualTo(10));
        }).ConfigureAwait(false);
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Experience which comes during a turn is in the next save, also in one of the same turn. The player sees it afterwards.</summary>
    [Test]
    public async Task ExperienceBeforeASaveAsync()
    {
        var (player, views) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var log = new List<string>();
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            await RunOutsideAsync(() => player.AddExperienceAsync(10)).ConfigureAwait(false);
            Assert.That(player.SelectedCharacter!.Experience, Is.Zero);
            await player.SaveProgressAsync().ConfigureAwait(false);
            Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(10));
        }).ConfigureAwait(false);
        Assert.That(
            () =>
            {
                log.AddRange(views.TakeLog());
                return log;
            },
            Has.Count.EqualTo(1).After(2000, 5));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A change which fails doesn't disturb the one whose turn it is.</summary>
    [Test]
    public async Task FailedChangeAsync()
    {
        this._world.OutlawRules = new BrokenRules();
        var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        this._world.Clock.Advance(2000);
        await player.RunPersistenceExclusiveAsync(() => RunOutsideAsync(player.RegenerateAsync)).ConfigureAwait(false);
        Assert.That(() => this._world.Logger.Errors.Count, Is.EqualTo(1).After(2000, 5));
        Assert.That(this._world.Logger.Errors.Single(), Is.InstanceOf<NotSupportedException>());
        this._world.Logger.Errors.Clear();
        await player.DisposeAsync().ConfigureAwait(false);
        this._world.Logger.Errors.Clear();
    }

    /// <summary>Who dies while leaving is stored where the dead return, not at the place of the death.</summary>
    [Test]
    public async Task DiesWhileLeavingAsync()
    {
        this._world.FirstMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.FirstMap.Definition, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6, IsSpawnGate = true });
        for (var i = 0; i < 3000; i++)
        {
            var character = this.CreateCharacter();
            var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
            using var barrier = new Barrier(2);
            var hit = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                Thread.SpinWait(i % 60);
                await player.TakeHitAsync(Hit(500), TestCombatant.Monster()).ConfigureAwait(false);
            });
            barrier.SignalAndWait();
            await player.RemoveFromGameAsync().ConfigureAwait(false);
            await hit.ConfigureAwait(false);

            // The health is full after a death, and one without.
            var hasDied = character.Attributes.Single(x => x.Definition == Stats.CurrentHealth).Value == 100;
            Assert.That(character.PositionX, Is.EqualTo(hasDied ? 5 : 100), $"Round {i}");
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>If a player is disposed within one of its packets while somebody else takes it out of the game, it's still saved.</summary>
    [Test]
    public async Task DisposedWithinAPacketAsync()
    {
        var context = DispatchProxy.Create<IPlayerContext, PlayerPersistenceTests.SavingContext>();
        var state = (PlayerPersistenceTests.SavingContext)(object)context;
        state.IsSaved = true;
        var provider = DispatchProxy.Create<IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
        ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
        this._world.PersistenceContextProvider = provider;
        var (player, _) = await this._world.EnterAsync(this.CreateCharacter()).ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var packet = player.HandlePacketExclusiveAsync(async () =>
        {
            await goOn.Task.ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }).AsTask();
        var leaving = player.RemoveFromGameAsync().AsTask();
        goOn.SetResult();
        await Task.WhenAll(packet, leaving).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => state.SavesAtTheEnd, Is.EqualTo(1).After(2000, 5));
    }

    private static async ValueTask RunOutsideAsync(Func<ValueTask> work)
    {
        Task task;
        using (ExecutionContext.SuppressFlow())
        {
            task = Task.Run(async () => await work().ConfigureAwait(false));
        }

        await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    private static HitResult Hit(uint health) => new(new HitInfo(health, 0, DamageAttributes.Undefined));

    private Model.Character CreateCharacter(HeroState state = HeroState.Normal)
    {
        var result = this._world.Character();
        result.State = state;
        result.StateRemainingSeconds = state >= HeroState.PlayerKillWarning ? 30_000 : 0;
        result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 1) { Id = Guid.NewGuid() });
        return result;
    }

    private async Task AssertLivesAsync(Player player)
    {
        await Task.Delay(5).ConfigureAwait(false);
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        Assert.That(() => (player.IsAlive, player.PlayerState.CurrentState), Is.EqualTo((true, PlayerState.EnteredWorld)).After(1000, 5));
    }

    private sealed class BrokenRules : IOutlawRules
    {
        public HeroStatus AddUnprovokedKill(HeroStatus status) => throw new NotSupportedException();

        public HeroStatus AddMonsterKill(HeroStatus status, int monsterLevel, bool isSummoned = false) => throw new NotSupportedException();

        public HeroStatus Elapse(HeroStatus status, int seconds) => throw new NotSupportedException();

        public int GetPointsOfCommand(HeroState state) => 0;
    }
}
