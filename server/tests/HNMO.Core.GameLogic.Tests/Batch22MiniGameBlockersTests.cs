// <copyright file="Batch22MiniGameBlockersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #22 P0 mini-game blockers (MinimumPlayerCount = 1 and bound ticket refund on GiveUp).</summary>
[TestFixture]
internal sealed class Batch22MiniGameBlockersTests : MiniGameRunTestBase
{
    /// <summary>HostedMiniGame honors MinimumPlayerCount = 1 for Chaos Castle and refunds Zen + bound entry tickets on GiveUp.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostedMiniGameHonorsMinPlayers1AndRefundsBoundTicketOnGiveUpAsync()
    {
        var ticketDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 29, Name = "Armor of Guardsman", Width = 1, Height = 1, Durability = 1, IsActive = true };
        this.World.Configuration.Items.Add(ticketDef);

        var entrance = new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, IsSpawnGate = true, X1 = 10, Y1 = 10, X2 = 12, Y2 = 12 };
        this.EventMap.ExitGates.Add(entrance);

        var ccDef = new Model.MiniGameDefinition
        {
            Id = Guid.NewGuid(),
            Name = "CC Test",
            Type = MiniGameType.ChaosCastle,
            MinimumPlayerCount = 1,
            MaximumPlayerCount = 10,
            Entrance = entrance,
            EntranceFee = 500,
        };

        var game = new HostedMiniGame(ccDef, this.Game);
        var minPlayersProp = typeof(HostedMiniGame).GetProperty("MinimumPlayerCount", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.That(minPlayersProp.GetValue(game), Is.EqualTo(1));

        var (player, _, _) = await this.JoinAsync(ccDef).ConfigureAwait(false);
        try
        {
            var ticketCopy = new TemporaryItem { Definition = ticketDef, Durability = 1, Level = 1 };
            var ccGame = (HostedMiniGame)player.CurrentMiniGame!;
            var recordTicket = typeof(HostedMiniGame).GetMethod("RecordEntryTicket", BindingFlags.Instance | BindingFlags.NonPublic)!;
            recordTicket.Invoke(ccGame, [player, ticketCopy, true]);

            var moneyBefore = player.Money;
            var giveUp = typeof(HostedMiniGame).GetMethod("GiveUpAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await ((ValueTask)giveUp.Invoke(ccGame, null)!).ConfigureAwait(false);

            var refunded = player.Inventory!.Items.SingleOrDefault(i => i.Definition == ticketDef);
            Assert.Multiple(() =>
            {
                Assert.That(player.Money, Is.EqualTo(moneyBefore + 500));
                Assert.That(refunded, Is.Not.Null, "Entry ticket must be refunded on GiveUp.");
                Assert.That(player.GameContext.Restrictions.IsBound(refunded!), Is.True, "Refunded ticket must retain bound flag.");
            });
        }
        finally
        {
            await game.DisposeAsync().ConfigureAwait(false);
        }
    }
}
