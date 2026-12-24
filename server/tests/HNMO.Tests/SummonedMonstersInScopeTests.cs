// <copyright file="SummonedMonstersInScopeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameServer.RemoteView.World;
using HNMO.Network.PlugIns;

/// <summary>
/// Tests the packet which shows summoned monsters (C2 1F) of <see cref="NewNpcsInScopePlugIn"/>.
/// </summary>
[TestFixture]
public class SummonedMonstersInScopeTests
{
    private const int HeaderSize = 5;
    private const int MonsterSize = 20;

    /// <summary>
    /// The packet is exactly as long as its content, with any number of effects, and contains all of them.
    /// </summary>
    /// <param name="firstEffects">The number of effects of the first monster.</param>
    /// <param name="secondEffects">The number of effects of the second monster.</param>
    [TestCase(0, 0)]
    [TestCase(2, 0)]
    [TestCase(5, 5)]
    [TestCase(8, 1)]
    [TestCase(12, 12)]
    public async ValueTask PacketFitsToTheEffectsAsync(int firstEffects, int secondEffects)
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(new ClientVersion(6, 3, ClientLanguage.English));
        var first = await CreateSummonAsync(player, firstEffects).ConfigureAwait(false);
        var second = await CreateSummonAsync(player, secondEffects).ConfigureAwait(false);

        await new NewNpcsInScopePlugIn(player).NewNpcsInScopeAsync([first, second]).ConfigureAwait(false);

        var data = output.ToArray();
        var secondStart = HeaderSize + MonsterSize + firstEffects;
        Assert.That(data, Has.Length.EqualTo(HeaderSize + (2 * MonsterSize) + firstEffects + secondEffects));
        Assert.Multiple(() =>
        {
            Assert.That(data[0], Is.EqualTo(0xC2));
            Assert.That((data[1] << 8) | data[2], Is.EqualTo(data.Length));
            Assert.That(data[3], Is.EqualTo(0x1F));
            Assert.That(data[4], Is.EqualTo(2));
            Assert.That(data[HeaderSize + MonsterSize - 1], Is.EqualTo(firstEffects));
            Assert.That(data.Skip(HeaderSize + MonsterSize).Take(firstEffects), Is.EquivalentTo(EffectIds(firstEffects)));
            Assert.That(data[secondStart + MonsterSize - 1], Is.EqualTo(secondEffects));
            Assert.That(data.Skip(secondStart + MonsterSize), Is.EquivalentTo(EffectIds(secondEffects)));
        });
    }

    private static IEnumerable<byte> EffectIds(int count) => Enumerable.Range(1, count).Select(id => (byte)id);

    private static async ValueTask<Monster> CreateSummonAsync(Player owner, int effectCount)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var definition = new Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 26 };
        var map = new GameMap(gameContext.Configuration.Maps.First(), TimeSpan.FromMinutes(1), 8);
        var monster = new Monster(
            new Persistence.BasicModel.MonsterSpawnArea(),
            definition,
            map,
            NullDropGenerator.Instance,
            new SummonedMonsterIntelligence(owner),
            gameContext.PlugInManager,
            gameContext.PathFinderPool);
        foreach (var id in EffectIds(effectCount))
        {
            var effect = new MagicEffect(TimeSpan.FromHours(1), new MagicEffectDefinition { Number = id, InformObservers = true });
            await monster.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        }

        return monster;
    }
}
