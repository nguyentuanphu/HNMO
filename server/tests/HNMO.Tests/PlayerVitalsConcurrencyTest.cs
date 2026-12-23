// <copyright file="PlayerVitalsConcurrencyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.PlugIns;

/// <summary>
/// Tests that the health and shield of a player stay right when hits, potions and the recovery over time change
/// them at the same time on different threads, and that a death is handled exactly once.
/// </summary>
[TestFixture]
public class PlayerVitalsConcurrencyTest
{
    private const int Repetitions = 20_000;
    private const float StartValue = 100_000;

    /// <summary>
    /// A deadlock would fail the test after this time.
    /// </summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Every hit and every potion counts, while the recovery over time runs as well (here with a recovery of 0, so that
    /// the result is known).
    /// </summary>
    [Test]
    public async Task NoChangeOfHealthGetsLostAsync()
    {
        var (victim, attacker) = await CreatePlayersAsync().ConfigureAwait(false);
        var potion = new LargeHealthPotionConsumeHandlerPlugIn { Configuration = CreateConfigurationToRecover(1, victim) };

        await RunAtTheSameTimeAsync(
            () => victim.ApplyPoisonDamageAsync(attacker, 3),
            () => victim.ApplyPoisonDamageAsync(attacker, 1),
            () => potion.RecoverAsync(victim, new Item()),
            () => new ValueTask(victim.RegenerateAsync())).ConfigureAwait(false);

        Assert.That(victim.Attributes![Stats.CurrentHealth], Is.EqualTo(StartValue - (Repetitions * 3)));
    }

    /// <summary>
    /// Every hit at the shield and every shield potion counts.
    /// </summary>
    [Test]
    public async Task NoChangeOfShieldGetsLostAsync()
    {
        var (victim, attacker) = await CreatePlayersAsync().ConfigureAwait(false);
        victim.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.ShieldRatio);
        var potion = new LargeShieldPotionConsumeHandlerPlugIn { Configuration = CreateConfigurationToRecover(1, victim) };

