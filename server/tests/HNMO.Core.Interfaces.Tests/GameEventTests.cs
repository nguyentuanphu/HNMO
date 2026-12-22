// <copyright file="GameEventTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Tests that events keep their type when they are sent as JSON (analyzer-interfaces-startup 3.5).</summary>
[TestFixture]
internal class GameEventTests
{
    private static readonly DateTime Time = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    private static readonly Guid Id = new("00000000-0000-0000-0000-000000000007");

    private static readonly GameEvent[] Events =
    [
        new MiniGameEntranceOpenedEvent(1, Time, "a", 2, 3, TimeSpan.FromMinutes(4)),
        new MiniGameStartedEvent(1, Time, "a", 2),
        new MiniGameEndedEvent(1, Time, "a", null),
        new InvasionStartedEvent(1, Time, "a", "b"),
        new InvasionEndedEvent(1, Time, "a"),
        new CastleSiegeStateChangedEvent(1, Time, "a", "b"),
        new MonsterItemDroppedEvent(1, Time, "a", "b", "c", null),
        new GlobalNoticeEvent(1, Time, "a", MessageType.GuildNotice),
        new BossKilledEvent(1, Time, "a", "b", "c"),
        new CharacterLevelMilestoneEvent(1, Time, "a", "b", 2, true),
        new PlayerEnteredGameEvent(1, Time, "a", "b", 2),
        new ChatMessageEvent(1, Time, GameChatChannel.World, "a", "b", null),
        new LetterReceivedEvent(1, Time, Id, "a", "b", "c"),
        new AccountLoginBlockedEvent(1, Time, Id, "a", "b"),
        new AccountUnlinkedEvent(1, Time, Id, "a", "b"),
        new WorldBossAnnouncedEvent(1, Time, "a", "b", 2, 3, true, Time),
        new CommunityHighlightEvent(1, Time, "a", "b", "c", null, "d"),
    ];

    [Test]
    public void EachEventIsTested() => Assert.That(
        Events.Select(gameEvent => gameEvent.GetType()),
        Is.EquivalentTo(typeof(GameEvent).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(GameEvent)))));

    /// <summary>The name of the record is the discriminator, and all values survive.</summary>
    /// <param name="gameEvent">The event.</param>
    [TestCaseSource(nameof(Events))]
    public void EventKeepsItsTypeAndValues(GameEvent gameEvent)
    {
        var json = JsonSerializer.Serialize(gameEvent);
        Assert.That((string?)JsonNode.Parse(json)!["$type"], Is.EqualTo(gameEvent.GetType().Name));
        Assert.That(JsonSerializer.Deserialize<GameEvent>(json), Is.EqualTo(gameEvent));
    }

    /// <summary>GEV-01.</summary>
    [Test]
    public void EventsOfTheVectorAreRead()
    {
        const string json = """
            [
              { "$type": "BossKilledEvent", "ServerId": 1, "TimestampUtc": "2026-12-21T08:00:00Z", "KillerName": "HeroOne", "MonsterName": "Kundun", "MapName": "Kalima 7" },
              { "$type": "WorldBossAnnouncedEvent", "ServerId": 1, "TimestampUtc": "2026-12-21T08:05:00Z", "BossName": "Selupan", "MapName": "Raklion", "SpawnX": 140, "SpawnY": 25, "Spawned": true, "SpawnAtUtc": null },
              { "$type": "CommunityHighlightEvent", "ServerId": 0, "TimestampUtc": "2026-12-21T08:10:00Z", "Category": "CastleSiegeWinner", "HeadlineEn": "Alliance Valor won Castle Siege", "HeadlineVi": "Lien minh Valor chien thang Cong Thanh Chien", "SubjectName": "Valor", "Detail": null }
            ]
            """;
        Assert.That(
            JsonSerializer.Deserialize<GameEvent[]>(json),
            Is.EqualTo(new GameEvent[]
            {
                new BossKilledEvent(1, Time, "HeroOne", "Kundun", "Kalima 7"),
                new WorldBossAnnouncedEvent(1, Time.AddMinutes(5), "Selupan", "Raklion", 140, 25, true, null),
                new CommunityHighlightEvent(0, Time.AddMinutes(10), "CastleSiegeWinner", "Alliance Valor won Castle Siege", "Lien minh Valor chien thang Cong Thanh Chien", "Valor", null),
            }));
    }
}
