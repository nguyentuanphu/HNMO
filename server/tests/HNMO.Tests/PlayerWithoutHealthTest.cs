// <copyright file="PlayerWithoutHealthTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Frozen;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that a character which has no health left is dead, and that a living character has health, also on the screen
/// of the player.
/// </summary>
[TestFixture]
public class PlayerWithoutHealthTest
{
    private const float ValueWhichIsNoNumber = float.NaN;

    /// <summary>A character which was saved without health (the player left while it was dead) has health in the next visit.</summary>
    /// <param name="savedHealth">The saved health.</param>
    [TestCase(0f)]
    [TestCase(-120f)]
    [TestCase(0.4f)]
    [TestCase(ValueWhichIsNoNumber)]
    public async Task CharacterSavedWithoutHealthEntersWithHealthAsync(float savedHealth)
    {
        var (player, _) = await CreatePlayerAsync(savedHealth: savedHealth).ConfigureAwait(false);

        AssertLivesWithFullHealth(player);
    }

    /// <summary>A character which was saved with some health keeps it.</summary>
    [Test]
    public async Task CharacterSavedWithHealthKeepsItAsync()
    {
        var (player, _) = await CreatePlayerAsync(savedHealth: 7).ConfigureAwait(false);

        Assert.That(player.Attributes![Stats.CurrentHealth], Is.EqualTo(7));
    }

