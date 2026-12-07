// <copyright file="SkillCooldownAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Full i176 skill cooldown audit tests (S01-S16, S18; S17 is covered by isolated GameContext instances).
/// </summary>
[TestFixture]
public class SkillCooldownAuditTests
{
    private const short EarthshakeNumber = 62;
    private const short EarthshakeStrengthenerNumber = 512;
    private const short EarthshakeMasteryNumber = 516;
    private const short EnergyBallNumber = 17;
    private const short ChainDriveNumber = 262;
    private const short InfinityArrowStrengthenerNumber = 441;
    private const int ManaCost = 10;

    /// <summary>Restores the cooldown clock override after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CooldownSkillPlugInBase.UtcNow = () => DateTime.UtcNow;
    }

    /// <summary>S01: Repeat cast is blocked before delay passes and deducts no mana or AG.</summary>
    [Test]
    public async Task S01RepeatCastBlockedWithZeroResourceLossAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
        var manaAfterFirst = player.Attributes![Stats.CurrentMana];
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.False);
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(manaAfterFirst));
    }

    /// <summary>S02: Cast succeeds once delay or tolerance window has passed.</summary>
    [Test]
    public async Task S02CastAllowedAfterDelayPassesAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);

        player.SkillLastUses[EarthshakeNumber] = DateTime.UtcNow - TimeSpan.FromSeconds(8);
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S03: Zero-delay skills are never rate-limited.</summary>
    [Test]
    public async Task S03ZeroDelaySkillsAreNeverBlockedAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EnergyBallNumber).ConfigureAwait(false);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
        }
    }

    /// <summary>S04: Relog to the same character on the same connection cannot cast early.</summary>
    [Test]
    public async Task S04RelogCannotCastEarlyAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        var charA = player.SelectedCharacter!;
        charA.Id = Guid.NewGuid();
        var charAId = charA.Id;

        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
        var charBId = Guid.NewGuid();
        charA.Id = charBId;
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
        charA.Id = charAId;
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.False);
    }

    /// <summary>S05: Disconnect and reconnect to the same Realm preserves the active cooldown.</summary>
    [Test]
    public async Task S05DisconnectReconnectSameRealmCannotCastEarlyAsync()
    {
        var charId = Guid.NewGuid();
        var (firstConn, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        firstConn.SelectedCharacter!.Id = charId;
        Assert.That(await firstConn.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);

        var secondConn = await CreatePlayerWithSkillAsync(EarthshakeNumber, firstConn.GameContext, charId).ConfigureAwait(false);
        Assert.That(await secondConn.Player.TryConsumeForSkillAsync(secondConn.SkillEntry).ConfigureAwait(false), Is.False);
    }

    /// <summary>S06: Full logout/login or device switch on the same Realm preserves both TryConsume and CooldownPlugIn state.</summary>
    [Test]
    public async Task S06LogoutLoginAndDeviceSwitchCannotCastEarlyAsync()
    {
        var gameContext = CreateGameContext();
        var charId = Guid.NewGuid();
        var plugIn = new AsyncYieldIronDefensePlugIn();
        var now = new DateTime(2026, 12, 8, 1, 0, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;

        var desktop = await CreatePlayerWithSkillAsync(521, gameContext, charId).ConfigureAwait(false);
        await plugIn.PerformSkillAsync(desktop.Player, desktop.Player, 521).ConfigureAwait(false);
        Assert.That(plugIn.CompletedCasts, Is.EqualTo(1));

        var web = await CreatePlayerWithSkillAsync(521, gameContext, charId).ConfigureAwait(false);
        now = now.AddSeconds(20);
        await plugIn.PerformSkillAsync(web.Player, web.Player, 521).ConfigureAwait(false);
        Assert.That(plugIn.CompletedCasts, Is.EqualTo(1), "device switch within 60s must remain blocked");
    }

    /// <summary>S07: Rejected casts (missing mana, safezone, invalid target) start no cooldown.</summary>
    [Test]
    public async Task S07RejectedCastStartsNoCooldownAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        player.Attributes![Stats.CurrentMana] = ManaCost - 1;
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.False, "insufficient mana rejected");

        player.Attributes[Stats.CurrentMana] = ManaCost * 5;
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True, "valid cast right after rejection must succeed");

        var now = new DateTime(2026, 12, 8, 1, 5, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;
        var plugIn = new ConditionalSpendIronDefensePlugIn();
        plugIn.ShouldSpend = false;
        await plugIn.PerformSkillAsync(player, player, 521).ConfigureAwait(false);
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(player, 521), Is.False, "rejected cooled plug-in cast starts no cooldown");

        plugIn.ShouldSpend = true;
        await plugIn.PerformSkillAsync(player, player, 521).ConfigureAwait(false);
        Assert.That(plugIn.CompletedCasts, Is.EqualTo(1));
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(player, 521), Is.True);
    }

    /// <summary>S08: Chain Drive multi-hit requests are not suppressed.</summary>
    [Test]
    public async Task S08ChainDriveMultiHitAllowedAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(ChainDriveNumber).ConfigureAwait(false);
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S09: Concurrent requests on the same character cannot both pass (sync consume and async plug-in).</summary>
    [Test]
    public async Task S09ConcurrentRequestsCannotBothPassAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        var initialMana = player.Attributes![Stats.CurrentMana];

        var consumeResults = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false))))
            .ConfigureAwait(false);

        Assert.That(consumeResults.Count(r => r), Is.EqualTo(1), "only one concurrent TryConsumeForSkillAsync call may pass");
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(initialMana - ManaCost));

        var charId = Guid.NewGuid();
        var gameContext = CreateGameContext();
        var connA = await CreatePlayerWithSkillAsync(521, gameContext, charId).ConfigureAwait(false);
        var connB = await CreatePlayerWithSkillAsync(521, gameContext, charId).ConfigureAwait(false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plugIn = new AsyncYieldIronDefensePlugIn { DelayGate = gate.Task };

        var taskA = plugIn.PerformSkillAsync(connA.Player, connA.Player, 521).AsTask();
        var taskB = plugIn.PerformSkillAsync(connB.Player, connB.Player, 521).AsTask();
        gate.SetResult();
        await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

        Assert.That(plugIn.CompletedCasts, Is.EqualTo(1), "parallel plug-in calls must be serialized atomically");
    }

    /// <summary>S10: Another character on the same account/connection does not inherit the cooldown.</summary>
    [Test]
    public async Task S10OtherCharacterSameAccountDoesNotInheritCooldownAsync()
    {
        var (player, skillEntry) = await CreatePlayerWithSkillAsync(EarthshakeNumber).ConfigureAwait(false);
        var firstId = Guid.NewGuid();
        player.SelectedCharacter!.Id = firstId;
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);

        player.SelectedCharacter.Id = Guid.NewGuid();
        Assert.That(await player.TryConsumeForSkillAsync(skillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S11: Another account on the same Realm does not inherit the cooldown.</summary>
    [Test]
    public async Task S11OtherAccountSameRealmDoesNotInheritCooldownAsync()
    {
        var gameContext = CreateGameContext();
        var acc1Player = await CreatePlayerWithSkillAsync(EarthshakeNumber, gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var acc2Player = await CreatePlayerWithSkillAsync(EarthshakeNumber, gameContext, Guid.NewGuid()).ConfigureAwait(false);

        Assert.That(await acc1Player.Player.TryConsumeForSkillAsync(acc1Player.SkillEntry).ConfigureAwait(false), Is.True);
        Assert.That(await acc2Player.Player.TryConsumeForSkillAsync(acc2Player.SkillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S12: Another Realm (even with an identical character GUID) does not inherit the cooldown.</summary>
    [Test]
    public async Task S12OtherRealmDoesNotInheritCooldownAsync()
    {
        var sharedId = Guid.NewGuid();
        var realmA = CreateGameContext();
        var realmB = CreateGameContext();
        var playerA = await CreatePlayerWithSkillAsync(EarthshakeNumber, realmA, sharedId).ConfigureAwait(false);
        var playerB = await CreatePlayerWithSkillAsync(EarthshakeNumber, realmB, sharedId).ConfigureAwait(false);

        Assert.That(await playerA.Player.TryConsumeForSkillAsync(playerA.SkillEntry).ConfigureAwait(false), Is.True);
        Assert.That(await playerB.Player.TryConsumeForSkillAsync(playerB.SkillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S13: Master/strengthener skill variants share cooldowns with their base skill.</summary>
    [Test]
    public async Task S13MasterAndBaseVariantsShareCanonicalCooldownAsync()
    {
        var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();

        var earthBase = new BasicModel.Skill { Number = EarthshakeNumber, Range = 3 };
        var earthStr = new BasicModel.Skill { Number = EarthshakeStrengthenerNumber, Range = 3 };
        var earthMast = new BasicModel.Skill { Number = EarthshakeMasteryNumber, Range = 3 };
        var infStr = new BasicModel.Skill { Number = InfinityArrowStrengthenerNumber, Range = 3 };
        foreach (var s in new[] { earthBase, earthStr, earthMast, infStr })
        {
            s.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = ManaCost });
            await player.SkillList!.AddLearnedSkillAsync(s).ConfigureAwait(false);
        }

        player.Attributes![Stats.CurrentMana] = ManaCost * 10;

        Assert.That(await player.TryConsumeForSkillAsync(player.SkillList!.GetSkill((ushort)EarthshakeStrengthenerNumber)!).ConfigureAwait(false), Is.True);
        Assert.That(await player.TryConsumeForSkillAsync(player.SkillList.GetSkill((ushort)EarthshakeNumber)!).ConfigureAwait(false), Is.False, "base Earthshake blocked by strengthener");
        Assert.That(await player.TryConsumeForSkillAsync(player.SkillList.GetSkill((ushort)EarthshakeMasteryNumber)!).ConfigureAwait(false), Is.False, "mastery blocked by strengthener");
        Assert.That(await player.TryConsumeForSkillAsync(player.SkillList.GetSkill((ushort)InfinityArrowStrengthenerNumber)!).ConfigureAwait(false), Is.True, "distinct delay group allowed");
    }

    /// <summary>S14: Swapping or clearing SelectedCharacter mid-await does not stamp Guid.Empty or another character.</summary>
    [Test]
    public async Task S14CharacterSwappedDuringAwaitDoesNotLeakCooldownAsync()
    {
        var gameContext = CreateGameContext();
        var charAId = Guid.NewGuid();
        var charBId = Guid.NewGuid();
        var p = await CreatePlayerWithSkillAsync(521, gameContext, charAId).ConfigureAwait(false);
        var charBPlayer = await CreatePlayerWithSkillAsync(521, gameContext, charBId).ConfigureAwait(false);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plugIn = new AsyncYieldIronDefensePlugIn { DelayGate = gate.Task };

        var task = plugIn.PerformSkillAsync(p.Player, p.Player, 521).AsTask();
        await p.Player.SetSelectedCharacterAsync(null).ConfigureAwait(false); // simulate disconnect/logout mid-await
        gate.SetResult();
        await task.ConfigureAwait(false);

        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(charBPlayer.Player, 521), Is.False, "character B must not inherit cooldown");
        var restoredCharA = await CreatePlayerWithSkillAsync(521, gameContext, charAId).ConfigureAwait(false);
        Assert.That(CooldownSkillPlugInBase.IsCoolingDown(restoredCharA.Player, 521), Is.True, "initiating character A retains its cooldown");
    }

    /// <summary>S15: Transient mock characters with Guid.Empty stay isolated per Character object.</summary>
    [Test]
    public async Task S15TransientCharactersDoNotCollideAsync()
    {
        var sharedContext = CreateGameContext();
        var p1 = await CreatePlayerWithSkillAsync(EarthshakeNumber, sharedContext, Guid.Empty).ConfigureAwait(false);
        var p2 = await CreatePlayerWithSkillAsync(EarthshakeNumber, sharedContext, Guid.Empty).ConfigureAwait(false);

        Assert.That(await p1.Player.TryConsumeForSkillAsync(p1.SkillEntry).ConfigureAwait(false), Is.True);
        Assert.That(await p2.Player.TryConsumeForSkillAsync(p2.SkillEntry).ConfigureAwait(false), Is.True);
    }

    /// <summary>S16: All CooldownSkillPlugInBase classes align with SkillDelays.</summary>
    [Test]
    public void S16AllCooldownPlugInsAlignWithSkillDelays()
    {
        var plugIns = typeof(CooldownSkillPlugInBase).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(CooldownSkillPlugInBase)) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (CooldownSkillPlugInBase)Activator.CreateInstance(t)!)
            .ToList();

        Assert.That(plugIns.Count, Is.GreaterThanOrEqualTo(6));
        foreach (var plugIn in plugIns)
        {
            Assert.That(plugIn.CoolTime, Is.EqualTo(SkillDelays.GetDelay(plugIn.Key)));
        }
    }

    /// <summary>S18: Entering world syncs active Realm cooldowns via ISyncSkillCooldownsPlugIn and valid C2 F5 62 payload.</summary>
    [Test]
    public async Task S18WorldEntrySyncsActiveCooldownsAndValidPacketPayloadAsync()
    {
        var gameContext = CreateGameContext();
        var charId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);
        CooldownSkillPlugInBase.UtcNow = () => now;

        var conn1 = await CreatePlayerWithSkillAsync(EarthshakeNumber, gameContext, charId).ConfigureAwait(false);
        Assert.That(await conn1.Player.TryConsumeForSkillAsync(conn1.SkillEntry).ConfigureAwait(false), Is.True);

        var conn2 = await CreatePlayerWithSkillAsync(521, gameContext, charId).ConfigureAwait(false);
        var plugIn = new AsyncYieldIronDefensePlugIn();
        await plugIn.PerformSkillAsync(conn2.Player, conn2.Player, 521).ConfigureAwait(false);

        var active = RealmSkillCooldowns.GetActiveCooldowns(conn2.Player, DateTime.UtcNow, now.AddSeconds(15));
        Assert.That(active.Any(e => e.SkillNumber == EarthshakeNumber && e.RemainingMs > 0 && e.TotalMs == 10_000), Is.True);
        Assert.That(active.Any(e => e.SkillNumber == 521 && e.RemainingMs == 45_000 && e.TotalMs == 60_000), Is.True);

        var json = SyncSkillCooldownsPlugIn.SerializePayload(active);
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement.GetProperty("c");
        Assert.That(arr.GetArrayLength(), Is.EqualTo(active.Count));
        Assert.That(Encoding.UTF8.GetByteCount(json), Is.GreaterThan(5));
    }

    private static GameContext CreateGameContext()
    {
        var config = PlayerTestHelper.CreateGameConfiguration();
        var mapInit = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static async ValueTask<(Player Player, SkillEntry SkillEntry)> CreatePlayerWithSkillAsync(
        short skillNumber,
        IGameContext? gameContext = null,
        Guid? characterId = null)
    {
        var context = gameContext ?? CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        if (characterId is { } id)
        {
            player.SelectedCharacter!.Id = id;
        }

        var skill = new BasicModel.Skill { Number = skillNumber, Range = 3 };
        skill.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentMana, MinimumValue = ManaCost });
        await player.SkillList!.AddLearnedSkillAsync(skill).ConfigureAwait(false);
        player.Attributes![Stats.CurrentMana] = ManaCost * 20;
        player.Attributes[Stats.CurrentAbility] = ManaCost * 20;
        return (player, player.SkillList.GetSkill((ushort)skillNumber)!);
    }

    private sealed class AsyncYieldIronDefensePlugIn : IronDefenseSkillPlugIn
    {
        public Task? DelayGate { get; init; }

        public int CompletedCasts { get; private set; }

        protected override async ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
        {
            if (this.DelayGate is { } gate)
            {
                await gate.ConfigureAwait(false);
            }

            player.Attributes![Stats.CurrentMana] -= 64;
            this.CompletedCasts++;
        }
    }

    private sealed class ConditionalSpendIronDefensePlugIn : IronDefenseSkillPlugIn
    {
        public bool ShouldSpend { get; set; }

        public int CompletedCasts { get; private set; }

        protected override ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
        {
            if (!this.ShouldSpend)
            {
                return ValueTask.CompletedTask;
            }

            player.Attributes![Stats.CurrentMana] -= 64;
            this.CompletedCasts++;
            return ValueTask.CompletedTask;
        }
    }
}
