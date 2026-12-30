// <copyright file="Batch46StateTransitionDeathTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;

/// <summary>Regression tests for Batch #46 map-transition/respawn state ordering, stale ChangingMap recovery, and lethal hits under leftover states.</summary>
[TestFixture]
internal sealed class Batch46StateTransitionDeathTests : ActionTestBase
{
    /// <summary>On respawn after death, PlayerState transitions to ChangingMap before the player is removed from the map.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RespawnTransitionsToChangingMapBeforeMapRemovalAsync()
    {
        var (player, _) = await this.EnterAsync("RespawnOrder46").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = 100f;

        State? stateDuringRemoval = null;
        this.World.FirstMap.ObjectRemoved += args =>
        {
            if (args.Item == player)
            {
                stateDuringRemoval = player.PlayerState.CurrentState;
            }

            return default;
        };

        await player.TakeHitAsync(new HitResult(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.Dead).ConfigureAwait(false);
        this.World.Clock.Advance(10_000);
        await this.UntilAsync(() => stateDuringRemoval is not null).ConfigureAwait(false);

        Assert.That(stateDuringRemoval, Is.EqualTo(PlayerState.ChangingMap));
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.EnteredWorld && player.IsAlive).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>A repeated client-ready call clears a stale ChangingMap state (no active destination) back to EnteredWorld without affecting Disconnected.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepeatedClientReadyClearsStaleChangingMapAsync()
    {
        var (player, _) = await this.EnterAsync("StaleReady46").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.ChangingMap).ConfigureAwait(false), Is.True);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));

        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected));
    }

    /// <summary>A lethal hit cleanly transitions the player to Dead even when state is leftover NpcDialogOpened or stale ChangingMap.</summary>
    /// <param name="leftoverStateName">The leftover state name.</param>
    /// <returns>The task.</returns>
    [TestCase(nameof(PlayerState.NpcDialogOpened))]
    [TestCase(nameof(PlayerState.ChangingMap))]
    public async Task LethalHitKillsCleanlyUnderLeftoverStateAsync(string leftoverStateName)
    {
        var (player, _) = await this.EnterAsync($"Lethal_{leftoverStateName}").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = 100f;

        var leftover = leftoverStateName == nameof(PlayerState.NpcDialogOpened)
            ? PlayerState.NpcDialogOpened
            : PlayerState.ChangingMap;
        Assert.That(await player.PlayerState.TryAdvanceToAsync(leftover).ConfigureAwait(false), Is.True);

        await player.TakeHitAsync(new HitResult(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        await this.UntilAsync(() => player.PlayerState.CurrentState == PlayerState.Dead).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsAlive, Is.False);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
        });
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
        }
    }
}