    /// <summary>A hit which takes the last health while the map changes doesn't leave a living character without health.</summary>
    /// <param name="olderClient">If set to <c>true</c>, the client has a separate message for the respawn.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LastHitDuringMapChangeAsync(bool olderClient)
    {
        var (player, otherMap) = await CreatePlayerAsync(olderClient).ConfigureAwait(false);
        await player.WarpToAsync(CreateGate(otherMap)).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap), "test setup");

        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.CurrentHealth], Is.LessThan(1), "test setup");
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        AssertLivesWithFullHealth(player);
    }

    /// <summary>A dead character which is moved to another map before its respawn, e.g. at the end of an event, lives there with health.</summary>
    /// <param name="isRespawnMove">If set to <c>true</c>, it's moved like at a respawn.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DeadCharacterIsMovedAsync(bool isRespawnMove)
    {
        var (player, otherMap) = await CreatePlayerAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMinutes(5);
        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead), "test setup");

        await (isRespawnMove ? player.RespawnAtAsync(CreateGate(otherMap)) : player.WarpToAsync(CreateGate(otherMap))).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        AssertLivesWithFullHealth(player);
    }

    /// <summary>The same for a client which has a separate message for the respawn.</summary>
    [Test]
    public async Task DeadCharacterOfOlderClientIsMovedAsync()
    {
        var (player, otherMap) = await CreatePlayerAsync(true).ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMinutes(5);
        await player.KillInstantlyAsync().ConfigureAwait(false);

        await player.RespawnAtAsync(CreateGate(otherMap)).ConfigureAwait(false);

        AssertLivesWithFullHealth(player);
    }

    /// <summary>
    /// The client's message that it's ready arrives in the moment when another map change begins (e.g. a respawn right after
    /// a warp). The player must not stay in the state of the map change: it could fight on the map, but never die.
    /// </summary>
    /// <param name="isRespawnMove">If set to <c>true</c>, it's moved like at a respawn.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EarlyReadyMessageDoesNotMakeImmortalAsync(bool isRespawnMove)
    {
        var (player, otherMap) = await CreatePlayerAsync().ConfigureAwait(false);
        var (attacker, _) = await CreatePlayerAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMinutes(5);
        player.PlayerState.StateChanges += async args =>
        {
            if (args.NextState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        };

        await (isRespawnMove ? player.RespawnAtAsync(CreateGate(otherMap)) : player.WarpToAsync(CreateGate(otherMap))).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.PlayerState.CurrentState, player.IsAlive), Is.EqualTo((PlayerState.EnteredWorld, true)));

        await player.ApplyPoisonDamageAsync(attacker, 1_000_000).ConfigureAwait(false);
        Assert.That((player.PlayerState.CurrentState, player.IsAlive), Is.EqualTo((PlayerState.Dead, false)));
    }

    /// <summary>Whoever stands on a map dies by a deadly hit, also when its state wasn't set back after a map change.</summary>
    /// <param name="isReadyRepeated">If set to <c>true</c>, the client says again that it's ready, which sets the state right.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PlayerOnMapDiesInStateOfMapChangeAsync(bool isReadyRepeated)
    {
        var (player, _) = await CreatePlayerAsync().ConfigureAwait(false);
        var (attacker, _) = await CreatePlayerAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMinutes(5);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.ChangingMap).ConfigureAwait(false), Is.True, "test setup");
        if (isReadyRepeated)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        }

        await player.ApplyPoisonDamageAsync(attacker, 1_000_000).ConfigureAwait(false);

        Assert.That((player.PlayerState.CurrentState, player.IsAlive), Is.EqualTo((PlayerState.Dead, false)));
    }

    /// <summary>A map change doesn't heal.</summary>
    [Test]
    public async Task MapChangeDoesNotHealAsync()
    {
        var (player, otherMap) = await CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.CurrentHealth] = 1;

        await player.WarpToAsync(CreateGate(otherMap)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(1));
    }

    /// <summary>A health value which isn't a number doesn't make immortal: the next hit kills.</summary>
    [Test]
    public async Task InvalidHealthIsFatalAsync()
    {
        var (player, _) = await CreatePlayerAsync().ConfigureAwait(false);
        var (attacker, _) = await CreatePlayerAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMinutes(5);
        player.Attributes![Stats.CurrentHealth] = ValueWhichIsNoNumber;

        await player.ApplyPoisonDamageAsync(attacker, 1).ConfigureAwait(false);

        Assert.That((player.PlayerState.CurrentState, player.IsAlive), Is.EqualTo((PlayerState.Dead, false)));
    }

    /// <summary>An invalid value of an attribute can be replaced.</summary>
    [Test]
    public void InvalidValueCanBeReplaced()
    {
        var attribute = new StatAttribute(Stats.CurrentHealth, ValueWhichIsNoNumber);

        attribute.Value = 100;

        Assert.That(attribute.Value, Is.EqualTo(100));
    }

    /// <summary>The Electric Spike costs party members health, but never the last point: nobody would handle their death.</summary>
    /// <param name="health">The health before.</param>
    /// <param name="expected">The health afterwards.</param>
    [TestCase(100f, 80f)]
    [TestCase(1.2f, 1f)]
    [TestCase(1f, 1f)]
    [TestCase(0f, 0f)]
    public async Task ElectricSpikeLeavesPartyMembersAliveAsync(float health, float expected)
    {
        var (player, _) = await CreatePlayerAsync().ConfigureAwait(false);
        var (member, _) = await CreatePlayerAsync().ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(member).ConfigureAwait(false);
        member.Observers.Add(player);
        player.Attributes![Stats.NearbyPartyMemberCount] = 1;
        member.Attributes![Stats.CurrentHealth] = health;

        AreaSkillAttackAction.ApplyElectricSpikePartyCost(player, 1);

        Assert.That(member.Attributes[Stats.CurrentHealth], Is.EqualTo(expected).Within(0.001f));
    }

    /// <summary>The player sees 0 health only when nothing is left, in the messages of the desktop and web client (106) and of older clients.</summary>
    /// <param name="season">The season of the client.</param>
    /// <param name="health">The health.</param>
    /// <param name="expected">The sent health.</param>
    [TestCase((byte)106, 0.4f, 1u)]
    [TestCase((byte)106, 52.3f, 52u)]
    [TestCase((byte)106, 53f, 53u)]
    [TestCase((byte)106, 0f, 0u)]
    [TestCase((byte)106, -12.5f, 0u)]
    [TestCase((byte)106, 290505f, 290505u)]
    [TestCase((byte)6, 0.4f, 1u)]
    [TestCase((byte)6, 52.3f, 52u)]
    [TestCase((byte)6, 0f, 0u)]
    [TestCase((byte)6, -12.5f, 0u)]
    [TestCase((byte)6, 290505f, 65535u)]
    public async Task SentHealthIsZeroOnlyWithoutHealthAsync(byte season, float health, uint expected)
    {
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            new ClientVersion(season, 3, ClientLanguage.Invariant), 0, enterOnStage: false).ConfigureAwait(false);
        player.Attributes![Stats.CurrentHealth] = health;
        output.SetLength(0);
        await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(p => p.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        var information = MapDiscriminatorRemoteViewTests.ReadPackets(output).Single(p => p[2] == 0xF3 && p[3] == 0x03);

        output.SetLength(0);
        IUpdateStatsPlugIn updateStats = season == 106 ? new UpdateStatsExtendedPlugIn(player) : new UpdateStatsPlugIn(player);
        await updateStats.UpdateStatsAsync(Stats.CurrentHealth, health).ConfigureAwait(false);
        Assert.That(() => output.Length, Is.GreaterThan(0).After(10_000, 20), "test setup");
        var current = MapDiscriminatorRemoteViewTests.ReadPackets(output).Single();

        Assert.Multiple(() =>
        {
            Assert.That(season == 106 ? new CurrentStatsExtendedRef(current).Health : new CurrentHealthAndShieldRef(current).Health, Is.EqualTo(expected), "change of the health");
            Assert.That(season == 106 ? new CharacterInformationExtendedRef(information).CurrentHealth : new CharacterInformationRef(information).CurrentHealth, Is.EqualTo(expected), "character information");
            Assert.That(Math.Min(player.CurrentHealth, season == 106 ? uint.MaxValue : ushort.MaxValue), Is.EqualTo(expected), "party");
        });
    }

    /// <summary>A change of the health while the previous one is sent isn't lost: otherwise, the player keeps seeing the older value.</summary>
    [Test]
    public async Task ChangeDuringTheUpdateIsSentAsync()
    {
        var (player, _, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            new ClientVersion(106, 3, ClientLanguage.Invariant), 0, enterOnStage: false).ConfigureAwait(false);
        var isSending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shownHealth = -1f;
        using var updateStats = new TestUpdateStatsPlugIn(player, async p =>
        {
            shownHealth = p.Attributes![Stats.CurrentHealth];
            isSending.TrySetResult();
            await isSent.Task.ConfigureAwait(false);
        });
        player.Attributes![Stats.CurrentHealth] = 0;
        await updateStats.UpdateStatsAsync(Stats.CurrentHealth, 0).ConfigureAwait(false);
        await isSending.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(shownHealth, Is.Zero, "test setup");

        player.Attributes[Stats.CurrentHealth] = 100;
        await updateStats.UpdateStatsAsync(Stats.CurrentHealth, 100).ConfigureAwait(false);
        isSent.SetResult();

        Assert.That(() => shownHealth, Is.EqualTo(100).After(3_000, 20));
    }

    private static void AssertLivesWithFullHealth(Player player)
    {
        Assert.Multiple(() =>
        {
            Assert.That((player.PlayerState.CurrentState, player.IsAlive), Is.EqualTo((PlayerState.EnteredWorld, true)));
            Assert.That(player.Attributes![Stats.MaximumHealth], Is.GreaterThan(1), "test setup");
            Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(player.Attributes[Stats.MaximumHealth]));
        });
    }

    private static ExitGate CreateGate(GameMapDefinition map) => new BasicModel.ExitGate { Map = map, X1 = 50, X2 = 50, Y1 = 50, Y2 = 50 };

    private static async Task<(Player Player, GameMapDefinition OtherMap)> CreatePlayerAsync(bool olderClient = false, float savedHealth = 100)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var firstMap = gameContext.Configuration.Maps.Single();
        var otherMap = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 1, TerrainData = new byte[ushort.MaxValue + 3] };
        gameContext.Configuration.Maps.Add(otherMap);
        firstMap.IsActive = otherMap.IsActive = true;
        firstMap.SafezoneMap = otherMap;
        otherMap.ExitGates.Add(new BasicModel.ExitGate { Map = otherMap, IsSpawnGate = true, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120 });

        var player = new TestPlayer(gameContext, olderClient);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.Name = "Victim";
        var health = character.Attributes.First(a => a.Definition == Stats.CurrentHealth);
        character.Attributes.Remove(health);
        character.Attributes.Add(new StatAttribute(Stats.CurrentHealth, savedHealth));
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        if (player.CurrentMap is null)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        player.IsAlive = true;
        return (player, otherMap);
    }

    private sealed class TestPlayer(IGameContext gameContext, bool olderClient) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new ViewContainer(olderClient);

        private sealed class ViewContainer(bool olderClient) : ICustomPlugInContainer<IViewPlugIn>
        {
            private readonly MockViewPlugInContainer _mocks = new();

            public T? GetPlugIn<T>()
                where T : class, IViewPlugIn
                => !olderClient && typeof(T) == typeof(IRespawnAfterDeathPlugIn) ? null : this._mocks.GetPlugIn<T>();
        }
    }

    private sealed class TestUpdateStatsPlugIn(RemotePlayer player, Func<RemotePlayer, ValueTask> action)
        : UpdateStatsBasePlugIn(player, new Dictionary<AttributeDefinition, Func<RemotePlayer, ValueTask>> { { Stats.CurrentHealth, action } }.ToFrozenDictionary());
}