        await RunAtTheSameTimeAsync(
            () => victim.ApplyBleedingDamageAsync(attacker, 3),
            () => victim.ApplyBleedingDamageAsync(attacker, 1),
            () => potion.RecoverAsync(victim, new Item()),
            () => new ValueTask(victim.RegenerateAsync())).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(victim.Attributes[Stats.CurrentShield], Is.EqualTo(StartValue - (Repetitions * 3)));
            Assert.That(victim.Attributes[Stats.CurrentHealth], Is.EqualTo(StartValue), "the shield took all damage");
        });
    }

    /// <summary>
    /// A fatal hit decides about the death by the health it left itself.
    /// </summary>
    [Test]
    public async Task FatalHitDecidesByItsOwnResultAsync()
    {
        var (victim, attacker) = await CreatePlayersAsync().ConfigureAwait(false);
        var potion = new LargeHealthPotionConsumeHandlerPlugIn { Configuration = CreateConfigurationToRecover(500, victim) };
        victim.OnShowHit = () => potion.RecoverAsync(victim, new Item());

        await victim.ApplyPoisonDamageAsync(attacker, (uint)StartValue).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(victim.IsAlive, Is.False);
            Assert.That(victim.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
        });
    }

    /// <summary>
    /// The first fatal hit is the one which kills, even if a later hit at the dying player is done earlier.
    /// </summary>
    [Test]
    public async Task TheFirstFatalHitKillsAsync()
    {
        var (victim, killer) = await CreatePlayersAsync().ConfigureAwait(false);
        var latecomer = new HookedPlayer(victim.GameContext) { Id = 3 };
        await PlayerTestHelper.EnterWorldAsync(latecomer, PlayerTestHelper.CreateCharacter(victim.GameContext)).ConfigureAwait(false);
        var deaths = new List<DeathInformation>();
        victim.Died += (_, death) => deaths.Add(death);
        victim.OnShowHit = () =>
        {
            victim.OnShowHit = null;
            return victim.ApplyPoisonDamageAsync(latecomer, 1);
        };

        await victim.ApplyPoisonDamageAsync(killer, (uint)StartValue).ConfigureAwait(false);

        Assert.That(deaths.Select(death => death.KillerId), Is.EqualTo(new[] { killer.Id }));
        Assert.That(victim.LastDeath?.KillerId, Is.EqualTo(killer.Id));
    }

    /// <summary>
    /// Many fatal hits, instant kills and potions at the same time cause one death.
    /// </summary>
    [Test]
    public async Task ManyFatalHitsAtTheSameTimeCauseOneDeathAsync()
    {
        for (var round = 0; round < 100; round++)
        {
            var (victim, attacker) = await CreatePlayersAsync().ConfigureAwait(false);
            var potion = new LargeHealthPotionConsumeHandlerPlugIn { Configuration = CreateConfigurationToRecover(500, victim) };
            var deaths = 0;
            victim.Died += (_, _) => Interlocked.Increment(ref deaths);
            Func<ValueTask>[] actions =
            [
                () => victim.ApplyPoisonDamageAsync(attacker, (uint)StartValue),
                () => victim.ApplyBleedingDamageAsync(attacker, (uint)StartValue),
                () => victim.KillInstantlyAsync(),
                () => potion.RecoverAsync(victim, new Item()),
            ];

            using var start = new Barrier(actions.Length);
            await Task.WhenAll(actions.Select(action => Task.Factory.StartNew(
                async () =>
                {
                    start.SignalAndWait();
                    await action().ConfigureAwait(false);
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap())).WaitAsync(Timeout).ConfigureAwait(false);

            Assert.That(deaths, Is.EqualTo(1), $"round {round}");
            Assert.That(victim.IsAlive, Is.False, $"round {round}");
        }
    }

    private static Task RunAtTheSameTimeAsync(params Func<ValueTask>[] actions)
    {
        var start = new Barrier(actions.Length);
        return Task.WhenAll(actions.Select(action => Task.Factory.StartNew(
            async () =>
            {
                start.SignalAndWait();
                for (var i = 0; i < Repetitions; i++)
                {
                    await action().ConfigureAwait(false);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap())).WaitAsync(Timeout);
    }

    private static RecoverConsumeHandlerConfiguration CreateConfigurationToRecover(int amount, Player player)
    {
        return new RecoverConsumeHandlerConfiguration
        {
            AdditionalRecoverMinusCharacterLevel = amount + (int)player.Attributes![Stats.Level],
        };
    }

    private static async ValueTask<(HookedPlayer Victim, Player Attacker)> CreatePlayersAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var victim = new HookedPlayer(gameContext) { Id = 1 };
        await PlayerTestHelper.EnterWorldAsync(victim, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
        var attacker = new HookedPlayer(gameContext) { Id = 2 };
        await PlayerTestHelper.EnterWorldAsync(attacker, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);

        // Terrain attribute 0 is walkable ground outside of the safe zone.
        var mapDefinition = new HNMO.Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), TerrainData = new byte[ushort.MaxValue + 3] };
        var map = new GameMap(mapDefinition, TimeSpan.FromMinutes(1), 8);
        victim.SetCurrentMapSilently(map);
        victim.Position = new Point(10, 10);
        attacker.SetCurrentMapSilently(map);
        attacker.Position = new Point(12, 10);

        await victim.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        victim.IsAlive = true;
        victim.Attributes!.AddElement(new SimpleElement(2 * StartValue, AggregateType.AddRaw), Stats.MaximumHealth);
        victim.Attributes.AddElement(new SimpleElement(2 * StartValue, AggregateType.AddRaw), Stats.MaximumShield);
        victim.Attributes[Stats.CurrentHealth] = StartValue;
        victim.Attributes[Stats.CurrentShield] = StartValue;
        return (victim, attacker);
    }

    private sealed class HookedPlayer(IGameContext gameContext) : Player(gameContext)
    {
        /// <summary>
        /// Gets or sets the action which happens while a hit is sent to the client of this player.
        /// </summary>
        public Func<ValueTask>? OnShowHit { get; set; }

        /// <inheritdoc />
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new HitViewContainer(this);
    }

    private sealed class HitViewContainer(HookedPlayer player) : ICustomPlugInContainer<IViewPlugIn>, IShowHitPlugIn
    {
        /// <inheritdoc />
        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
        {
            return this as T;
        }

        /// <inheritdoc />
        public ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo) => player.OnShowHit?.Invoke() ?? ValueTask.CompletedTask;
    }
}
