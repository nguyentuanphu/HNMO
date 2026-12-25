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
/// A bot answers one message at a time, and a player only <see cref="MaximumAnswers"/> times within
/// <see cref="ConversationMemory"/>; then it keeps silent, so nobody can flood a chat window or keep a bot talking.
/// The question if it is a bot gets an evasive answer; no answer claims that it is a person.
/// </remarks>
internal static class BotReplies
{
    /// <summary>
    /// The number of answers a player gets from the same bot within <see cref="ConversationMemory"/>.
    /// </summary>
    internal const int MaximumAnswers = 5;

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
        (Topic.Party, ["party", "pt", "group", "team", "nhom", "to doi", "di chung", "farm chung", "train chung"]),
        (Topic.Guild, ["guild", "clan", "bang hoi", "vao bang", "xin bang"]),
        (Topic.Trade, ["trade", "buy", "sell", "wts", "wtb", "price", "zen", "give me", "mua", "ban do", "giao dich", "trao doi", "gd", "bao nhieu", "xin zen", "xin do", "xin it", "xin ngoc", "cho xin", "cho minh xin", "cho em xin", "cho minh it", "cho em it", "cho minh mon", "cho em mon"]),
        (Topic.Duel, ["duel", "pvp", "1v1", "fight", "pk", "solo", "dau khong", "dau ko", "dau voi", "dau di", "danh nhau"]),
        (Topic.Friend, ["friend", "add me", "ket ban", "lam quen"]),
        (Topic.Thanks, ["thanks", "thank you", "thx", "ty", "cam on", "cam un", "tks"]),
        (Topic.Bye, ["bye", "good night", "gn", "cya", "tam biet", "ngu ngon", "off day"]),
        (Topic.Greeting, ["hi", "hello", "hey", "yo", "sup", "chao", "alo", "xin chao", "helo"]),
    ];

    private static readonly string[] VietnameseWords = ["ban", "minh", "em", "anh", "chao", "alo", "oi", "khong", "ko", "nhom", "di", "mua", "cho", "xin", "ha", "nhe", "roi", "la", "phai", "gi", "sao", "dau", "cam", "nguoi"];

    /// <summary>
    /// The subjects a bot has an answer for.
    /// </summary>
    internal enum Topic
    {
        /// <summary>Anything else.</summary>
        Other,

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
    /// <returns>The task of the answer, which is completed at once when the bot keeps silent.</returns>
    internal static Task AnswerAsync(Player player, Player receiver, string message, TimeSpan? delay = null)
    {
        var topic = Recognize(message);
        if (topic == Topic.Party && receiver is OfflinePlayer bot && BotPartyHandler.HasHumanCompanion(bot))
        {
            topic = Topic.PartyTaken;
        }

        return ReactAsync(player, receiver, topic, IsVietnamese(message) || (IsVietnamese(player) && !IsEnglish(message)), delay);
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
        => ReactAsync(player, receiver, topic, IsVietnamese(player), delay);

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
        (Topic.Thanks, true) => ["không có gì", "ok bạn", "có gì đâu"],
        (Topic.Thanks, false) => ["np", "sure", "you're welcome"],
        (Topic.Bye, true) => ["bye", "ok, gặp sau nhé", "chơi vui nhé"],
        (Topic.Bye, false) => ["bye", "see you", "have fun"],
        (_, true) => ["đang farm, nói sau nhé", "ờ", "hihi", "đang bận tay chút", "ừm, để farm xong đã"],
        (_, false) => ["busy farming, later", "hm", "lol", "one moment, monsters here", "let me finish here first"],
    };

    private static async Task ReactAsync(Player player, Player? receiver, Topic topic, bool vietnamese, TimeSpan? delay)
    {
        if (receiver is not OfflinePlayer bot
            || !BotFairnessRules.IsBot(bot)
            || player is OfflinePlayer
            || BotFeaturePlugIn.GetConfiguration(bot.GameContext) is { AnswerPlayers: false }
            || player.SelectedCharacter?.Name is not { } playerName
            || bot.SelectedCharacter?.Name is not { } botName)
        {
            return;
        }

        var conversations = States.GetOrCreateValue(bot);
        if (!conversations.TryBegin(playerName, DateTime.UtcNow))
        {
            return;
        }

        try
        {
            var answer = conversations.Pick(GetAnswers(topic, vietnamese));
            await Task.Delay(delay ?? GetDelay(answer)).ConfigureAwait(false);
            if (bot.PlayerState.CurrentState.IsDisconnectedOrFinished()
                || player.PlayerState.CurrentState.IsDisconnectedOrFinished()
                || player.SelectedCharacter?.Name != playerName)
            {
                return;
            }

            await player.InvokeViewPlugInAsync<IChatViewPlugIn>(p => p.ChatMessageAsync(answer, botName, ChatMessageType.Whisper)).ConfigureAwait(false);
            ChatLogPlugIn.Record(bot, ChatMessageType.Whisper, playerName, answer);
        }
        catch (Exception ex)
        {
            bot.Logger.LogError(ex, "Bot '{Name}' couldn't answer.", botName);
        }
        finally
        {
            conversations.End();
        }
    }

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
    /// Brings a text into lower case words without accents and punctuation.
    /// </summary>
    private static string Simplify(string text)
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

    /// <summary>
    /// What a bot remembers of its conversations.
    /// </summary>
    private sealed class Conversations
    {
        private readonly Dictionary<string, (int Answers, DateTime SinceUtc)> _players = new(StringComparer.OrdinalIgnoreCase);

        private readonly Lock _lock = new();

        private bool _isTyping;

        private string? _lastAnswer;

        /// <summary>Begins an answer, unless one is being written or the player already got enough of them.</summary>
        /// <param name="player">The name of the player.</param>
        /// <param name="nowUtc">The current time.</param>
        /// <returns><c>true</c>, if the bot answers.</returns>
        public bool TryBegin(string player, DateTime nowUtc)
        {
            lock (this._lock)
            {
                foreach (var old in this._players.Where(p => nowUtc - p.Value.SinceUtc > ConversationMemory).Select(p => p.Key).ToList())
                {
                    this._players.Remove(old);
                }

                var (answers, since) = this._players.GetValueOrDefault(player, (0, nowUtc));
                if (this._isTyping || answers >= MaximumAnswers)
                {
                    return false;
                }

                this._players[player] = (answers + 1, since);
                this._isTyping = true;
                return true;
            }
        }

        /// <summary>Ends an answer.</summary>
        public void End()
        {
            lock (this._lock)
            {
                this._isTyping = false;
            }
        }

        /// <summary>Picks an answer, never the same one twice in a row.</summary>
        /// <param name="answers">The answers.</param>
        /// <returns>The picked answer.</returns>
        public string Pick(string[] answers)
        {
            lock (this._lock)
            {
                var others = answers.Where(answer => answer != this._lastAnswer).ToArray();
                return this._lastAnswer = others[Rand.NextInt(0, others.Length)];
            }
        }
    }
}
