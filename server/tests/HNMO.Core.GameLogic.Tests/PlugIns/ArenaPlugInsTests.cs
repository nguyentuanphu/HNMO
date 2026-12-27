// <copyright file="ArenaPlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Tests for <see cref="ArenaTeamRulesPlugIn"/> and <see cref="ArenaScheduleNoticesPlugIn"/>.</summary>
[TestFixture]
internal sealed class ArenaPlugInsTests : GameContextTestBase
{
    [Test]
    public async Task ArenaTeamRules_AppliesOnlyOnArenaRealmAsync()
    {
        var kills = new List<(string Victim, string Killer)>();
        var customGate = new ExitGate { Map = this.World.FirstMap.Definition, X1 = 50, X2 = 50, Y1 = 50, Y2 = 50 };
        var plugIn = new ArenaTeamRulesPlugIn(
            (attacker, target) => false,
            _ => customGate,
            (victim, killer) =>
            {
                kills.Add((victim.Name, killer.Name));
                return default;
            });

        Assert.That(typeof(ArenaTeamRulesPlugIn).GUID, Is.EqualTo(Guid.Parse("3F9B6E14-27C8-4A5D-B0E1-8C4D7A2F6B93")));

        var p1 = new Player(this.Game, new PlayerViews());
        var p2 = new Player(this.Game, new PlayerViews());
        await this.EnterAsync(p1, "ArenaA").ConfigureAwait(false);
        await this.EnterAsync(p2, "ArenaB").ConfigureAwait(false);

        // On Default realm: no cancellation, no PK exemption, no spawn override, no kill forwarding.
        var attackArgs = new PlayerAttackingArgs(p1, p2);
        plugIn.PlayerAttacking(attackArgs);
        Assert.That(attackArgs.Cancel, Is.False);

        var pkArgs = new PlayerKillPenaltyExemptionArgs(p1, p2);
        plugIn.CheckExemption(pkArgs);
        Assert.That(pkArgs.IsExempted, Is.False);
        Assert.That(kills, Is.Empty);
    }

    [Test]
    public async Task ArenaScheduleNotices_BroadcastsBeforeAndAtStartOnceOnHomeRealmsAsync()
    {
        var startUtc = this.World.Clock.UtcNow.AddMinutes(10);
        var plugIn = new ArenaScheduleNoticesPlugIn(() => [new ArenaScheduleEntry("royale", startUtc, 15)]);
        Assert.That(typeof(ArenaScheduleNoticesPlugIn).GUID, Is.EqualTo(Guid.Parse("C5A1E923-4F7B-4D86-9E2A-61B3D0F8A7C4")));

        var views = new NoticeViews(new PlayerViews());
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "HomeHero").ConfigureAwait(false);

        this.World.Clock.Advance(TimeSpan.FromMinutes(5).TotalMilliseconds);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.Messages, Has.Count.EqualTo(1));
        Assert.That(views.Messages[0], Does.Contain("5 minute"));

        // Re-tick within pre-start window does not duplicate.
        this.World.Clock.Advance(25_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.Messages, Has.Count.EqualTo(1));

        // At start -> starting notice once.
        this.World.Clock.Advance(TimeSpan.FromMinutes(5).TotalMilliseconds);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.Messages, Has.Count.EqualTo(2));
        Assert.That(views.Messages[1], Does.Contain("starting now"));
    }

    private sealed class NoticeViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IShowMessagePlugIn
    {
        public List<string> Messages { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowMessageAsync(string message, MessageType messageType)
        {
            this.Messages.Add(message);
            return default;
        }
    }
}
