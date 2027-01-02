// <copyright file="BotReplies.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>
/// Lets a server-side bot answer a player who writes to it, or who sends it a letter or asks it for a trade, a duel or a friendship: with a
/// short private message in the language of the player, after the time a person needs to read and type.
/// </summary>
/// <remarks>
/// A bot answers one message at a time. What was written meanwhile waits: the newest message of each of a few players.
/// A player gets a limited number of answers within <see cref="ConversationMemory"/>; with the last one the bot says that it
/// is busy, then it keeps silent, so nobody can flood a chat window or keep a bot talking.
/// The bot remembers the last subject of each player, so "how do I get there?" or "another one?" has a meaning. What it says
/// about itself and the game comes from <see cref="BotKnowledge"/>.
/// The question if it is a bot gets an evasive answer; no answer claims that it is a person.
/// </remarks>
internal static class BotReplies
{
    /// <summary>
    /// The number of answers a player gets from the same bot within <see cref="ConversationMemory"/>.
    /// </summary>
    internal const int MaximumAnswers = 5;

    /// <summary>
    /// The same with <see cref="BotConfiguration.LongConversations"/>.
    /// </summary>
    internal const int MaximumAnswersOfLongConversations = 15;

    /// <summary>
    /// The longest answer in UTF-8 bytes, which every client shows as a whole.
    /// </summary>
    internal const int MaximumAnswerLength = 60;

    /// <summary>
    /// The number of players whose message waits while the bot writes to somebody else.
    /// </summary>
    private const int MaximumWaitingPlayers = 3;

    /// <summary>
    /// A message with more words isn't taken for a follow-up question.
    /// </summary>
    private const int MaximumFollowUpWords = 5;

    /// <summary>
    /// The time after which a bot begins to count the answers to a player again.
    /// </summary>
    internal static readonly TimeSpan ConversationMemory = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan MinimumDelay = TimeSpan.FromSeconds(2.5);

    private static readonly TimeSpan MaximumDelay = TimeSpan.FromSeconds(7);

    private static readonly TimeSpan TypingTimePerLetter = TimeSpan.FromMilliseconds(90);

    private static readonly ConditionalWeakTable<OfflinePlayer, Conversations> States = new();

    /// <summary>
    /// The words (without accents) which tell the subject of a message; the first subject which matches counts.
    /// </summary>
    private static readonly (Topic Topic, string[] Words)[] Words =
    [
        (Topic.AreYouABot, ["bot", "bots", "robot", "npc", "auto", "are you real", "real person", "real player", "human", "nguoi that", "nguoi hay may", "may ha", "phai nguoi"]),
        (Topic.Hunting, ["danh gi", "danh con gi", "danh quai gi", "farm gi", "farm con gi", "san gi", "san con gi", "giet gi", "quai gi", "lam gi do", "lam gi vay", "lam gi the", "lam gi day", "dang lam gi", "khoe khong", "khoe ko", "what are you doing", "what are you hunting", "what are you killing", "what are you farming", "what do you hunt", "which monster", "what monster", "wyd", "how are you", "whats up", "what s up"]),
        (Topic.Where, ["dang o dau", "ban o dau", "may o dau", "anh o dau", "em o dau", "dang train o dau", "dang farm o dau", "dang o map nao", "o map nao vay", "o dau vay", "o dau the", "o dau do", "where are you", "where r u", "where u at", "which map are you", "what map are you", "your location"]),
        (Topic.Training, ["train o dau", "farm o dau", "cay o dau", "luyen o dau", "luyen cap", "len cap", "len level", "len lv", "nen train", "nen farm", "nen di dau", "di map nao", "map nao", "bai nao", "cho nao train", "cho nao farm", "where to train", "where to level", "where to farm", "where to hunt", "where can i", "where should i", "where do i", "best map", "which map", "what map", "level up", "level fast", "leveling", "levelling", "good spot"]),
        (Topic.Level, ["level may", "lv may", "lvl may", "cap may", "cap bao nhieu", "level bao nhieu", "lv bao nhieu", "lvl bao nhieu", "bao nhieu level", "bao nhieu lv", "may reset", "reset may", "bao nhieu reset", "nghe gi", "class gi", "what level", "which level", "what lvl", "what lv", "your level", "your lvl", "ur level", "ur lvl", "how many resets", "your class", "what class", "which class"]),
        (Topic.Event, ["event", "events", "su kien", "blood castle", "devil square", "chaos castle", "bc", "ds"]),
        (Topic.Party, ["party", "pt", "group", "team", "nhom", "to doi", "di chung", "farm chung", "train chung"]),
        (Topic.Guild, ["guild", "clan", "bang hoi", "vao bang", "xin bang"]),
        (Topic.Trade, ["trade", "buy", "sell", "wts", "wtb", "price", "zen", "give me", "mua", "ban do", "giao dich", "trao doi", "gd", "bao nhieu", "xin zen", "xin do", "xin it", "xin ngoc", "cho xin", "cho minh xin", "cho em xin", "cho minh it", "cho em it", "cho minh mon", "cho em mon"]),
        (Topic.Duel, ["duel", "pvp", "1v1", "fight", "pk", "solo", "dau khong", "dau ko", "dau voi", "dau di", "danh nhau"]),
        (Topic.Friend, ["friend", "add me", "ket ban", "lam quen"]),
        (Topic.Thanks, ["thanks", "thank you", "thx", "ty", "cam on", "cam un", "tks"]),
        (Topic.Bye, ["bye", "good night", "gn", "cya", "tam biet", "ngu ngon", "off day"]),
        (Topic.Greeting, ["hi", "hello", "hey", "yo", "sup", "chao", "alo", "xin chao", "helo"]),
    ];

