// <copyright file="HighBaseStatsRemoteViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic.Attributes;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;

/// <summary>
/// Tests what the clients get for base stats and level-up points above 65535 when a character enters the world.
/// The character information has only 16 bits for each of them.
/// </summary>
[TestFixture]
public class HighBaseStatsRemoteViewTests
{
    private const int HighStrength = 70_000;

    private static ClientVersion ExtendedClient { get; } = new(106, 3, ClientLanguage.Invariant);

    private static ClientVersion Season6Client { get; } = new(6, 3, ClientLanguage.English);

    /// <summary>
    /// The extended client gets the highest possible number with the character information (not a wrapped-around one),
    /// and right after it the full number.
    /// </summary>
    [Test]
    public async Task ExtendedClientGetsTheFullStatsAsync()
    {
        var packets = await EnterWorldAsync(ExtendedClient, HighStrength).ConfigureAwait(false);

        var informationIndex = packets.FindIndex(p => p[2] == CharacterInformationExtended.Code && p[3] == CharacterInformationExtended.SubCode);
        var baseStatsIndex = packets.FindIndex(p => p[2] == BaseStatsExtended.Code && p[3] == BaseStatsExtended.SubCode);
        Assert.That(informationIndex, Is.Not.Negative);
        Assert.That(baseStatsIndex, Is.GreaterThan(informationIndex));
        CharacterInformationExtended information = packets[informationIndex].AsMemory();
        BaseStatsExtended baseStats = packets[baseStatsIndex].AsMemory();
        Assert.Multiple(() =>
        {
            Assert.That(information.Strength, Is.EqualTo(ushort.MaxValue));
            Assert.That(information.LevelUpPoints, Is.EqualTo(ushort.MaxValue));
            Assert.That(baseStats.Strength, Is.EqualTo(HighStrength));
        });
    }

    /// <summary>
    /// Stats which fit into the character information aren't sent a second time.
    /// </summary>
    [Test]
    public async Task ExtendedClientGetsNoSecondPacketForNormalStatsAsync()
    {
        var packets = await EnterWorldAsync(ExtendedClient, ushort.MaxValue).ConfigureAwait(false);

        Assert.That(packets.Where(p => p[2] == BaseStatsExtended.Code && p[3] == BaseStatsExtended.SubCode), Is.Empty);
    }

    /// <summary>
    /// The original client has no packet for higher stats, so it gets the highest possible number.
    /// </summary>
    [Test]
    public async Task OriginalClientGetsTheHighestPossibleStatsAsync()
    {
        var packets = await EnterWorldAsync(Season6Client, HighStrength).ConfigureAwait(false);

        CharacterInformation information = packets.Single(p => p[2] == CharacterInformation.Code && p[3] == CharacterInformation.SubCode).AsMemory();
        Assert.That(information.Strength, Is.EqualTo(ushort.MaxValue));
        Assert.That(information.LevelUpPoints, Is.EqualTo(ushort.MaxValue));
    }

    private static async ValueTask<List<byte[]>> EnterWorldAsync(ClientVersion clientVersion, int strength)
    {
        var (_, output, _) = await MapDiscriminatorRemoteViewTests.CreatePlayerInWorldAsync(
            clientVersion,
            0,
            enterOnStage: false,
            character =>
            {
                character.Attributes.First(a => a.Definition == Stats.BaseStrength).Value = strength;
                character.LevelUpPoints = HighStrength;
            }).ConfigureAwait(false);
        return MapDiscriminatorRemoteViewTests.ReadPackets(output);
    }
}
