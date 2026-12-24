// <copyright file="LevelAboveMaximumTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;

/// <summary>
/// A character whose level is above the maximum level (the host lowered it) can still enter the game: the client
/// waits for the character information, which looks up the experience of the next level.
/// </summary>
[TestFixture]
public class LevelAboveMaximumTests
{
    /// <summary>The character information is sent at, one above and far above the maximum level of 400.</summary>
    /// <param name="season">The season of the client; 106 is the extended (desktop) client.</param>
    /// <param name="level">The level of the character.</param>
    [TestCase((byte)106, 400)]
    [TestCase((byte)106, 401)]
    [TestCase((byte)106, 1000)]
    [TestCase((byte)6, 400)]
    [TestCase((byte)6, 401)]
    [TestCase((byte)6, 1000)]
    public async Task CharacterAboveTheMaximumLevelGetsItsInformationAsync(byte season, int level)
    {
        var client = new ClientVersion(season, 3, ClientLanguage.Invariant);
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            client,
            0,
            enterOnStage: false,
            character => character.Attributes.First(a => a.Definition == Stats.Level).Value = level).ConfigureAwait(false);
        output.SetLength(0);

        await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(p => p.UpdateCharacterStatsAsync()).ConfigureAwait(false);

        var packetLength = season == 106 ? CharacterInformationExtendedRef.Length : CharacterInformationRef.Length;
        var packets = MapDiscriminatorRemoteViewTests.ReadPackets(output).Where(p => p[2] == 0xF3 && p[3] == 0x03).ToList();
        Assert.That(packets.Select(p => p.Length), Is.EqualTo(new[] { packetLength }));
    }

    /// <summary>The master values are sent at, one above and far above the maximum master level.</summary>
    /// <param name="masterLevel">The master level of the character; the maximum is 0 here.</param>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(200)]
    public async Task CharacterAboveTheMaximumMasterLevelGetsItsMasterValuesAsync(int masterLevel)
    {
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            new ClientVersion(106, 3, ClientLanguage.Invariant), 0, enterOnStage: false).ConfigureAwait(false);
        Assert.That(player.GameContext.Configuration.MaximumMasterLevel, Is.Zero);
        player.Attributes![Stats.MasterLevel] = masterLevel;
        output.SetLength(0);

        await new UpdateMasterStatsPlugIn(player).SendMasterStatsAsync().ConfigureAwait(false);
        await new UpdateMasterStatsExtendedPlugIn(player).SendMasterStatsAsync().ConfigureAwait(false);

        Assert.That(MapDiscriminatorRemoteViewTests.ReadPackets(output), Has.Count.EqualTo(2));
    }

    /// <summary>The fruit points have a value for every level, also above 400 when the host raised the maximum.</summary>
    /// <param name="level">The level of the character.</param>
    [TestCase(400)]
    [TestCase(401)]
    [TestCase(1000)]
    public async Task FruitPointsStayAtTheirLastValueAboveLevel400Async(int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        character.Attributes.First(a => a.Definition == Stats.Level).Value = 400;
        var expected = character.GetMaximumFruitPoints();
        character.Attributes.First(a => a.Definition == Stats.Level).Value = level;

        Assert.That(character.GetMaximumFruitPoints(), Is.EqualTo(expected));
    }

    /// <summary>The Classic (0.97d) and the 0.75 client get the character information too.</summary>
    /// <param name="level">The level of the character; the maximum is 400.</param>
    [TestCase(400)]
    [TestCase(401)]
    [TestCase(1000)]
    public async Task OldClientsGetTheInformationOfACharacterAboveTheMaximumLevelAsync(int level)
    {
        var (player, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            new ClientVersion(0, 97, ClientLanguage.Invariant),
            0,
            enterOnStage: false,
            character => character.Attributes.First(a => a.Definition == Stats.Level).Value = level).ConfigureAwait(false);
        output.SetLength(0);

        await new UpdateCharacterStatsPlugIn097(player).UpdateCharacterStatsAsync().ConfigureAwait(false);
        await new UpdateCharacterStatsPlugIn075(player).UpdateCharacterStatsAsync().ConfigureAwait(false);

        var packets = MapDiscriminatorRemoteViewTests.ReadPackets(output).Where(p => p[2] == 0xF3 && p[3] == 0x03).ToList();
        Assert.That(packets, Has.Count.EqualTo(2));
    }

    /// <summary>
    /// A character above the maximum keeps its level and experience after a kill, alone and in a party, and after a death.
    /// With a maximum of 400 the host has just raised it from 350, and the table of the game still ends at 351.
    /// </summary>
    /// <param name="maximumLevel">The maximum level in the configuration.</param>
    [TestCase(350)]
    [TestCase(400)]
    public async Task CharacterAboveTheTableKeepsItsLevelAndExperienceAsync(short maximumLevel)
    {
        const long experience = 1_500_000_000;
        var context = GameContextTestHelper.CreateGameContext(maximumLevel: 350);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 380;
        player.SelectedCharacter!.Experience = experience;
        context.Configuration.MaximumLevel = maximumLevel;
        Assert.That(context.ExperienceTable, Has.Length.EqualTo(352));

        await player.AddExperienceAsync(1000, null).ConfigureAwait(false);
        await new HNMO.GameLogic.PlugIns.PlayerLosesExperienceAfterDeathPlugIn()
            .AttackableGotKilledAsync(player, await PlayerLosesExperienceAfterDeathDefaultsTest.CreateMonsterAsync().ConfigureAwait(false)).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.Level], Is.EqualTo(380));
        Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(experience));
    }

    /// <summary>The same for the master level: the host has just raised its maximum, the table still ends before it.</summary>
    [Test]
    public async Task CharacterAboveTheMasterTableKeepsItsMasterLevelAndExperienceAsync()
    {
        const long experience = 1_500_000_000;
        var context = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Attributes![Stats.MasterLevel] = 100;
        player.SelectedCharacter!.MasterExperience = experience;
        context.Configuration.MaximumMasterLevel = 200;

        await player.AddMasterExperienceAsync(1000, null).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.MasterLevel], Is.EqualTo(100));
        Assert.That(player.SelectedCharacter.MasterExperience, Is.EqualTo(experience));
    }

    /// <summary>The next level's experience: from the table, and its last entry for every level behind its end.</summary>
    /// <param name="level">The level.</param>
    /// <param name="expected">The expected experience.</param>
    [TestCase(0, 100)]
    [TestCase(1, 200)]
    [TestCase(2, 300)]
    [TestCase(3, 300)]
    [TestCase(400, 300)]
    public void ExperienceOfTheNextLevelStaysInTheTable(int level, long expected)
    {
        Assert.That(new long[] { 0, 100, 200, 300 }.ExperienceForNextLevel(level), Is.EqualTo(expected));
    }
}
