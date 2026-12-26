// <copyright file="BotRepliesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;
using WarpInfo = HNMO.Persistence.BasicModel.WarpInfo;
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
    [TestCase("bạn ơi cho mình hỏi đang train ở đâu vậy", (int)Topic.Where)]
    [TestCase("where are you?", (int)Topic.Where)]
    [TestCase("cho mình hỏi train ở đâu ngon", (int)Topic.Training)]
    [TestCase("Where should I level?", (int)Topic.Training)]
    [TestCase("đang đánh con gì đó", (int)Topic.Hunting)]
    [TestCase("bạn khoẻ không", (int)Topic.Hunting)]
    [TestCase("what's up", (int)Topic.Hunting)]
    [TestCase("đánh nhau không", (int)Topic.Duel)]
    [TestCase("bạn cấp mấy rồi", (int)Topic.Level)]
    [TestCase("level bao nhiêu", (int)Topic.Level)]
    [TestCase("bao nhiêu zen", (int)Topic.Trade)]
    [TestCase("bc mấy giờ", (int)Topic.Event)]
    [TestCase("when is the next event", (int)Topic.Event)]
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
    /// A short question gets its meaning from the last subject.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="last">The last subject.</param>
    /// <param name="expected">The expected subject.</param>
    [TestCase("đi sao", (int)Topic.Training, (int)Topic.TrainingWay)]
    [TestCase("where is that?", (int)Topic.Training, (int)Topic.TrainingWay)]
    [TestCase("ở đâu", (int)Topic.Hunting, (int)Topic.Where)]
    [TestCase("another one?", (int)Topic.Training, (int)Topic.AnotherOne)]
    [TestCase("sau đó", (int)Topic.Event, (int)Topic.AnotherOne)]
    [TestCase("another one?", (int)Topic.Greeting, (int)Topic.Other)]
    [TestCase("còn bạn", (int)Topic.Level, (int)Topic.Level)]
    [TestCase("and you?", (int)Topic.Other, (int)Topic.Hunting)]
    [TestCase("ok", (int)Topic.Event, (int)Topic.Okay)]
    [TestCase("where is that castle you talked about yesterday evening", (int)Topic.Training, (int)Topic.Other)]
    [TestCase("hello", (int)Topic.Training, (int)Topic.Greeting)]
    public void FollowUpIsUnderstood(string message, int last, int expected)
    {
        Assert.That(BotReplies.Recognize(message, (Topic)last), Is.EqualTo((Topic)expected));
    }

    /// <summary>
    /// A player gets a limited number of answers, never the same one twice in a row. With the last one the bot is busy.
    /// </summary>
    /// <param name="longConversations">The setting of the host.</param>
    /// <param name="maximum">The number of answers.</param>
    /// <returns>The task.</returns>
    [TestCase(false, BotReplies.MaximumAnswers)]
    [TestCase(true, BotReplies.MaximumAnswersOfLongConversations)]
    public async Task AnswersAreLimitedAsync(bool longConversations, int maximum)
    {
        var (player, bot, messages) = await CreateAsync(longConversations: longConversations).ConfigureAwait(false);

        for (var i = 0; i < maximum + 5; i++)
        {
            await BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.Zero).ConfigureAwait(false);
        }

        await BotReplies.DeclineAsync(player, bot, Topic.Trade, TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Has.Count.EqualTo(maximum));
        Assert.That(messages.Zip(messages.Skip(1)).Where(p => p.First.Text == p.Second.Text), Is.Empty);
        Assert.That(messages.SkipLast(1).Select(m => m.Text).Distinct(), Is.SubsetOf(BotReplies.GetAnswers(Topic.Greeting, false)));
        Assert.That(BotReplies.GetAnswers(Topic.Busy, false), Does.Contain(messages[^1].Text));
    }

    /// <summary>
    /// A bot writes one answer at a time. The newest message which was written meanwhile gets the next one.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask OneAnswerAtATimeAsync()
    {
        var (player, bot, messages) = await CreateAsync().ConfigureAwait(false);

        var first = BotReplies.AnswerAsync(player, bot, "hello", TimeSpan.FromMilliseconds(300));
        await BotReplies.AnswerAsync(player, bot, "trade?", TimeSpan.Zero).ConfigureAwait(false);
        await BotReplies.AnswerAsync(player, bot, "thanks", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Is.Empty);

        await first.ConfigureAwait(false);
        Assert.That(messages, Has.Count.EqualTo(2));
        Assert.That(BotReplies.GetAnswers(Topic.Greeting, false), Does.Contain(messages[0].Text));
        Assert.That(BotReplies.GetAnswers(Topic.Thanks, false), Does.Contain(messages[1].Text));

        await BotReplies.AnswerAsync(player, bot, "bye", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages, Has.Count.EqualTo(3), "the bot isn't stuck");
    }

    /// <summary>
    /// A bot says where it is and names a map for the level of the asking player: the best one, the way to it, and the next one.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TellsWhereToTrainAsync()
    {
        var (gameContext, lorencia, devias) = BotForbiddenHomeMapTests.CreateTwoMapContext();
        BotForbiddenHomeMapTests.AddSafeMonsterSpawn(gameContext, lorencia, level: 5);
        BotForbiddenHomeMapTests.AddSafeMonsterSpawn(gameContext, devias, level: 45);
        gameContext.Configuration.WarpList.Add(new WarpInfo { Name = "Lorencia||vi=Lorencia", LevelRequirement = 1, Gate = lorencia.ExitGates.First() });
        gameContext.Configuration.WarpList.Add(new WarpInfo { Name = "Devias", Costs = 2000, LevelRequirement = 20, Gate = devias.ExitGates.First() });
        var bot = await BotForbiddenHomeMapTests.CreateBotOnMapAsync(gameContext, lorencia, lorencia).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        var (player, messages) = await CreateWriterAsync(gameContext).ConfigureAwait(false);
        SetStrength(player, 100);

        async Task<string> AskAsync(string question)
        {
            await BotReplies.AnswerAsync(player, bot, question, TimeSpan.Zero).ConfigureAwait(false);
            return messages[^1].Text;
        }

        Assert.That(await AskAsync("bạn đang ở đâu vậy").ConfigureAwait(false), Does.Contain("Lorencia").And.Contain("100"));
        Assert.That(await AskAsync("mình nên train ở đâu").ConfigureAwait(false), Does.Contain("Devias"));
        Assert.That(await AskAsync("đi sao").ConfigureAwait(false), Does.Contain("M").And.Contain("Devias"));
        Assert.That(await AskAsync("còn chỗ nào khác").ConfigureAwait(false), Does.Contain("Lorencia"));
        Assert.That(BotReplies.GetAnswers(Topic.AnotherOne, true), Does.Contain(await AskAsync("chỗ khác").ConfigureAwait(false)));

        player.Attributes![Stats.Level] = 10;
        Assert.That(await AskAsync("where should I train?").ConfigureAwait(false), Does.Contain("Lorencia"), "Devias needs level 20");
        Assert.That(messages.Select(m => System.Text.Encoding.UTF8.GetByteCount(m.Text)), Is.All.LessThanOrEqualTo(BotReplies.MaximumAnswerLength));
    }

    /// <summary>
    /// A bot knows when the next event starts, and the one after it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TellsTheNextEventAsync()
    {
        var (player, bot, messages) = await CreateAsync().ConfigureAwait(false);
        await BotReplies.AnswerAsync(player, bot, "next event?", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(BotReplies.GetAnswers(Topic.Event, false), Does.Contain(messages[^1].Text), "there is none");

        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, bot.GameContext.ServerTimeZone);
        Register(new GoldenInvasionPlugIn(), 90);
        Register(new RedDragonInvasionPlugIn(), 30);
        await BotReplies.AnswerAsync(player, bot, "next event?", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages[^1].Text, Does.Contain("Red Dragon").And.Match("(29|30) min"));
        await BotReplies.AnswerAsync(player, bot, "and then?", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(messages[^1].Text, Does.Contain("Golden").And.Match("1 h (29|30) min"));
        await BotReplies.AnswerAsync(player, bot, "when is blood castle?", TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(BotReplies.GetAnswers(Topic.Event, false), Does.Contain(messages[^1].Text), "it isn't in the timetable");

        void Register<T>(T plugIn, int minutes)
            where T : BaseInvasionPlugIn<PeriodicInvasionConfiguration>
        {
            plugIn.Configuration = new PeriodicInvasionConfiguration { Timetable = [TimeOnly.FromDateTime(now.AddMinutes(minutes))] };
            bot.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        }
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

    private static async ValueTask<(Player Player, OfflinePlayer Bot, List<(string Text, string Sender, ChatMessageType Type)> Messages)> CreateAsync(bool answerPlayers = true, bool longConversations = true)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { AnswerPlayers = answerPlayers, LongConversations = longConversations, OwnNature = false }) },
        ]);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var (player, messages) = await CreateWriterAsync(gameContext).ConfigureAwait(false);
        return (player, bot, messages);
    }

    private static async ValueTask<(Player Player, List<(string Text, string Sender, ChatMessageType Type)> Messages)> CreateWriterAsync(IGameContext gameContext)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Writer";
        var messages = new List<(string Text, string Sender, ChatMessageType Type)>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!)
            .Setup(v => v.ChatMessageAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ChatMessageType>()))
            .Callback<string, string, ChatMessageType>((text, sender, type) => messages.Add((text, sender, type)))
            .Returns(ValueTask.CompletedTask);
        return (player, messages);
    }

    private static void SetStrength(Player player, int level)
    {
        player.Attributes![Stats.Level] = level;
        player.Attributes[Stats.MaximumHealth] = 1000;
        foreach (var attribute in new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefensePvm })
        {
            player.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(500, HNMO.AttributeSystem.AggregateType.AddRaw), attribute);
        }
    }
}
