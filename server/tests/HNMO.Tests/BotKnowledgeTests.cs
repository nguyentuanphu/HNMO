// <copyright file="BotKnowledgeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Pathfinding;
using Topic = HNMO.GameLogic.Bots.BotReplies.Topic;

/// <summary>
/// Unit tests for <see cref="BotKnowledge"/>.
/// </summary>
[TestFixture]
public sealed class BotKnowledgeTests
{
    /// <summary>Verifies Where, Level (with master &amp; reset), and Hunting answers in EN and VI.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GetAnswers_WhereLevelAndHunting_ReturnsLocalizedAnswersAsync(bool isVietnamese)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        bot.Position = new Point(125, 130);
        bot.Attributes![Stats.Level] = 120;
        bot.Attributes[Stats.MasterLevel] = 15;
        bot.Attributes[Stats.Resets] = 2;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var where = BotKnowledge.GetAnswers(Topic.Where, bot, player, "where", 0, isVietnamese);
        var level = BotKnowledge.GetAnswers(Topic.Level, bot, player, "level", 0, isVietnamese);
        var hunting = BotKnowledge.GetAnswers(Topic.Hunting, bot, player, "what", 0, isVietnamese);
        var unknown = BotKnowledge.GetAnswers((Topic)999, bot, player, "?", 0, isVietnamese);

        Assert.Multiple(() =>
        {
            Assert.That(where, Is.Not.Empty);
            Assert.That(where[0], Does.Contain("125").And.Contain("130"));
            Assert.That(level, Is.Not.Empty);
            Assert.That(level[0], Does.Contain("120").And.Contain("15").And.Contain("2"));
            Assert.That(hunting, Is.Not.Empty);
            Assert.That(unknown, Is.Empty);
        });
    }

    /// <summary>Verifies <see cref="BotKnowledge.GetAnswers"/> for <see cref="Topic.Event"/> with upcoming Blood Castle.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GetAnswers_Event_ReturnsNextScheduledEventAsync(bool isVietnamese)
    {
        var futureUtc = DateTime.UtcNow.AddMinutes(30);
        var bcPlugInConfig = new HNMO.PlugIns.PlugInConfiguration
        {
            TypeId = typeof(BloodCastleStartPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new BloodCastleStartConfiguration
            {
                Timetable = [new TimeOnly(futureUtc.Hour, futureUtc.Minute)],
            }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([bcPlugInConfig], maximumLevel: 400);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var answers = BotKnowledge.GetAnswers(Topic.Event, bot, player, "when is bc", 0, isVietnamese);
        var missingIndex = BotKnowledge.GetAnswers(Topic.Event, bot, player, "when is bc", 99, isVietnamese);

        Assert.Multiple(() =>
        {
            Assert.That(answers, Is.Not.Empty);
            Assert.That(answers[0], Does.Contain(isVietnamese ? "Huyết Lâu" : "Blood Castle"));
            Assert.That(missingIndex, Is.Empty);
        });
    }

    /// <summary>Verifies <see cref="BotKnowledge.GetTrainingMaps"/> returns empty when no warps qualify.</summary>
    [Test]
    public async Task GetTrainingMaps_NoQualifyingWarps_ReturnsEmptyAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 400);
        var player = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(BotKnowledge.GetTrainingMaps(player), Is.Empty);
            Assert.That(BotKnowledge.GetAnswers(Topic.Training, player, player, "where", 0, false), Is.Empty);
            Assert.That(BotKnowledge.GetAnswers(Topic.TrainingWay, player, player, "how", 0, false), Is.Empty);
        });
    }
}
