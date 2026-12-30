// <copyright file="Batch46HealthRecoveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #46 dead-state recovery on entry, disconnect, and map-move for &lt;= 0 and NaN/non-finite health.</summary>
[TestFixture]
internal sealed class Batch46HealthRecoveryTests : GameContextTestBase
{
    /// <summary>Characters stored with 0, negative, NaN, or infinite CurrentHealth recover to positive health on world entry.</summary>
    /// <param name="storedHealth">The stored health value.</param>
    /// <returns>The task.</returns>
    [TestCase(0f)]
    [TestCase(-25f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    [TestCase(float.NegativeInfinity)]
    public async Task StoredInvalidHealthRecoversOnWorldEntryAsync(float storedHealth)
    {
        var ch = this.World.Character();
        ch.Name = "Recover";
        var current = ch.Attributes.FirstOrDefault(a => a.Definition == Stats.CurrentHealth);
        if (current is not null)
        {
            current.Value = storedHealth;
        }
        else
        {
            ch.Attributes.Add(new Model.StatAttribute(Stats.CurrentHealth, storedHealth));
        }

        var (player, _) = await this.World.EnterAsync(ch).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.IsAlive, Is.True);
            Assert.That(float.IsFinite(player.Attributes![Stats.CurrentHealth]), Is.True);
            Assert.That(player.Attributes[Stats.CurrentHealth], Is.GreaterThanOrEqualTo(1f));
        });
    }

    /// <summary>A player whose CurrentHealth becomes 0 or negative without LastDeath is revived on map move and disconnect (and NaN writes are rejected by AttributeSystem).</summary>
    /// <param name="corruptedHealth">The corrupted health value.</param>
    /// <returns>The task.</returns>
    [TestCase(0f)]
    [TestCase(-10f)]
    public async Task CorruptedHealthRevivesOnWarpAndDisconnectAsync(float corruptedHealth)
    {
        var player = await this.EnterAsync("WarpRecover").ConfigureAwait(false);
        var maxEl = new SimpleElement(500f, AggregateType.AddRaw);
        player.Attributes!.AddElement(maxEl, Stats.MaximumHealth);
        var gate = new Model.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = player.CurrentMap!.Definition,
            X1 = 10,
            Y1 = 10,
            X2 = 10,
            Y2 = 10,
        };

        player.Attributes[Stats.CurrentHealth] = corruptedHealth;
        Assert.That(player.IsAlive, Is.False);
        Assert.That(await player.WarpToAsync(gate).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(player.IsAlive, Is.True);
            Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(500f));
        });

        // With MaximumHealth == 0, Revive still restores CurrentHealth to 1f (never 0f).
        player.Attributes.RemoveElement(maxEl, Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = corruptedHealth;
        Assert.That(await player.WarpToAsync(gate).ConfigureAwait(false), Is.True);
        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(1f));

        // Disconnect with corrupted health also recovers the stored health to a positive finite value.
        player.Attributes.AddElement(maxEl, Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = corruptedHealth;
        var character = player.SelectedCharacter!;
        await player.DisconnectAsync().ConfigureAwait(false);
        var saved = character.Attributes.First(a => a.Definition == Stats.CurrentHealth).Value;
        Assert.That(float.IsFinite(saved) && saved >= 1f, Is.True, $"Expected positive finite saved health, got {saved}.");
    }

    /// <summary>IPartyMember.CurrentHealth displays fractional positive health (0 &lt; hp &lt; 1) as 1, never 0, and &lt;= 0 as 0.</summary>
    /// <param name="rawHealth">Raw health value.</param>
    /// <param name="expected">Expected party member display health.</param>
    /// <returns>The task.</returns>
    [TestCase(0.1f, 1u)]
    [TestCase(0.5f, 1u)]
    [TestCase(0.99f, 1u)]
    [TestCase(0f, 0u)]
    [TestCase(-1f, 0u)]
    [TestCase(12.9f, 12u)]
    public async Task PartyMemberCurrentHealthRoundsFractionalPositiveToOneAsync(float rawHealth, uint expected)
    {
        var player = await this.EnterAsync("PartyHp").ConfigureAwait(false);
        player.Attributes![Stats.CurrentHealth] = rawHealth;
        Assert.That(((IPartyMember)player).CurrentHealth, Is.EqualTo(expected));
    }
}
