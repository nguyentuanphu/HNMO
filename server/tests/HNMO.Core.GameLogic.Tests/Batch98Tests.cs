// <copyright file="Batch98Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #98: EventChannels and TeleportTarget.</summary>
[TestFixture]
internal sealed class Batch98Tests
{
    /// <summary>EventChannels delivers messages to subscribers, handles case-insensitive names, and unsubscribes cleanly.</summary>
    [Test]
    public void EventChannelsSubscribesPublishesAndUnsubscribes()
    {
        var channels = new EventChannels();
        Assert.That(channels.Publish("arca", "empty"), Is.Zero);

        var receivedA = new List<string>();
        var receivedB = new List<string>();
        var subA = channels.Subscribe("Arca", receivedA.Add);
        using var subB = channels.Subscribe("ARCA", receivedB.Add);

        Assert.That(channels.GetSubscriberCount("arca"), Is.EqualTo(2));
        Assert.That(channels.Publish("arca", "start"), Is.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(receivedA, Is.EqualTo(new[] { "start" }));
            Assert.That(receivedB, Is.EqualTo(new[] { "start" }));
        });

        subA.Dispose();
        subA.Dispose();
        Assert.That(channels.GetSubscriberCount("arca"), Is.EqualTo(1));
        Assert.That(channels.Publish("arca", "end"), Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(receivedA, Has.Count.EqualTo(1));
            Assert.That(receivedB, Is.EqualTo(new[] { "start", "end" }));
        });
    }

    /// <summary>TeleportTarget validates map number, walkability, and safezone rule.</summary>
    [Test]
    public void TeleportTargetValidatesMapWalkabilityAndSafezone()
    {
        var terrain = new byte[(256 * 256) + 3];
        terrain[0] = 0;
        terrain[1] = 255;
        terrain[2] = 255;
        terrain[3 + (10 * 256) + 10] = 0; // Walkable normal tile
        terrain[3 + (10 * 256) + 11] = 1; // Safezone tile
        terrain[3 + (10 * 256) + 12] = 4; // Blocked wall tile
        var map = new GameMap(new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 7, TerrainData = terrain });

        Assert.Multiple(() =>
        {
            Assert.That(new TeleportTarget(7, new Point(10, 10)).IsValidOn(map), Is.True);
            Assert.That(new TeleportTarget(7, new Point(10, 10)).IsValidOn(map, allowSafezone: false), Is.True);
            Assert.That(new TeleportTarget(7, new Point(11, 10)).IsValidOn(map, allowSafezone: true), Is.True);
            Assert.That(new TeleportTarget(7, new Point(11, 10)).IsValidOn(map, allowSafezone: false), Is.False);
            Assert.That(new TeleportTarget(7, new Point(12, 10)).IsValidOn(map), Is.False);
            Assert.That(new TeleportTarget(9, new Point(10, 10)).IsValidOn(map), Is.False);
        });
    }
}