    /// <summary>
    /// Short messages which only have a meaning after another one, as a whole.
    /// </summary>
    private static readonly (Topic Topic, string[] Messages)[] FollowUps =
    [
        (Topic.TrainingWay, ["o dau", "cho nao", "di sao", "di the nao", "di bang gi", "toi do sao", "duong nao", "lam sao toi do", "where", "where is that", "where is it", "how", "how do i get there", "how to get there", "how to go there"]),
        (Topic.AnotherOne, ["con gi nua", "gi nua", "cho khac", "map khac", "khac", "con cho nao khac", "cho nao khac", "con cho nao", "con map nao khac", "sau do", "tiep theo", "roi sao nua", "another", "another one", "other", "others", "any other", "something else", "anything else", "else", "next", "then", "and then", "what else", "and after that", "after that"]),
        (Topic.Same, ["con ban", "con ban thi sao", "ban thi sao", "con anh", "con em", "and you", "you", "u", "what about you", "how about you"]),
        (Topic.Okay, ["ok", "oke", "okay", "okie", "k", "uh", "um", "uhm", "u ha", "uk", "vay ha", "the a", "the ha", "hay", "hay qua", "hay the", "duoc", "really", "nice", "cool", "great", "i see", "haha", "hihi", "lol", "hehe"]),
    ];

    private static readonly string[] VietnameseWords = ["ban", "minh", "em", "anh", "chao", "alo", "oi", "khong", "ko", "nhom", "di", "mua", "cho", "xin", "ha", "nhe", "roi", "la", "phai", "gi", "sao", "dau", "cam", "nguoi", "dang", "nao", "cap", "nua", "vay", "nen", "khac", "su", "kien", "o", "gio"];

    /// <summary>
    /// The subjects a bot has an answer for.
    /// </summary>
    internal enum Topic
    {
        /// <summary>Anything the bot has no answer for.</summary>
        Other,

        /// <summary>The last answer for a while.</summary>
        Busy,

        /// <summary>The place of the bot.</summary>
        Where,

        /// <summary>The level and class of the bot.</summary>
        Level,

        /// <summary>What the bot does or hunts.</summary>
        Hunting,

        /// <summary>A map where the player can train.</summary>
        Training,

        /// <summary>The way to that map.</summary>
        TrainingWay,

        /// <summary>The next event.</summary>
        Event,

        /// <summary>One more map or event than the ones the bot named.</summary>
        AnotherOne,

