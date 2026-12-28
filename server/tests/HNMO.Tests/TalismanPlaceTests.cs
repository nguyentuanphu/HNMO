// <copyright file="TalismanPlaceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.Pathfinding;
using NUnit.Framework;

/// <summary>Tests for <see cref="TalismanPlace"/>.</summary>
[TestFixture]
public sealed class TalismanPlaceTests
{
    [TestCase((short)0, true)]
    [TestCase((short)6, true)]
    [TestCase((short)57, true)]
    [TestCase((short)9, false)]
    [TestCase((short)11, false)]
    [TestCase((short)30, false)]
    public async Task OfPlayerRespectsUsableMapsAsync(short mapNumber, bool expectedUsable)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.Number = mapNumber;
        player.Position = new Point(120, 130);

        var place = TalismanPlace.OfPlayer(player);
        if (expectedUsable)
        {
            Assert.That(place, Is.Not.Null);
            Assert.That(place!.Map.Number, Is.EqualTo(mapNumber));
            Assert.That(place.Position, Is.EqualTo(new Point(120, 130)));
        }
        else
        {
            Assert.That(place, Is.Null);
        }
    }

    [Test]
    public async Task GetRefusalBlocksWhileInDuelAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.Number = 0;
        var place = TalismanPlace.OfPlayer(player)!;

        Assert.That(place.GetRefusal(player), Is.Null);

        player.IsAlive = false;
        Assert.That(place.GetRefusal(player), Is.Not.Null.And.Not.Empty);

        player.IsAlive = true;
        var opponent = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.DuelRoom = new DuelRoom(new DuelArea(), player, opponent);
        Assert.That(TalismanPlace.OfPlayer(player), Is.Null);
    }
}
