// <copyright file="Batch9PvpHandlersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Duels;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies Duel spectator and Guild relationship/alliance packet handlers dispatch cleanly.</summary>
[TestFixture]
internal class Batch9PvpHandlersTests : HandlerTestBase
{
    /// <summary>Joining and quitting a duel spectator channel via AA:07 / AA:09 sets and clears spectator invisibility.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelSpectatorJoinAndQuitHandlersAsync()
    {
        this.SetupDuel();
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.Attributes![Stats.Level] = 30;

        var charA = this.World.Character();
        charA.Name = "FighterA";
        charA.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 30) { Id = Guid.NewGuid() });
        var (a, _) = await this.World.EnterAsync(charA).ConfigureAwait(false);

        var charB = this.World.Character();
        charB.Name = "FighterB";
        charB.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 30) { Id = Guid.NewGuid() });
        var (b, _) = await this.World.EnterAsync(charB).ConfigureAwait(false);

        try
        {
            var duel = new DuelActions();
            await duel.HandleDuelRequestAsync(a, b).ConfigureAwait(false);
            await duel.HandleDuelResponseAsync(b, a, accepted: true).ConfigureAwait(false);
            for (var i = 0; i < 40 && a.DuelRoom?.State != DuelState.DuelStarted; i++)
            {
                this.World.Clock.Advance(500);
                await Task.Delay(15).ConfigureAwait(false);
            }

            Assert.That(a.DuelRoom?.State, Is.EqualTo(DuelState.DuelStarted));

            // AA:07 join room 0 (C3 encrypted)
            await this.SendAsync("C3 AA 07 00").ConfigureAwait(false);
            Assert.That(this.Player.DuelRoom is { } room && room.GetOpponent(this.Player) is null, Is.True);
            Assert.That(() => this.Player.Attributes[Stats.IsInvisible], Is.EqualTo(1).After(2000, 10));

            // AA:09 quit channel (C3 encrypted)
            await this.SendAsync("C3 AA 09").ConfigureAwait(false);
            Assert.That(this.Player.DuelRoom, Is.Null);
            Assert.That(() => this.Player.Attributes[Stats.IsInvisible], Is.EqualTo(0).After(2000, 10));

            await duel.HandleStopDuelRequestAsync(a).ConfigureAwait(false);
        }
        finally
        {
            await a.DisposeAsync().ConfigureAwait(false);
            await b.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Guild hostility request/response handlers (E5/E6) wire through to IGuildServer.SetHostilityAsync.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildHostilityRequestAndResponseHandlersAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var (other, _) = await this.World.EnterAsync().ConfigureAwait(false);
        try
        {
            this.Player.GuildStatus = new(1, GuildPosition.GuildMaster);
            other.GuildStatus = new(2, GuildPosition.GuildMaster);
            this.World.Players.Add(this.Player);
            this.World.Players.Add(other);

            var hostilityCalled = false;
            this.World.Servers.Answers["GetGuildAsync"] = _ => new HNMO.Interfaces.Guild { Name = "G" };
            this.World.Servers.Answers["SetHostilityAsync"] = _ =>
            {
                hostilityCalled = true;
                return true;
            };

            // Ask other -> this.Player via action so handler processes E6 response
            var action = new GameLogic.PlayerActions.Guild.GuildRelationshipChangeAction();
            await action.RequestAsync(other, this.Player.Id, GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join).ConfigureAwait(false);

            // E6: type=2 (Hostility), request=1 (Join), response=1 (Accept)
            await this.SendAsync("C1 E6 02 01 01 00 00").ConfigureAwait(false);
            Assert.That(hostilityCalled, Is.True);
        }
        finally
        {
            await other.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SetupDuel()
    {
        this.World.DuelRules = new TestDuelRules();
        this.World.Configuration.DuelConfiguration = new Model.DuelConfiguration
        {
            Id = Guid.NewGuid(),
            MaximumScore = 1,
            EntranceFee = 0,
            MinimumCharacterLevel = 10,
            MaximumSpectatorsPerDuelRoom = 2,
            Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20),
            DuelAreas =
            {
                new Model.DuelArea
                {
                    Id = Guid.NewGuid(),
                    Index = 0,
                    FirstPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100),
                    SecondPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 102, 100, 102, 100),
                    SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 104, 100, 104, 100),
                },
            },
        };
    }
}