        /// <summary>The question of the bot's last answer, about the bot.</summary>
        Same,

        /// <summary>A short word which ends a subject.</summary>
        Okay,

        /// <summary>A greeting.</summary>
        Greeting,

        /// <summary>The question if it is a bot.</summary>
        AreYouABot,

        /// <summary>A party, while the bot can join one.</summary>
        Party,

        /// <summary>A party, while the bot is in one with a player.</summary>
        PartyTaken,

        /// <summary>A trade, or a request for items or Zen.</summary>
        Trade,

        /// <summary>A duel.</summary>
        Duel,

        /// <summary>A friendship.</summary>
        Friend,

        /// <summary>A place in the guild of the bot.</summary>
        Guild,

        /// <summary>A letter.</summary>
        Letter,

        /// <summary>The bot waits for the player, who died.</summary>
        Waiting,

        /// <summary>A word of thanks.</summary>
        Thanks,

        /// <summary>A good-bye.</summary>
        Bye,
    }

    /// <summary>
    /// Answers a private message of a player.
    /// </summary>
    /// <param name="player">The player who wrote.</param>
    /// <param name="receiver">The receiver; nothing happens if it isn't a bot.</param>
    /// <param name="message">The message.</param>
    /// <param name="delay">Overrides the delay (used by tests).</param>
    /// <returns>
    /// The task of the answer, and of the answers to what is written meanwhile. It is completed at once when the bot keeps
    /// silent or already writes.
    /// </returns>
    internal static Task AnswerAsync(Player player, Player receiver, string message, TimeSpan? delay = null)
    {
        if (receiver is not OfflinePlayer bot || !CanAnswer(player, bot))
        {
            return Task.CompletedTask;
        }

        var conversations = States.GetOrCreateValue(bot);
        if (!conversations.TryBeginOrWait(player, message))
        {
            return Task.CompletedTask;
        }

        return AnswerAllAsync(player, bot, conversations, message, delay);
    }

