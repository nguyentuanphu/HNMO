// <copyright file="BotRepliesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;
using Topic = HNMO.GameLogic.Bots.BotReplies.Topic;

/// <summary>
/// Tests of <see cref="BotReplies"/>: a bot answers a player who writes to it or asks it for something.
/// </summary>
[TestFixture]
public class BotRepliesTests
{
    /// <summary>
    /// The subject of a message is recognized in Vietnamese (with and without accents) and English, by whole words.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">The expected subject.</param>
    [TestCase("hello", (int)Topic.Greeting)]
    [TestCase("Chào bạn", (int)Topic.Greeting)]
    [TestCase("Are you a bot?", (int)Topic.AreYouABot)]
    [TestCase("bạn là người thật hả", (int)Topic.AreYouABot)]
    [TestCase("cho mình vào nhóm với", (int)Topic.Party)]
    [TestCase("pt?", (int)Topic.Party)]
    [TestCase("want to TRADE", (int)Topic.Trade)]
    [TestCase("giao dịch không", (int)Topic.Trade)]
    [TestCase("cho mình xin ít đồ", (int)Topic.Trade)]
    [TestCase("bạn ơi cho mình hỏi đang train ở đâu vậy", (int)Topic.Other)]
    [TestCase("cho em qua với", (int)Topic.Other)]
    [TestCase("1v1", (int)Topic.Duel)]
    [TestCase("kết bạn nha", (int)Topic.Friend)]
    [TestCase("cảm ơn", (int)Topic.Thanks)]
    [TestCase("this is nothing", (int)Topic.Other)]
    [TestCase("", (int)Topic.Other)]
    [TestCase("?!", (int)Topic.Other)]
    public void SubjectIsRecognized(string message, int expected)
    {
        Assert.That(BotReplies.Recognize(message), Is.EqualTo((Topic)expected));
    }

    /// <summary>
    /// Every subject has more than one answer in both languages, short enough for a chat message, and none claims to be a person.
    /// </summary>
    [Test]
    public void AnswersAreShortAndHonest()
    {
        foreach (var answers in Enum.GetValues<Topic>().SelectMany(t => new[] { BotReplies.GetAnswers(t, true), BotReplies.GetAnswers(t, false) }))
        {
            Assert.That(answers.Distinct().Count(), Is.EqualTo(answers.Length).And.GreaterThan(1));
            Assert.That(answers.Select(a => System.Text.Encoding.UTF8.GetByteCount(a)), Is.All.LessThanOrEqualTo(60));
            Assert.That(answers, Has.None.Contains("human").And.None.Contains("người").And.None.Contains("not a bot"));
        }
    }

    /// <summary>
    /// The answer comes as a private message from the bot, in the language of the message.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask AnswersInTheLanguageOfTheMessageAsync()
    {
        var (player, bot, messages) = await CreateAsync().ConfigureAwait(false);

        await BotReplies.AnswerAsync(player, bot, "giao dịch không bạn", TimeSpan.Zero).ConfigureAwait(false);
        await BotReplies.AnswerAsync(player, bot, "do you want to trade?", TimeSpan.Zero).ConfigureAwait(false);

        Assert.That(messages, Has.Count.EqualTo(2));
        Assert.That(messages.Select(m => m.Sender), Is.All.EqualTo(bot.SelectedCharacter!.Name));
        Assert.That(messages.Select(m => m.Type), Is.All.EqualTo(ChatMessageType.Whisper));
        Assert.That(BotReplies.GetAnswers(Topic.Trade, true), Does.Contain(messages[0].Text));
        Assert.That(BotReplies.GetAnswers(Topic.Trade, false), Does.Contain(messages[1].Text));
    }

    /// <summary>
    /// A player gets a limited number of answers, never the same one twice in a row.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask AnswersAreLimitedAsync()
    {
        var (player, bot, messages) = await CreateAsync().ConfigureAwait(false);

        for (var i = 0; i < BotReplies.MaximumAnswers + 5; i++)
        {
            await BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        }

        Assert.That(messages, Has.Count.EqualTo(BotReplies.MaximumAnswers));
        Assert.That(messages.Zip(messages.Skip(1)).Where(p => p.First.Text == p.Second.Text), Is.Empty);
    }

    /// <summary>
    /// A bot writes one answer at a time.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask OneAnswerAtATimeAsync()
    {
        var (player, bot, messages) = await CreateAsync().ConfigureAwait(false);

        var first = BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.FromMilliseconds(300));
        await BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Is.Empty);

        await first.ConfigureAwait(false);
        Assert.That(messages, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Nobody answers when the host switched it off, for the offline character of a player, and from bot to bot.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask SilenceIsKeptAsync()
    {
        var (player, bot, messages) = await CreateAsync(answerPlayers: false).ConfigureAwait(false);
        await BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Is.Empty, "switched off");

        (player, bot, messages) = await CreateAsync().ConfigureAwait(false);
        bot.Account!.IsBot = false;
        await BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        await BotReplies.DeclineAsync(player, player, Topic.Trade, TimeSpan.Zero).ConfigureAwait(false);
        await BotReplies.DeclineAsync(player, null, Topic.Friend, TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Is.Empty, "not a bot");

        bot.Account.IsBot = true;
        await BotReplies.AnswerAsync(bot, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Is.Empty, "bot to bot");
    }

    private static async ValueTask<(Player Player, OfflinePlayer Bot, List<(string Text, string Sender, ChatMessageType Type)> Messages)> CreateAsync(bool answerPlayers = true)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { AnswerPlayers = answerPlayers }) },
        ]);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Writer";
        var messages = new List<(string Text, string Sender, ChatMessageType Type)>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!)
            .Setup(v => v.ChatMessageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ChatMessageType>()))
            .Callback<string, string, ChatMessageType>((text, sender, type) => messages.Add((text, sender, type)))
            .Returns(ValueTask.CompletedTask);
        return (player, bot, messages);
    }
}
