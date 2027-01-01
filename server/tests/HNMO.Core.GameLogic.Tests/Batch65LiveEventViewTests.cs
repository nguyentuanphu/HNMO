// <copyright file="Batch65LiveEventViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Topic 6 of Batch #65: read-only live event view.</summary>
[TestFixture]
internal sealed class Batch65LiveEventViewTests : ActionTestBase
{
    /// <summary>Defaults are off (403), unsigned returns 401, missing server returns 503, and cap clamps to 1–500.</summary>
    [Test]
    public void DefaultsAuthDisabledAndUnavailableStatusCodes()
    {
        var now = this.World.Clock.UtcNow;
        var service = new LiveEventViewService();

        Assert.Multiple(() =>
        {
            Assert.That(service.Options.Enabled, Is.False);
            Assert.That(service.Options.MaxViewers, Is.EqualTo(50));
            Assert.That(service.Query(this.World, null, now).Status, Is.EqualTo(401));
            Assert.That(service.Query(this.World, "viewer-1", now).Status, Is.EqualTo(403));

            service.Options.Enabled = true;
            Assert.That(service.Query(null, "viewer-1", now).Status, Is.EqualTo(503));

            service.Options.MaxViewers = 0;
            Assert.That(service.Options.GetEffectiveMaxViewers(), Is.EqualTo(1));
            service.Options.MaxViewers = 9999;
            Assert.That(service.Options.GetEffectiveMaxViewers(), Is.EqualTo(500));
        });
    }

    /// <summary>Sliding 30-second viewer leases enforce cap (429), expire cleanly, and probes consume zero viewer places.</summary>
    [Test]
    public void LeasesEnforceCapExpireAndProbesConsumeNoSlot()
    {
        var now = this.World.Clock.UtcNow;
        var service = new LiveEventViewService(new LiveEventViewOptions { Enabled = true, MaxViewers = 1 });

        for (var i = 0; i < 12; i++)
        {
            var probe = service.Query(this.World, $"probe-{i}", now, probe: true);
            Assert.Multiple(() =>
            {
                Assert.That(probe.Status, Is.EqualTo(200));
                Assert.That(probe.ActiveViewers, Is.Zero);
                Assert.That(probe.Events, Is.Empty);
            });
        }

        var first = service.Query(this.World, "viewer-a", now);
        var capped = service.Query(this.World, "viewer-b", now.AddSeconds(10));
        Assert.Multiple(() =>
        {
            Assert.That(first.Status, Is.EqualTo(200));
            Assert.That(first.ActiveViewers, Is.EqualTo(1));
            Assert.That(capped.Status, Is.EqualTo(429));
            Assert.That(capped.MaxViewers, Is.EqualTo(1));
        });

        // After 31 seconds without renewal, viewer-a expires and viewer-b can enter.
        var afterExpiry = service.Query(this.World, "viewer-b", now.AddSeconds(31));
        Assert.That(afterExpiry.Status, Is.EqualTo(200));
        Assert.That(afterExpiry.ActiveViewers, Is.EqualTo(1));
    }

    /// <summary>Invisible players and hidden GMs are omitted, monster dots cap at 200, and Blood Castle / Devil Square toggle independently.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FiltersInvisiblePlayersCapsMonstersAt200AndRespectsEventTogglesAsync()
    {
        var bcDef = new MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            GameLevel = 1,
            MaximumPlayerCount = 10,
            Entrance = new ExitGate { Map = this.World.FirstMap.Definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 },
        };
        var game = new MiniGameContext(bcDef, this.World.FirstMap);
        this.Player.SelectedCharacter!.Name = "VisibleHero";
        Assert.That(await game.TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));

        var (hiddenGm, _) = await this.EnterAsync("HiddenGM").ConfigureAwait(false);
        hiddenGm.Account!.State = AccountState.GameMasterInvisible;
        await using var _ = hiddenGm.ConfigureAwait(false);
        Assert.That(await game.TryEnterAsync(hiddenGm).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));

        var (invis, _) = await this.EnterAsync("InvisPlayer").ConfigureAwait(false);
        invis.Attributes!.AddElement(new HNMO.AttributeSystem.ConstantElement(1), Stats.IsInvisible);
        await using var __ = invis.ConfigureAwait(false);
        Assert.That(await game.TryEnterAsync(invis).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));

        var monsterDef = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100), (Stats.Level, 10));
        monsterDef.Number = 77;
        for (var i = 0; i < 215; i++)
        {
            var area = new Model.MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
            var monster = new Monster(area, monsterDef, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock);
            await monster.SpawnAsync().ConfigureAwait(false);
        }

        // Verify filtering via CollectSnapshots directly against a custom manager stub.
        var manager = new FakeMiniGameManager(game);
        var fakeCtx = MiniGameContextProxy.Create(this.World, manager);
        var bcOnly = LiveEventViewService.CollectSnapshots(fakeCtx, new LiveEventViewOptions { Enabled = true, BloodCastleEnabled = true, DevilSquareEnabled = false });
        var bcOff = LiveEventViewService.CollectSnapshots(fakeCtx, new LiveEventViewOptions { Enabled = true, BloodCastleEnabled = false, DevilSquareEnabled = true });

        Assert.Multiple(() =>
        {
            Assert.That(bcOnly, Has.Count.EqualTo(1));
            Assert.That(bcOnly[0].Players.Select(p => p.Name), Is.EqualTo(new[] { "VisibleHero" }));
            Assert.That(bcOnly[0].Monsters, Has.Count.EqualTo(200));
            Assert.That(bcOff, Is.Empty);
        });
    }

    private sealed class FakeMiniGameManager(MiniGameContext bloodCastle) : IMiniGameManager
    {
        public event EventHandler<GameMap>? GameMapCreated { add { } remove { } }

        public event EventHandler<GameMap>? GameMapRemoved { add { } remove { } }

        public IReadOnlyList<GameMap> Maps => [bloodCastle.Map];

        public ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player? requester) => new(bloodCastle);

        public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester) => bloodCastle;

        public IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType)
            => miniGameType == MiniGameType.BloodCastle ? [bloodCastle] : [];

        public ValueTask<bool> TryRejoinAsync(Player player) => new(false);

        public ValueTask<IReadOnlyList<GameMap>> UpdateAsync() => new(this.Maps);

        public ValueTask RemoveAsync(MiniGameContext miniGame) => default;
    }

    public class MiniGameContextProxy : System.Reflection.DispatchProxy
    {
        private IGameContext _inner = null!;
        private IMiniGameManager _miniGames = null!;

        public static IGameContext Create(IGameContext inner, IMiniGameManager miniGames)
        {
            var proxy = Create<IGameContext, MiniGameContextProxy>();
            var impl = (MiniGameContextProxy)(object)proxy;
            impl._inner = inner;
            impl._miniGames = miniGames;
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == $"get_{nameof(IGameContext.MiniGames)}"
                ? this._miniGames
                : targetMethod?.Invoke(this._inner, args);
    }
}
