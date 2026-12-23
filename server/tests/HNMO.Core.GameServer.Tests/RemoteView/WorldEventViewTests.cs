// <copyright file="WorldEventViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.GameLogic;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the client gets to know about the events in Crywolf and Raklion.</summary>
[TestFixture]
internal class WorldEventViewTests : ViewTestBase
{
    /// <summary>How far the event in Crywolf is.</summary>
    [Test]
    public async Task CrywolfStateAsync()
    {
        foreach (var (occupation, i) in new[] { CrywolfOccupationState.Peace, CrywolfOccupationState.Occupied, CrywolfOccupationState.War }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowStateAsync(occupation, CrywolfState.Ready)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 BD 00 {i:X2} 03")));
        }

        foreach (var (state, i) in new[] { CrywolfState.None, CrywolfState.Notify1, CrywolfState.Notify2, CrywolfState.Ready, CrywolfState.Start, CrywolfState.End, CrywolfState.EndCycle }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowStateAsync(CrywolfOccupationState.War, state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 BD 00 02 {i:X2}")));
        }

        Assert.That(await ShowAsync(x => x.ShowStatueAndAltarsAsync(258, [1, 2, 3, 4, 5])).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BD 02 02010000 01 02 03 04 05 000000")));
        Assert.That(await ShowAsync(x => x.ShowStatueAndAltarsAsync(-1, [1, 2])).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 BD 02 00000000 01 02 00 00 00 000000")));
        Assert.That(await ShowAsync(x => x.ShowContractResultAsync(true, 4, 0x11)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 BD 03 01 11 0141")));
        Assert.That(await ShowAsync(x => x.ShowContractResultAsync(false, 0, 0x30)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 BD 03 00 30 013D")));

        Task<byte[]> ShowAsync(Func<ICrywolfEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>The time without its seconds. The first one is the example of the specification.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <param name="hours">The hours.</param>
    /// <param name="minutes">The minutes.</param>
    [TestCase(880, 0, 14)]
    [TestCase(59, 0, 0)]
    [TestCase((26 * 3600) + 61, 26, 1)]
    [TestCase(300 * 3600, 255, 0)]
    [TestCase(-120, 0, 0)]
    public async Task CrywolfTimeAsync(int seconds, int hours, int minutes)
        => Assert.That(await this.ShowOneAsync<ICrywolfEventViewPlugIn>(x => x.ShowRemainingTimeAsync(TimeSpan.FromSeconds(seconds))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 BD 04 {hours:X2} {minutes:X2}")));

    /// <summary>The army and the results of the event in Crywolf.</summary>
    [Test]
    public async Task CrywolfFightAsync()
    {
        Assert.That(await ShowAsync(x => x.ShowBossMonsterInfoAsync(99, 256)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C BD 05 63000000 FF 000000")));
        Assert.That(await ShowAsync(x => x.ShowBossMonsterInfoAsync(-1, 12)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C BD 05 00000000 0C 000000")));
        Assert.That(await ShowAsync(x => x.ShowPersonalRankAsync(4, 1_800_000)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0C BD 07 04 000000 40771B00")));
        Assert.That(await ShowAsync(x => x.ShowChaosRateBenefitAsync(5)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 BD 09 05")));
        Assert.That(await ShowAsync(x => x.ShowHeroListAsync([])).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 BD 08 00")));
        Assert.That(await ShowAsync(x => x.ShowHeroListAsync([new("Somebody12", 258, 10), new("Second", -1, 4)])).ConfigureAwait(false), Is.EqualTo(Hex(
            $"C1 2D BD 08 02 00 {Text("Somebody12", 11)} 02010000 0A 000000 01 {Text("Second", 11)} 00000000 04 000000")));
        var many = await ShowAsync(x => x.ShowHeroListAsync([.. Enumerable.Repeat(new CrywolfHero("Name", 1, 2), 13)])).ConfigureAwait(false);
        Assert.That((many.Length, many[4], many[^20]), Is.EqualTo((245, 12, 11)));

        Task<byte[]> ShowAsync(Func<ICrywolfEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>What monsters and other things do in Crywolf.</summary>
    [Test]
    public async Task CrywolfObjectsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var ballista = new NonPlayerCharacter(new Model.MonsterSpawnArea(), new Model.MonsterDefinition { Number = 258 }, this.World.FirstMap) { Position = new Point(101, 110), Id = 0x0506 };
        var monster = await this.EnterOtherAsync(0x0304).ConfigureAwait(false);
        Assert.That(await ShowAsync(x => x.ShowBallistaAttackAsync(ballista, new(10, 20))).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A BD 0C 0102 65 6E 0A 14")));
        Assert.That(await ShowAsync(x => x.ShowMonsterSkillAsync(monster, this.Player, 257)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 0101 00 0403 0002")));
        Assert.That(await ShowAsync(x => x.ShowMonsterSkillAsync(monster, ballista, 257)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 0101 00 0403 0605")));
        Assert.That(await ShowAsync(x => x.ShowEffectAsync(ballista, (CrywolfEffect)7, true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 01 0506 07")));
        Assert.That(await ShowAsync(x => x.ShowEffectAsync(ballista, (CrywolfEffect)7, false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 07 07 00 0506 07")));

        Task<byte[]> ShowAsync(Func<ICrywolfEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>The event in Raklion. A state of the fight against Selupan is shown as the detail of its own state.</summary>
    [Test]
    public async Task RaklionAsync()
    {
        foreach (var (state, i) in new[] { RaklionState.Idle, RaklionState.Notify1, RaklionState.Standby, RaklionState.Notify2, RaklionState.Ready, RaklionState.StartBattle, RaklionState.Notify3, RaklionState.CloseGate, RaklionState.AllUserDie, RaklionState.Notify4, RaklionState.End }.Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowStateInfoAsync(state, SelupanState.Pattern1, true, TimeSpan.FromSeconds(257.5))).ConfigureAwait(false), Is.EqualTo(Hex($"C1 0C D1 10 {i:X2} 02 01 00 02010000")));
            Assert.That(await ShowAsync(x => x.ShowCurrentStateAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 D1 11 {i:X2} 00")));
            Assert.That(await ShowAsync(x => x.ShowStateChangeAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 D1 12 {i:X2} 00")));
        }

        Assert.That((await ShowAsync(x => x.ShowStateInfoAsync(default, default, false, TimeSpan.FromSeconds(-1))).ConfigureAwait(false))[4..], Is.EqualTo(new byte[8]));
        foreach (var (state, i) in Enum.GetValues<SelupanState>().Select((x, i) => (x, i)))
        {
            Assert.That(await ShowAsync(x => x.ShowSelupanStateAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex($"C1 06 D1 12 0B {i:X2}")));
        }

        Assert.That(await ShowAsync(x => x.ShowBattleResultAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 13 01")));
        Assert.That(await ShowAsync(x => x.ShowBattleResultAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 D1 13 00")));

        Task<byte[]> ShowAsync(Func<IRaklionEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    /// <summary>The skills in Raklion. Without a target, Selupan is its own one.</summary>
    [Test]
    public async Task RaklionSkillsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var selupan = await this.EnterOtherAsync(0x0304).ConfigureAwait(false);
        Assert.That(await ShowAsync(x => x.ShowSelupanSkillAsync(selupan, this.Player, SelupanSkill.Fall)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 00D5 00 0403 0002")));
        Assert.That(await ShowAsync(x => x.ShowSelupanSkillAsync(selupan, null, SelupanSkill.Fall)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 00D5 00 0403 0403")));
        Assert.That(await ShowAsync(x => x.ShowIronKnightStabAsync(selupan, this.Player)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0A 69 0021 00 0403 0002")));

        Task<byte[]> ShowAsync(Func<IRaklionEventViewPlugIn, ValueTask> action) => this.ShowOneAsync(action);
    }

    private static string Text(string text, int length) => Convert.ToHexString([.. System.Text.Encoding.UTF8.GetBytes(text), .. new byte[length - text.Length]]);

    private async Task<Player> EnterOtherAsync(ushort id)
    {
        var (other, _) = await this.World.EnterAsync(this.World.Character(130, 140)).ConfigureAwait(false);
        other.Id = id;
        return other;
    }
}
