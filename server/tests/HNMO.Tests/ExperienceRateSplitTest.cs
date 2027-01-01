// <copyright file="ExperienceRateSplitTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.InteropServices;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for experience rate splitting between normal and master experience.
/// </summary>
[TestFixture]
public class ExperienceRateSplitTest
{
    /// <summary>
    /// Verifies that master classes receive master experience at the global master rate,
    /// while non-master classes receive normal experience.
    /// </summary>
    [Test]
    public async ValueTask SoloKillUsesMasterExperienceRateForMasterClassesAsync()
    {
        var masterContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 5.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200);
        var normalContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 5.0f,
            maximumLevel: 11,
            maximumMasterLevel: 200);

        var masterPlayer = await this.CreatePlayerAsync(masterContext, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);
        var normalPlayer = await this.CreatePlayerAsync(normalContext, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var killedObject = CreateKilledObject(level: 100);

        var masterGained = await masterPlayer.AddExpAfterKillAsync(killedObject.Object).ConfigureAwait(false);
        var normalGained = await normalPlayer.AddExpAfterKillAsync(killedObject.Object).ConfigureAwait(false);

        Assert.That(masterGained, Is.GreaterThan(0));
        Assert.That(normalGained, Is.GreaterThan(0));
        Assert.That(masterGained, Is.GreaterThan(normalGained * 3));
        Assert.That(masterPlayer.SelectedCharacter!.MasterExperience, Is.EqualTo(masterGained));
        Assert.That(normalPlayer.SelectedCharacter!.Experience, Is.EqualTo(normalGained));
    }

    /// <summary>
    /// Verifies that the server experience rate is correctly applied to master experience gains.
    /// </summary>
    [Test]
    public async ValueTask SoloKillAppliesServerExperienceRateToMasterExperienceAsync()
    {
        var highRateContext = this.CreateGameServerContext(
            normalExperienceRate: 3.0f,
            globalMasterExperienceRate: 2.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200);
        var baseRateContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 2.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200);

        var highRatePlayer = await this.CreatePlayerAsync(highRateContext, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);
        var baseRatePlayer = await this.CreatePlayerAsync(baseRateContext, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);
        var killedObject = CreateKilledObject(level: 100);

        var highRateGain = await highRatePlayer.AddExpAfterKillAsync(killedObject.Object).ConfigureAwait(false);
        var baseRateGain = await baseRatePlayer.AddExpAfterKillAsync(killedObject.Object).ConfigureAwait(false);

        Assert.That(highRateGain, Is.GreaterThan(0));
        Assert.That(baseRateGain, Is.GreaterThan(0));
        Assert.That(highRateGain, Is.GreaterThan(baseRateGain * 2));
    }

    /// <summary>
    /// Verifies that party experience distribution applies master experience rates for master class members.
    /// </summary>
    [Test]
    public async ValueTask PartyDistributionUsesMasterExperienceRateForMasterMembersAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 4.0f,
            maximumLevel: 3,
            maximumMasterLevel: 200);

        var masterPlayer = await this.CreatePlayerAsync(context, level: 3, totalLevel: 2, isMasterClass: true).ConfigureAwait(false);
        var normalPlayer = await this.CreatePlayerAsync(context, level: 2, totalLevel: 2, isMasterClass: false).ConfigureAwait(false);

        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(masterPlayer).ConfigureAwait(false);
        await party.AddAsync(normalPlayer).ConfigureAwait(false);
        await masterPlayer.AddObserverAsync(normalPlayer).ConfigureAwait(false);

        var killedObject = CreateKilledObject(level: 5);
        _ = await party.DistributeExperienceAfterKillAsync(killedObject.Object, masterPlayer).ConfigureAwait(false);

        var masterGained = masterPlayer.SelectedCharacter!.MasterExperience;
        var normalGained = normalPlayer.SelectedCharacter!.Experience;

        Assert.That(masterGained, Is.GreaterThan(0));
        Assert.That(normalGained, Is.GreaterThan(0));
        Assert.That(masterGained, Is.GreaterThan(normalGained * 3));
    }

    /// <summary>
    /// A party member above the experience table keeps its level and experience, and the others get their share: the host
    /// lowered the maximum level (3), or has just raised it again (10) and the table isn't rebuilt yet.
    /// </summary>
    /// <param name="maximumLevel">The maximum level in the configuration; the table is built for 3.</param>
    [TestCase((short)3)]
    [TestCase((short)10)]
    public async ValueTask PartyMemberAboveTheTableDoesNotStopTheOthersAsync(short maximumLevel)
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 3,
            maximumMasterLevel: 200);
        var above = await this.CreatePlayerAsync(context, level: 8, totalLevel: 8, isMasterClass: false).ConfigureAwait(false);
        var normalPlayer = await this.CreatePlayerAsync(context, level: 2, totalLevel: 2, isMasterClass: false).ConfigureAwait(false);
        above.SelectedCharacter!.Experience = 5_000_000;
        context.Configuration.MaximumLevel = maximumLevel;

        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(above).ConfigureAwait(false);
        await party.AddAsync(normalPlayer).ConfigureAwait(false);
        await above.AddObserverAsync(normalPlayer).ConfigureAwait(false);

        _ = await party.DistributeExperienceAfterKillAsync(CreateKilledObject(level: 20).Object, above).ConfigureAwait(false);

        Assert.That(above.Attributes![Stats.Level], Is.EqualTo(8));
        Assert.That(above.SelectedCharacter.Experience, Is.EqualTo(5_000_000));
        Assert.That(normalPlayer.SelectedCharacter!.Experience, Is.GreaterThan(0));
    }

    /// <summary>
    /// Verifies that a party member with master levels, which is still below the maximum level (e.g. after a reset),
    /// gains the same experience as for a solo kill when no other member is in range (see HNMO#1360).
    /// </summary>
    [Test]
    public async ValueTask LonePartyMemberWithMasterLevelsGainsSoloExperienceAsync()
    {
        var soloContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 400,
            maximumMasterLevel: 200);
        var soloPlayer = await this.CreatePlayerAsync(soloContext, level: 10, totalLevel: 210, isMasterClass: true).ConfigureAwait(false);
        var soloGained = await soloPlayer.AddExpAfterKillAsync(CreateKilledObject(level: 100).Object).ConfigureAwait(false);

        var partyContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 400,
            maximumMasterLevel: 200);
        var killer = await this.CreatePlayerAsync(partyContext, level: 10, totalLevel: 210, isMasterClass: true).ConfigureAwait(false);
        var absentMember = await this.CreatePlayerAsync(partyContext, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(killer).ConfigureAwait(false);
        await party.AddAsync(absentMember).ConfigureAwait(false);

        // The other member is out of range, e.g. on another map.
        await killer.RemoveObserverAsync(absentMember).ConfigureAwait(false);

        var shares = await party.DistributeExperienceAfterKillAsync(CreateKilledObject(level: 100).Object, killer).ConfigureAwait(false);

        Assert.That(soloGained, Is.GreaterThan(0));
        Assert.That(shares, Has.Count.EqualTo(1));
        // Within 1, because the party calculates the experience per level as float.
        Assert.That(shares[0].Experience, Is.EqualTo(soloGained).Within(1));
        Assert.That(killer.SelectedCharacter!.Experience, Is.EqualTo(shares[0].Experience));
        Assert.That(absentMember.SelectedCharacter!.Experience, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies that a party of two gets 160 % of the kill's EXP together (Season 6/9 server suites; it was 210 %).
    /// </summary>
    [Test]
    public async ValueTask PartyOfTwoGetsTheSuitesBonusAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 400,
            maximumMasterLevel: 200);
        var first = await this.CreatePlayerAsync(context, level: 100, totalLevel: 100, isMasterClass: false).ConfigureAwait(false);
        var second = await this.CreatePlayerAsync(context, level: 100, totalLevel: 100, isMasterClass: false).ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(first).ConfigureAwait(false);
        await party.AddAsync(second).ConfigureAwait(false);
        await first.AddObserverAsync(second).ConfigureAwait(false);
        var killed = CreateKilledObject(level: 150).Object;

        var shares = await party.DistributeExperienceAfterKillAsync(killed, first).ConfigureAwait(false);

        var expected = killed.CalculateBaseExperience(100) * 1.6;
        Assert.That(shares.Sum(s => (double)s.Experience), Is.EqualTo(expected).Within(2));
    }

    /// <summary>
    /// Verifies the default party bonuses: 100 % alone, 160 / 180 / 200 / 220 % for 2 to 5 members,
    /// 230 / 270 / 300 % for a set party of 3 to 5 members of different classes.
    /// </summary>
    /// <param name="members">The number of members.</param>
    /// <param name="differentClasses">Whether all members have different classes.</param>
    /// <param name="expected">The expected multiplier.</param>
    [TestCase(1, false, 1.0)]
    [TestCase(2, false, 1.6)]
    [TestCase(2, true, 1.6)]
    [TestCase(3, false, 1.8)]
    [TestCase(3, true, 2.3)]
    [TestCase(4, false, 2.0)]
    [TestCase(4, true, 2.7)]
    [TestCase(5, false, 2.2)]
    [TestCase(5, true, 3.0)]
    [TestCase(6, true, 3.0)]
    public void DefaultPartyBonuses(int members, bool differentClasses, double expected)
    {
        var multiplier = HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn.GetPartyExpMultiplier(
            members,
            differentClasses,
            HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn.DefaultPartyExpBonuses);
        Assert.That(multiplier, Is.EqualTo(expected).Within(0.0001));
    }

    /// <summary>
    /// Verifies that the party experience is split by the total levels, so a member with master levels below the
    /// maximum level gets its share of the master levels, too.
    /// </summary>
    [Test]
    public async ValueTask PartyExperienceIsSplitByTotalLevelAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 400,
            maximumMasterLevel: 200);
        var resetMember = await this.CreatePlayerAsync(context, level: 100, totalLevel: 300, isMasterClass: true).ConfigureAwait(false);
        var otherMember = await this.CreatePlayerAsync(context, level: 100, totalLevel: 100, isMasterClass: false).ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(resetMember).ConfigureAwait(false);
        await party.AddAsync(otherMember).ConfigureAwait(false);
        await resetMember.AddObserverAsync(otherMember).ConfigureAwait(false);

        var shares = await party.DistributeExperienceAfterKillAsync(CreateKilledObject(level: 150).Object, resetMember).ConfigureAwait(false);

        var resetShare = shares.First(s => s.Player == resetMember).Experience;
        var otherShare = shares.First(s => s.Player == otherMember).Experience;
        Assert.That(otherShare, Is.GreaterThan(0));
        Assert.That(resetShare, Is.EqualTo(otherShare * 3).Within(3));
    }

    /// <summary>
    /// Verifies that the <see cref="IExperienceCalculationPlugIn"/>s are applied to the experience of
    /// each party member, as for a solo kill. Experience bonuses can be implemented as such a plugin.
    /// </summary>
    /// <param name="isMasterClass">Whether the members gain master experience.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask PartyDistributionAppliesExperienceCalculationPlugInsPerMemberAsync(bool isMasterClass)
    {
        var (withoutBonus, otherWithoutBonus) = await DistributeAsync(registerPlugIn: false).ConfigureAwait(false);
        var (withBonus, otherWithBonus) = await DistributeAsync(registerPlugIn: true).ConfigureAwait(false);

        Assert.That(withoutBonus, Is.GreaterThan(0));
        Assert.That(withBonus, Is.EqualTo(withoutBonus * 2).Within(1));
        Assert.That(otherWithBonus, Is.EqualTo(otherWithoutBonus));

        async ValueTask<(long BonusMember, long OtherMember)> DistributeAsync(bool registerPlugIn)
        {
            var context = this.CreateGameServerContext(
                normalExperienceRate: 1.0f,
                globalMasterExperienceRate: 1.0f,
                maximumLevel: isMasterClass ? (short)3 : (short)400,
                maximumMasterLevel: 200);
            var bonusMember = await this.CreatePlayerAsync(context, level: 3, totalLevel: 3, isMasterClass).ConfigureAwait(false);
            var otherMember = await this.CreatePlayerAsync(context, level: 3, totalLevel: 3, isMasterClass).ConfigureAwait(false);
            if (registerPlugIn)
            {
                context.PlugInManager.RegisterPlugInAtPlugInPoint<IExperienceCalculationPlugIn>(new DoubleExperienceForPlayerPlugIn(bonusMember));
            }

            var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
            await party.AddAsync(bonusMember).ConfigureAwait(false);
            await party.AddAsync(otherMember).ConfigureAwait(false);
            await bonusMember.AddObserverAsync(otherMember).ConfigureAwait(false);

            _ = await party.DistributeExperienceAfterKillAsync(CreateKilledObject(level: 5).Object, bonusMember).ConfigureAwait(false);

            return isMasterClass
                ? (bonusMember.SelectedCharacter!.MasterExperience, otherMember.SelectedCharacter!.MasterExperience)
                : (bonusMember.SelectedCharacter!.Experience, otherMember.SelectedCharacter!.Experience);
        }
    }

    /// <summary>
    /// Verifies that the <see cref="IPlayerGainedExperiencePlugIn"/>s get the experience of each party member, as for
    /// a solo kill. That's how the trainable pets of the Dark Lord gain their share (see HNMO#1374).
    /// A member at the maximum level without the master quest gains nothing, so it isn't reported.
    /// </summary>
    /// <param name="isMasterClass">Whether the members gain master experience.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask PartyDistributionReportsGainedExperiencePerMemberAsync(bool isMasterClass)
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 3,
            maximumMasterLevel: 200);
        var gainingMember = await this.CreatePlayerAsync(context, level: isMasterClass ? (short)3 : (short)2, totalLevel: 3, isMasterClass).ConfigureAwait(false);
        var maxedMember = await this.CreatePlayerAsync(context, level: 3, totalLevel: 3, isMasterClass: false).ConfigureAwait(false);
        var plugIn = new ExperienceRecordingPlugIn();
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerGainedExperiencePlugIn>(plugIn);

        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(gainingMember).ConfigureAwait(false);
        await party.AddAsync(maxedMember).ConfigureAwait(false);
        await gainingMember.AddObserverAsync(maxedMember).ConfigureAwait(false);

        var killedObject = CreateKilledObject(level: 5).Object;
        var shares = await party.DistributeExperienceAfterKillAsync(killedObject, gainingMember).ConfigureAwait(false);

        Assert.That(plugIn.Gains, Has.Count.EqualTo(1));
        Assert.That(plugIn.Gains[0].Player, Is.SameAs(gainingMember));
        Assert.That(plugIn.Gains[0].Experience, Is.GreaterThan(0).And.EqualTo(shares.First(s => s.Player == gainingMember).Experience));
        Assert.That(plugIn.Gains[0].KilledObject, Is.SameAs(killedObject));
        Assert.That(plugIn.Gains[0].IsMasterExperience, Is.EqualTo(isMasterClass));
    }

    /// <summary>
    /// Verifies that a party member at the maximum level without the master quest still gets a
    /// money basis. It gains no experience, but the money drop is derived from that value, and a
    /// solo kill returns it too - so returning zero would leave it without any zen in a party.
    /// </summary>
    [Test]
    public async ValueTask MaxLevelMemberWithoutMasterQuestStillHasMoneyBasisAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 3,
            maximumMasterLevel: 200);

        var maxedPlayer = await this.CreatePlayerAsync(context, level: 3, totalLevel: 3, isMasterClass: false).ConfigureAwait(false);
        var levelingPlayer = await this.CreatePlayerAsync(context, level: 2, totalLevel: 2, isMasterClass: false).ConfigureAwait(false);

        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(maxedPlayer).ConfigureAwait(false);
        await party.AddAsync(levelingPlayer).ConfigureAwait(false);
        await maxedPlayer.AddObserverAsync(levelingPlayer).ConfigureAwait(false);

        var killedObject = CreateKilledObject(level: 5);
        var shares = await party.DistributeExperienceAfterKillAsync(killedObject.Object, maxedPlayer).ConfigureAwait(false);

        var maxedShare = shares.First(s => s.Player == maxedPlayer);
        Assert.That(maxedShare.Experience, Is.GreaterThan(0));

        // It still must not actually gain any experience.
        Assert.That(maxedPlayer.SelectedCharacter!.Experience, Is.EqualTo(0));
        Assert.That(maxedPlayer.SelectedCharacter.MasterExperience, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies that concurrent normal experience gains cannot exceed the maximum level.
    /// </summary>
    [Test]
    public async ValueTask ConcurrentNormalExperienceCantExceedMaximumLevelAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 2,
            maximumMasterLevel: 200);

        var player = await this.CreatePlayerAsync(context, level: 1, totalLevel: 1, isMasterClass: false).ConfigureAwait(false);
        player.SelectedCharacter!.Experience = context.ExperienceTable[2] - 1;

        var initialLevelUpPoints = player.SelectedCharacter.LevelUpPoints;
        var pointsPerLevelUp = (int)player.Attributes![Stats.PointsPerLevelUp];

        await Task.WhenAll(
            player.AddExperienceAsync(10, null).AsTask(),
            player.AddExperienceAsync(10, null).AsTask()).ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Level], Is.EqualTo(2));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(initialLevelUpPoints + pointsPerLevelUp));
    }

    /// <summary>
    /// Verifies that concurrent master experience stays within configured maximum bounds.
    /// </summary>
    [Test]
    public async ValueTask ConcurrentMasterExperienceStaysWithinConfiguredMaximumBoundsAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 400,
            maximumMasterLevel: 1);

        var player = await this.CreatePlayerAsync(context, level: 400, totalLevel: 400, isMasterClass: true).ConfigureAwait(false);
        player.Attributes![Stats.MasterLevel] = 0;
        player.SelectedCharacter!.MasterExperience = context.MasterExperienceTable[1] - 1;
        var maxMasterExperience = context.MasterExperienceTable[context.Configuration.MaximumMasterLevel];

        await Task.WhenAll(
            player.AddMasterExperienceAsync(10, null).AsTask(),
            player.AddMasterExperienceAsync(10, null).AsTask()).ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.MasterLevel], Is.LessThanOrEqualTo(context.Configuration.MaximumMasterLevel));
        Assert.That(player.SelectedCharacter.MasterExperience, Is.LessThanOrEqualTo(maxMasterExperience));
    }

    /// <summary>
    /// Verifies that experience overflow is applied below max when not prevented.
    /// </summary>
    [Test]
    public async ValueTask OverflowIsAppliedBelowMaxWhenNotPreventedAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200);

        var player = await this.CreatePlayerAsync(context, level: 1, totalLevel: 1, isMasterClass: false).ConfigureAwait(false);
        var requiredForLevel2 = context.ExperienceTable[2] - player.SelectedCharacter!.Experience;

        await player.AddExperienceAsync((int)requiredForLevel2 + 10, null).ConfigureAwait(false);

        Assert.That((int)player.Attributes![Stats.Level], Is.EqualTo(2));
        Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(context.ExperienceTable[2] + 10));
    }

    /// <summary>
    /// Verifies that experience overflow is discarded below max when prevented.
    /// </summary>
    [Test]
    public async ValueTask OverflowIsDiscardedBelowMaxWhenPreventedAsync()
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200,
            preventExperienceOverflow: true);

        var player = await this.CreatePlayerAsync(context, level: 1, totalLevel: 1, isMasterClass: false).ConfigureAwait(false);
        var requiredForLevel2 = context.ExperienceTable[2] - player.SelectedCharacter!.Experience;

        await player.AddExperienceAsync((int)requiredForLevel2 + 10, null).ConfigureAwait(false);

        Assert.That((int)player.Attributes![Stats.Level], Is.EqualTo(2));
        Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(context.ExperienceTable[2]));
    }

    /// <summary>
    /// Verifies that experience always stops at the maximum level regardless of the overflow setting.
    /// </summary>
    /// <param name="preventExperienceOverflow">Whether to prevent experience overflow.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask ExperienceAlwaysStopsAtMaximumLevelRegardlessOfOverflowSettingAsync(bool preventExperienceOverflow)
    {
        var context = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 2,
            maximumMasterLevel: 200,
            preventExperienceOverflow);

        var player = await this.CreatePlayerAsync(context, level: 1, totalLevel: 1, isMasterClass: false).ConfigureAwait(false);

        await player.AddExperienceAsync(int.MaxValue, null).ConfigureAwait(false);
        await player.AddExperienceAsync(int.MaxValue, null).ConfigureAwait(false);

        Assert.That((int)player.Attributes![Stats.Level], Is.EqualTo(2));
    }

    private static Mock<IAttackable> CreateKilledObject(float level)
    {
        var attributes = new Mock<IAttributeSystem>();
        attributes.Setup(a => a[Stats.Level]).Returns(level);

        var result = new Mock<IAttackable>();
        result.SetupGet(a => a.Attributes).Returns(attributes.Object);
        result.SetupGet(a => a.CurrentMap).Returns((GameMap?)null);
        return result;
    }

    private async ValueTask<Player> CreatePlayerAsync(IGameContext context, short level, float totalLevel, bool isMasterClass)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass!.IsMasterClass = isMasterClass;
        player.Attributes![Stats.Level] = level;
        player.Attributes[Stats.MasterLevel] = 0;
        player.Attributes[Stats.PointsPerLevelUp] = 1;
        player.Attributes[Stats.MasterPointsPerLevelUp] = 1;
        player.Attributes.AddElement(new SimpleElement(1.0f, AggregateType.AddRaw), Stats.ExperienceRate);
        player.Attributes.AddElement(new SimpleElement(1.0f, AggregateType.AddRaw), Stats.MasterExperienceRate);
        player.Attributes.AddElement(new SimpleElement(totalLevel, AggregateType.AddRaw), Stats.TotalLevel);
        player.SelectedCharacter.Experience = 0;
        player.SelectedCharacter.MasterExperience = 0;
        return player;
    }

    private IGameServerContext CreateGameServerContext(float normalExperienceRate, float globalMasterExperienceRate, short maximumLevel, short maximumMasterLevel, bool preventExperienceOverflow = false)
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var gameConfiguration = contextProvider.CreateNewContext().CreateNew<GameConfiguration>();
        if (gameConfiguration.CharacterClasses is null)
        {
            typeof(GameConfiguration).GetProperty(nameof(GameConfiguration.CharacterClasses))?.SetValue(gameConfiguration, new List<CharacterClass>());
        }

        gameConfiguration.RecoveryInterval = int.MaxValue;
        gameConfiguration.MaximumLevel = maximumLevel;
        gameConfiguration.MaximumMasterLevel = maximumMasterLevel;
        gameConfiguration.PreventExperienceOverflow = preventExperienceOverflow;
        gameConfiguration.MinimumMonsterLevelForMasterExperience = 0;
        gameConfiguration.ExperienceRate = 1.0f;
        gameConfiguration.MasterExperienceRate = globalMasterExperienceRate;
        var map = contextProvider.CreateNewContext().CreateNew<GameMapDefinition>();
        map.ExpMultiplier = 1.0f;
        gameConfiguration.Maps.Add(map);

        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameServerContext = new GameServerContext(
            new GameServerDefinition
            {
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new GameServerConfiguration(),
                ExperienceRate = normalExperienceRate,
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            contextProvider,
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(new List<PlugInConfiguration>(), new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameServerContext.PlugInManager;
        mapInitializer.PathFinderPool = gameServerContext.PathFinderPool;
        return gameServerContext;
    }

    /// <summary>
    /// Master EXP above the next level boundary loops across multiple master levels unless
    /// <see cref="GameConfiguration.PreventExperienceOverflow"/> is enabled.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async ValueTask MasterExperienceLoopsPastLevelBoundaryAndHonorsPreventOverflowAsync()
    {
        var loopContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200,
            preventExperienceOverflow: false);
        var loopPlayer = await this.CreatePlayerAsync(loopContext, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);
        var level1Req = loopContext.MasterExperienceTable[1];
        var level2Req = loopContext.MasterExperienceTable[2];
        var bigGain = (int)(level2Req + 123);

        await loopPlayer.AddMasterExperienceAsync(bigGain, null).ConfigureAwait(false);

        Assert.That(loopPlayer.Attributes![Stats.MasterLevel], Is.GreaterThanOrEqualTo(2));
        Assert.That(loopPlayer.SelectedCharacter!.MasterExperience, Is.EqualTo(bigGain));

        var capContext = this.CreateGameServerContext(
            normalExperienceRate: 1.0f,
            globalMasterExperienceRate: 1.0f,
            maximumLevel: 10,
            maximumMasterLevel: 200,
            preventExperienceOverflow: true);
        var capPlayer = await this.CreatePlayerAsync(capContext, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);

        await capPlayer.AddMasterExperienceAsync(bigGain, null).ConfigureAwait(false);

        Assert.That(capPlayer.Attributes![Stats.MasterLevel], Is.EqualTo(1));
        Assert.That(capPlayer.SelectedCharacter!.MasterExperience, Is.EqualTo(level1Req));
    }

    /// <summary>
    /// Party EXP multiplies by the server rate before rounding to <see langword="int"/>,
    /// preserving rate 1 values while avoiding fractional truncation loss at rate 900 across all four realms.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <returns>The test task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async ValueTask PartyExperienceMultipliesBeforeRoundingAtRateOneAndNineHundredAsync(string realm)
    {
        using var _ = new RealmScope(realm);
        var ctx1 = this.CreateGameServerContext(normalExperienceRate: 1.0f, globalMasterExperienceRate: 1.0f, maximumLevel: 400, maximumMasterLevel: 200);
        var ctx900 = this.CreateGameServerContext(normalExperienceRate: 900.0f, globalMasterExperienceRate: 1.0f, maximumLevel: 400, maximumMasterLevel: 200);

        var p1a = await this.CreatePlayerAsync(ctx1, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var p1b = await this.CreatePlayerAsync(ctx1, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var party1 = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party1.AddAsync(p1a).ConfigureAwait(false);
        await party1.AddAsync(p1b).ConfigureAwait(false);
        await p1a.AddObserverAsync(p1b).ConfigureAwait(false);

        var p900a = await this.CreatePlayerAsync(ctx900, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var p900b = await this.CreatePlayerAsync(ctx900, level: 10, totalLevel: 10, isMasterClass: false).ConfigureAwait(false);
        var party900 = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party900.AddAsync(p900a).ConfigureAwait(false);
        await party900.AddAsync(p900b).ConfigureAwait(false);
        await p900a.AddObserverAsync(p900b).ConfigureAwait(false);

        var killed = CreateKilledObject(level: 10);
        var baseExp = killed.Object.CalculateBaseExperience(10);
        var totalBase = baseExp * 1.6;
        var expectedAtRate1 = (int)Math.Floor((totalBase / 2.0) + 1e-9);
        var expectedAtRate900 = (int)Math.Floor((totalBase * 900.0 / 2.0) + 1e-9);

        await party1.DistributeExperienceAfterKillAsync(killed.Object, p1a).ConfigureAwait(false);
        await party900.DistributeExperienceAfterKillAsync(killed.Object, p900a).ConfigureAwait(false);

        Assert.That(p1a.SelectedCharacter!.Experience, Is.EqualTo(expectedAtRate1));
        Assert.That(p1b.SelectedCharacter!.Experience, Is.EqualTo(expectedAtRate1));
        Assert.That(p900a.SelectedCharacter!.Experience, Is.EqualTo(expectedAtRate900));
        Assert.That(p900b.SelectedCharacter!.Experience, Is.EqualTo(expectedAtRate900));
        Assert.That(p900a.SelectedCharacter!.Experience, Is.GreaterThan((int)totalBase * 900 / 2));
    }

    /// <summary>
    /// Solo normal and master EXP scale accurately between rate 1 and rate 900 across all four realms.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <returns>The test task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async ValueTask SoloNormalAndMasterExperienceAcrossAllFourRealmsAtRateOneAndNineHundredAsync(string realm)
    {
        using var _ = new RealmScope(realm);
        var ctx1 = this.CreateGameServerContext(normalExperienceRate: 1.0f, globalMasterExperienceRate: 1.0f, maximumLevel: 10, maximumMasterLevel: 200);
        var ctx900 = this.CreateGameServerContext(normalExperienceRate: 900.0f, globalMasterExperienceRate: 1.0f, maximumLevel: 10, maximumMasterLevel: 200);

        var soloNormal1 = await this.CreatePlayerAsync(ctx1, level: 5, totalLevel: 5, isMasterClass: false).ConfigureAwait(false);
        var soloNormal900 = await this.CreatePlayerAsync(ctx900, level: 5, totalLevel: 5, isMasterClass: false).ConfigureAwait(false);
        var soloMaster1 = await this.CreatePlayerAsync(ctx1, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);
        var soloMaster900 = await this.CreatePlayerAsync(ctx900, level: 10, totalLevel: 10, isMasterClass: true).ConfigureAwait(false);

        var killed = CreateKilledObject(level: 20);
        var gainNormal1 = await soloNormal1.AddExpAfterKillAsync(killed.Object).ConfigureAwait(false);
        var gainNormal900 = await soloNormal900.AddExpAfterKillAsync(killed.Object).ConfigureAwait(false);
        var gainMaster1 = await soloMaster1.AddExpAfterKillAsync(killed.Object).ConfigureAwait(false);
        var gainMaster900 = await soloMaster900.AddExpAfterKillAsync(killed.Object).ConfigureAwait(false);

        Assert.That(gainNormal1, Is.GreaterThan(0));
        Assert.That(gainNormal900, Is.EqualTo(gainNormal1 * 900));
        Assert.That(gainMaster1, Is.GreaterThan(0));
        Assert.That(gainMaster900, Is.EqualTo(gainMaster1 * 900));
    }

    private sealed class RealmScope : IDisposable
    {
        private readonly string? _previous;

        public RealmScope(string realm)
        {
            this._previous = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, realm);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, this._previous);
        }
    }

    [Guid("9D3F1B72-5E8A-4C26-A0B4-7F1E3D5C9A68")]
    private sealed class ExperienceRecordingPlugIn : IPlayerGainedExperiencePlugIn
    {
        public List<(Player Player, int Experience, IAttackable KilledObject, bool IsMasterExperience)> Gains { get; } = new();

        public ValueTask PlayerGainedExperienceAsync(Player player, int experience, IAttackable killedObject, bool isMasterExperience)
        {
            this.Gains.Add((player, experience, killedObject, isMasterExperience));
            return ValueTask.CompletedTask;
        }
    }

    [Guid("4E2B9C61-7A3D-4F05-8B1E-2C6D9A0F5E37")]
    private sealed class DoubleExperienceForPlayerPlugIn : IExperienceCalculationPlugIn
    {
        private readonly Player _player;

        public DoubleExperienceForPlayerPlugIn(Player player)
        {
            this._player = player;
        }

        public ValueTask CalculateExperienceAsync(Player player, ExperienceCalculationArgs args)
        {
            if (player == this._player)
            {
                args.Experience *= 2;
            }

            return ValueTask.CompletedTask;
        }
    }
}