    /// <summary>
    /// Tells a player who sent a letter or asked for a trade, a duel or a friendship why nothing comes of it.
    /// </summary>
    /// <param name="player">The player who asked.</param>
    /// <param name="receiver">The asked player; nothing happens if it isn't a bot.</param>
    /// <param name="topic">The subject.</param>
    /// <param name="delay">Overrides the delay (used by tests).</param>
    /// <returns>The task of the answer, which is completed at once when the bot keeps silent.</returns>
    internal static Task DeclineAsync(Player player, Player? receiver, Topic topic, TimeSpan? delay = null)
    {
        if (receiver is not OfflinePlayer bot || !CanAnswer(player, bot))
        {
            return Task.CompletedTask;
        }

        var conversations = States.GetOrCreateValue(bot);
        return conversations.TryBegin()
            ? DeclineAsync(player, bot, conversations, topic, delay)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Finds the subject of a message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The subject.</returns>
    internal static Topic Recognize(string message)
    {
        var text = $" {Simplify(message)} ";
        return Words.FirstOrDefault(entry => entry.Words.Any(word => text.Contains($" {word} ", StringComparison.Ordinal))).Topic;
    }

    /// <summary>
    /// Gets the answers of a subject.
    /// </summary>
    /// <param name="topic">The subject.</param>
    /// <param name="vietnamese">Whether the answers are in Vietnamese; English otherwise.</param>
    /// <returns>The answers.</returns>
    internal static string[] GetAnswers(Topic topic, bool vietnamese) => (topic, vietnamese) switch
    {
        (Topic.Greeting, true) => ["chào bạn", "hi", "alo :)", "chào, đang farm nè"],
        (Topic.Greeting, false) => ["hi", "hey", "hello :)", "yo, busy farming"],
        (Topic.AreYouABot, true) => ["hỏi gì lạ vậy :)", "haha, câu này nghe hoài", "thôi để mình farm đã", "ai mà biết được :D"],
        (Topic.AreYouABot, false) => ["what a question :)", "haha, I hear that a lot", "let me farm in peace", "who knows :D"],
        (Topic.Party, true) => ["lại gần rồi mời nhóm đi", "ok, mời đi", "nhóm hả, mời đi"],
        (Topic.Party, false) => ["come closer and invite me", "sure, invite me", "ok, send the invite"],
        (Topic.PartyTaken, true) => ["đang có nhóm rồi", "để lúc khác nhé, đang đi nhóm"],
        (Topic.PartyTaken, false) => ["already in a party", "maybe later, I have a party"],
        (Topic.Trade, true) => ["mình không giao dịch đâu", "thôi, không mua bán gì hết", "không giao dịch nhé, cảm ơn"],
        (Topic.Trade, false) => ["not trading, sorry", "no trades, thanks", "I don't buy or sell"],
        (Topic.Duel, true) => ["không đấu đâu, đang farm", "thôi, để lúc khác", "đấu gì, lo farm đi :)"],
        (Topic.Duel, false) => ["no duels, I'm farming", "nah, not now", "no thanks, go farm :)"],
        (Topic.Friend, true) => ["mình ít kết bạn lắm, cần gì cứ nhắn", "thôi khỏi thêm bạn, cứ nhắn là được"],
        (Topic.Friend, false) => ["I don't add friends, just write me", "no need for that, just send a message"],
        (Topic.Guild, true) => ["bang mình đủ chỗ rồi", "bang này chỉ có anh em quen thôi", "bang mình không nhận thêm đâu"],
        (Topic.Guild, false) => ["our guild is full, sorry", "only old friends in this guild", "we don't take new members"],
        (Topic.Letter, true) => ["hộp thư đầy rồi, nhắn riêng nhé", "mình không đọc thư đâu, cứ nhắn là được"],
        (Topic.Letter, false) => ["my mailbox is full, just write me here", "I never read letters, send a message"],
        (Topic.Waiting, true) => ["mình chờ ở đây nhé", "cứ về từ từ, mình giữ chỗ cho", "mình đứng đây chờ nhé"],
        (Topic.Waiting, false) => ["I'll wait here", "take your time, I hold the spot", "waiting here for you"],
        (Topic.Thanks, true) => ["không có gì", "ok bạn", "có gì đâu"],
        (Topic.Thanks, false) => ["np", "sure", "you're welcome"],
        (Topic.Bye, true) => ["bye", "ok, gặp sau nhé", "chơi vui nhé"],
        (Topic.Bye, false) => ["bye", "see you", "have fun"],
        (Topic.Busy, true) => ["đang farm, nói sau nhé", "đang bận tay chút, lát nói tiếp", "ừm, để farm xong đã"],
        (Topic.Busy, false) => ["busy farming, later", "monsters here, talk later", "let me finish here first"],
        (Topic.Where, true) => ["đang chạy lòng vòng thôi", "đang trên đường đi"],
        (Topic.Where, false) => ["running around", "on my way somewhere"],
        (Topic.Level, true) => ["cũng thường thôi", "chưa cao đâu"],
        (Topic.Level, false) => ["nothing special", "not that high yet"],
        (Topic.Hunting, true) => ["vẫn vậy thôi, đi farm", "đang farm thôi"],
        (Topic.Hunting, false) => ["same as always, farming", "just farming"],
        (Topic.Training or Topic.TrainingWay, true) => ["cái này mình không rành", "mình cũng không chắc nữa"],
        (Topic.Training or Topic.TrainingWay, false) => ["not sure about that", "I don't know a good place"],
        (Topic.Event, true) => ["không thấy event nào sắp tới", "hôm nay hình như không có"],
        (Topic.Event, false) => ["nothing coming up as far as I know", "no idea, I see none today"],
        (Topic.AnotherOne, true) => ["mình chỉ biết chừng đó thôi", "hết rồi, chỉ có vậy"],
        (Topic.AnotherOne, false) => ["that's all I know", "no, just that"],
        (Topic.Okay, true) => [":)", "ừ", "ok"],
        (Topic.Okay, false) => [":)", "yep", "ok"],
        (_, true) => ["là sao bạn?", "mình chưa hiểu ý bạn", "hả, ý bạn là gì?", "nói rõ hơn chút được không"],
        (_, false) => ["what do you mean?", "sorry, I didn't get that", "hm? say that again", "not sure what you mean"],
    };

    /// <summary>
    /// Finds the subject of a message which follows other ones.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="last">The last subject the bot and the player had.</param>
    /// <returns>The subject.</returns>
    internal static Topic Recognize(string message, Topic last)
    {
        var text = Simplify(message);
        if (text.Count(c => c == ' ') < MaximumFollowUpWords
            && FollowUps.FirstOrDefault(entry => entry.Messages.Contains(text)) is { Messages: not null } followUp)
        {
            var isAboutTraining = last is Topic.Training or Topic.TrainingWay;
            switch (followUp.Topic)
            {
                case Topic.TrainingWay when !isAboutTraining:
                    return text is "how" ? Topic.Other : Topic.Where;
                case Topic.AnotherOne when !isAboutTraining && last is not Topic.Event:
                    return Topic.Other;
                case Topic.Same:
                    return last is Topic.Level or Topic.Where ? last : Topic.Hunting;
                default:
                    return followUp.Topic;
            }
        }

        return Recognize(message);
    }

    /// <summary>
    /// Brings a text into lower case words without accents and punctuation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The words with one space between them.</returns>
    internal static string Simplify(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var letter = c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c);
            if (char.IsLetterOrDigit(letter))
            {
                result.Append(letter);
            }
            else if (result.Length > 0 && result[^1] != ' ')
            {
                result.Append(' ');
            }
        }

        return result.ToString().Trim();
    }

    private static bool CanAnswer(Player player, OfflinePlayer bot)
        => BotFairnessRules.IsBot(bot)
           && player is not OfflinePlayer
           && BotFeaturePlugIn.GetConfiguration(bot.GameContext) is not { AnswerPlayers: false }
           && player.SelectedCharacter?.Name is not null
           && bot.SelectedCharacter?.Name is not null;

    private static async Task AnswerAllAsync(Player player, OfflinePlayer bot, Conversations conversations, string message, TimeSpan? delay)
    {
        var next = (Player: player, Message: message);
        do
        {
            try
            {
                await AnswerOneAsync(next.Player, bot, conversations, next.Message, delay).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                bot.Logger.LogError(ex, "Bot '{Name}' couldn't answer.", bot.SelectedCharacter?.Name);
            }
        }
        while (conversations.TryGetNext(out next));
    }

    private static async Task DeclineAsync(Player player, OfflinePlayer bot, Conversations conversations, Topic topic, TimeSpan? delay)
    {
        try
        {
            if (conversations.Count(player.SelectedCharacter!.Name, GetMaximumAnswers(bot), DateTime.UtcNow) is { } talk)
            {
                var isVietnamese = IsVietnamese(player);
                await SayAsync(player, bot, conversations.Pick(GetAnswers(talk.IsLastAnswer ? Topic.Busy : topic, isVietnamese)), delay).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Bot '{Name}' couldn't answer.", bot.SelectedCharacter?.Name);
        }

        // Somebody may have written meanwhile.
        if (conversations.TryGetNext(out var next))
        {
            await AnswerAllAsync(next.Player, bot, conversations, next.Message, delay).ConfigureAwait(false);
        }
    }

    private static async Task AnswerOneAsync(Player player, OfflinePlayer bot, Conversations conversations, string message, TimeSpan? delay)
    {
        if (!CanAnswer(player, bot)
            || conversations.Count(player.SelectedCharacter!.Name, GetMaximumAnswers(bot), DateTime.UtcNow) is not { } talk)
        {
            return;
        }

        var topic = Recognize(message, talk.Topic);
        var isVietnamese = IsVietnamese(message)
                           || (!IsEnglish(message) && (talk.IsVietnamese ?? IsVietnamese(player)));
        talk.IsVietnamese = isVietnamese;
        if (talk.IsLastAnswer)
        {
            await SayAsync(player, bot, conversations.Pick(GetAnswers(Topic.Busy, isVietnamese)), delay).ConfigureAwait(false);
            return;
        }

        if (topic == Topic.Party && BotPartyHandler.HasHumanCompanion(bot))
        {
            topic = Topic.PartyTaken;
        }

        // "Another one" goes on in the list of the last subject, any other question starts at its beginning.
        var asked = topic;
        if (topic == Topic.AnotherOne)
        {
            asked = talk.Topic == Topic.Event ? Topic.Event : Topic.Training;
            talk.Number++;
        }
        else if (topic is Topic.Training or Topic.Event)
        {
            talk.Number = 0;
            talk.Question = Simplify(message);
        }

        string[] answers = [.. BotKnowledge.GetAnswers(asked, bot, player, talk.Question, talk.Number, isVietnamese)
            .Where(text => Encoding.UTF8.GetByteCount(text) <= MaximumAnswerLength)];
        if (answers.Length == 0)
        {
            answers = GetAnswers(topic, isVietnamese);
        }

        // A greeting, thanks or an "ok" doesn't end the subject.
        if (topic is not (Topic.Other or Topic.Greeting or Topic.Thanks or Topic.Okay or Topic.AnotherOne))
        {
            talk.Topic = topic;
        }

        await SayAsync(player, bot, conversations.Pick(answers), delay).ConfigureAwait(false);
    }

    private static async Task SayAsync(Player player, OfflinePlayer bot, string answer, TimeSpan? delay)
    {
        var playerName = player.SelectedCharacter?.Name;
        await Task.Delay(delay ?? GetDelay(answer)).ConfigureAwait(false);
        if (bot.PlayerState.CurrentState.IsDisconnectedOrFinished()
            || player.PlayerState.CurrentState.IsDisconnectedOrFinished()
            || playerName is null
            || player.SelectedCharacter?.Name != playerName
            || bot.SelectedCharacter?.Name is not { } botName)
        {
            return;
        }

        await player.InvokeViewPlugInAsync<IChatViewPlugIn>(p => p.ChatMessageAsync(answer, botName, ChatMessageType.Whisper)).ConfigureAwait(false);
        ChatLogPlugIn.Record(bot, ChatMessageType.Whisper, playerName, answer);
    }

    private static int GetMaximumAnswers(OfflinePlayer bot)
        => BotFeaturePlugIn.GetConfiguration(bot.GameContext) is { LongConversations: false }
            ? MaximumAnswers
            : (int)Math.Round(MaximumAnswersOfLongConversations * (BotNature.Of(bot)?.Talkativeness ?? 1));

    /// <summary>Gets a natural human-like pause (2.5 to 7 seconds) before refusing a friend or trade request.</summary>
    internal static TimeSpan GetNaturalRefusalDelay()
        => MinimumDelay + TimeSpan.FromMilliseconds(Rand.NextInt(0, (int)(MaximumDelay - MinimumDelay).TotalMilliseconds));

    private static TimeSpan GetDelay(string answer)
        => MinimumDelay
           + (TypingTimePerLetter * answer.Length)
           + TimeSpan.FromMilliseconds(Rand.NextInt(0, (int)(MaximumDelay - MinimumDelay).TotalMilliseconds));

    private static bool IsVietnamese(Player player)
        => string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    private static bool IsVietnamese(string message)
        => message.Any(c => c is 'đ' or 'Đ' or 'ơ' or 'Ơ' or 'ư' or 'Ư' or 'ă' or 'Ă' or (>= '\u1EA0' and <= '\u1EF9'))
           || Simplify(message).Split(' ').Count(word => VietnameseWords.Contains(word)) >= 2;

    // An English sentence: only then a player with a Vietnamese game gets an English answer.
    private static bool IsEnglish(string message)
        => $" {Simplify(message)} " is var text
           && new[] { " you ", " are ", " the ", " want ", " what ", " thanks ", " hello " }.Any(word => text.Contains(word, StringComparison.Ordinal));

    /// <summary>
    /// What a bot remembers of its conversations.
    /// </summary>
    private sealed class Conversations
    {
        private readonly Dictionary<string, Talk> _talks = new(StringComparer.OrdinalIgnoreCase);

        private readonly List<(Player Player, string Message)> _waiting = [];

        private readonly Lock _lock = new();

        private bool _isTyping;

        private string? _lastAnswer;

        /// <summary>Begins an answer, unless one is being written.</summary>
        /// <returns><c>true</c>, if the bot answers.</returns>
        public bool TryBegin()
        {
            lock (this._lock)
            {
                return !this._isTyping && (this._isTyping = true);
            }
        }

        /// <summary>Begins an answer, or keeps the message until the current one is written.</summary>
        /// <param name="player">The player.</param>
        /// <param name="message">The message.</param>
        /// <returns><c>true</c>, if the bot answers now.</returns>
        public bool TryBeginOrWait(Player player, string message)
        {
            lock (this._lock)
            {
                if (!this._isTyping)
                {
                    return this._isTyping = true;
                }

                var index = this._waiting.FindIndex(entry => ReferenceEquals(entry.Player, player));
                if (index >= 0)
                {
                    this._waiting[index] = (player, message);
                }
                else if (this._waiting.Count < MaximumWaitingPlayers)
                {
                    this._waiting.Add((player, message));
                }

                return false;
            }
        }

        /// <summary>Ends an answer and takes the next message; without one, the bot stops writing.</summary>
        /// <param name="next">The player and the message.</param>
        /// <returns><c>true</c>, if there is one.</returns>
        public bool TryGetNext(out (Player Player, string Message) next)
        {
            lock (this._lock)
            {
                this._isTyping = this._waiting.Count > 0;
                next = this._waiting.FirstOrDefault();
                if (this._isTyping)
                {
                    this._waiting.RemoveAt(0);
                }

                return this._isTyping;
            }
        }

        /// <summary>Counts an answer to a player.</summary>
        /// <param name="player">The name of the player.</param>
        /// <param name="maximum">The number of answers the player gets.</param>
        /// <param name="nowUtc">The current time.</param>
        /// <returns>What the bot remembers of this player; <c>null</c>, if the player got enough answers.</returns>
        public Talk? Count(string player, int maximum, DateTime nowUtc)
        {
            lock (this._lock)
            {
                foreach (var old in this._talks.Where(p => nowUtc - p.Value.SinceUtc > ConversationMemory).Select(p => p.Key).ToList())
                {
                    this._talks.Remove(old);
                }

                if (!this._talks.TryGetValue(player, out var talk))
                {
                    this._talks.Add(player, talk = new Talk(nowUtc));
                }

                if (talk.Answers >= maximum)
                {
                    return null;
                }

                talk.Answers++;
                talk.IsLastAnswer = talk.Answers == maximum;
                return talk;
            }
        }

        /// <summary>Picks an answer, never the same one twice in a row.</summary>
        /// <param name="answers">The answers.</param>
        /// <returns>The picked answer.</returns>
        public string Pick(string[] answers)
        {
            lock (this._lock)
            {
                var others = answers.Where(answer => answer != this._lastAnswer).DefaultIfEmpty(answers[0]).ToArray();
                return this._lastAnswer = others[Rand.NextInt(0, others.Length)];
            }
        }
    }

    /// <summary>
    /// What a bot remembers of a player. Only the answer which is being written changes it.
    /// </summary>
    /// <param name="sinceUtc">The time of the first message.</param>
    private sealed class Talk(DateTime sinceUtc)
    {
        /// <summary>Gets the time of the first message.</summary>
        public DateTime SinceUtc { get; } = sinceUtc;

        /// <summary>Gets or sets the number of answers.</summary>
        public int Answers { get; set; }

        /// <summary>Gets or sets a value indicating whether the current answer is the last one for a while.</summary>
        public bool IsLastAnswer { get; set; }

        /// <summary>Gets or sets the last subject.</summary>
        public Topic Topic { get; set; }

        /// <summary>Gets or sets the simplified text of the last question about a map or an event.</summary>
        public string Question { get; set; } = string.Empty;

        /// <summary>Gets or sets the place of the last answer in the list of maps or events.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets a value indicating whether the player writes in Vietnamese.</summary>
        public bool? IsVietnamese { get; set; }
    }
}
