// <copyright file="OfflineSmartBotChatEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Globalization;
using System.Threading;

/// <summary>
/// 100% offline, deterministic, thread-safe smart bot persona and game-event reactive chat engine.
/// </summary>
public sealed class OfflineSmartBotChatEngine
{
    private const int MaxContextTokenLength = 32;

    private static readonly IReadOnlyDictionary<(Persona Persona, Trigger Trigger, Language Language), string[]> Templates = BuildTemplates();

    private readonly Options _options;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private readonly Queue<DateTimeOffset> _globalWindowTimestamps = new();
    private readonly Dictionary<string, BotRateLimitState> _botStates = new(StringComparer.Ordinal);

    private DateTimeOffset? _lastGlobalEmitUtc;
    private bool _isEnabled;

    /// <summary>
    /// Initializes a new instance of the <see cref="OfflineSmartBotChatEngine"/> class.
    /// </summary>
    /// <param name="options">Optional rate-limiter and feature configuration.</param>
    /// <param name="timeProvider">Optional clock provider for deterministic time control in tests.</param>
    public OfflineSmartBotChatEngine(Options? options = null, TimeProvider? timeProvider = null)
    {
        this._options = (options ?? new Options()).Validate();
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._isEnabled = this._options.EnabledByDefault;
    }

    /// <summary>
    /// Bot chat persona styles.
    /// </summary>
    public enum Persona
    {
        /// <summary>Warm, encouraging, and welcoming.</summary>
        Friendly = 0,

        /// <summary>Trade-focused, price-savvy, and opportunistic.</summary>
        Merchant = 1,

        /// <summary>Experienced, tactical, and nostalgic.</summary>
        Veteran = 2,

        /// <summary>Blunt, skeptical, and mildly irritable.</summary>
        Grumpy = 3,
    }

    /// <summary>
    /// Supported game-event chat triggers.
    /// </summary>
    public enum Trigger
    {
        /// <summary>A player successfully upgrades an item to +15.</summary>
        ItemPlus15 = 0,

        /// <summary>A boss monster is defeated.</summary>
        BossKill = 1,

        /// <summary>A new player joins the server or map.</summary>
        NewPlayerJoin = 2,

        /// <summary>A player-versus-player kill or PK event occurs.</summary>
        PkReaction = 3,

        /// <summary>Ambient marketplace / trade chatter.</summary>
        MarketChatter = 4,
    }

    /// <summary>
    /// Supported output languages.
    /// </summary>
    public enum Language
    {
        /// <summary>Vietnamese.</summary>
        Vi = 0,

        /// <summary>English.</summary>
        En = 1,
    }

    /// <summary>
    /// Reason why a chat generation request was suppressed.
    /// </summary>
    public enum SuppressionReason
    {
        /// <summary>Not suppressed; a message was emitted.</summary>
        None = 0,

        /// <summary>The host disabled the engine.</summary>
        Disabled = 1,

        /// <summary>The bot identifier was empty or whitespace.</summary>
        InvalidBotId = 2,

        /// <summary>Global cooldown between any two bot messages has not elapsed.</summary>
        GlobalCooldown = 3,

        /// <summary>Global message cap within the sliding window was reached.</summary>
        GlobalWindowLimit = 4,

        /// <summary>Per-bot cooldown has not elapsed.</summary>
        PerBotCooldown = 5,

        /// <summary>Per-bot message cap within the sliding window was reached.</summary>
        PerBotWindowLimit = 6,

        /// <summary>Required context (such as a real item or map name) was missing.</summary>
        MissingContext = 7,
    }

    /// <summary>
    /// Gets or sets a value indicating whether the smart bot chat engine is enabled by the host.
    /// </summary>
    public bool IsEnabled
    {
        get
        {
            lock (this._gate)
            {
                return this._isEnabled;
            }
        }

        set
        {
            lock (this._gate)
            {
                this._isEnabled = value;
            }
        }
    }

    /// <summary>
    /// Parses a persona identifier string (<c>friendly</c>, <c>merchant</c>, <c>veteran</c>, <c>grumpy</c>).
    /// </summary>
    /// <param name="value">The persona string.</param>
    /// <param name="persona">The parsed persona.</param>
    /// <returns><c>true</c> if parsed successfully; otherwise <c>false</c>.</returns>
    public static bool TryParsePersona(string? value, out Persona persona)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "friendly":
                persona = Persona.Friendly;
                return true;
            case "merchant":
                persona = Persona.Merchant;
                return true;
            case "veteran":
                persona = Persona.Veteran;
                return true;
            case "grumpy":
                persona = Persona.Grumpy;
                return true;
            default:
                persona = default;
                return false;
        }
    }

    /// <summary>
    /// Parses a trigger identifier string (<c>item_plus_15</c>, <c>boss_kill</c>, <c>new_player_join</c>, <c>pk_reaction</c>, <c>market_chatter</c>).
    /// </summary>
    /// <param name="value">The trigger string.</param>
    /// <param name="trigger">The parsed trigger.</param>
    /// <returns><c>true</c> if parsed successfully; otherwise <c>false</c>.</returns>
    public static bool TryParseTrigger(string? value, out Trigger trigger)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "item_plus_15":
            case "itemplus15":
                trigger = Trigger.ItemPlus15;
                return true;
            case "boss_kill":
            case "bosskill":
                trigger = Trigger.BossKill;
                return true;
            case "new_player_join":
            case "newplayerjoin":
                trigger = Trigger.NewPlayerJoin;
                return true;
            case "pk_reaction":
            case "pkreaction":
                trigger = Trigger.PkReaction;
                return true;
            case "market_chatter":
            case "marketchatter":
                trigger = Trigger.MarketChatter;
                return true;
            default:
                trigger = default;
                return false;
        }
    }

    /// <summary>
    /// Parses a language identifier string (<c>vi</c>, <c>en</c>).
    /// </summary>
    /// <param name="value">The language string.</param>
    /// <param name="language">The parsed language.</param>
    /// <returns><c>true</c> if parsed successfully; otherwise <c>false</c>.</returns>
    public static bool TryParseLanguage(string? value, out Language language)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "vi":
            case "vn":
            case "vietnamese":
                language = Language.Vi;
                return true;
            case "en":
            case "english":
                language = Language.En;
                return true;
            default:
                language = default;
                return false;
        }
    }

    /// <summary>
    /// Attempts to generate an offline persona-driven chat message for a game event, enforcing host toggle and rate limits.
    /// </summary>
    /// <param name="botId">Unique identifier of the bot emitting the message.</param>
    /// <param name="persona">The bot persona.</param>
    /// <param name="trigger">The game event trigger.</param>
    /// <param name="language">The target language.</param>
    /// <param name="context">Optional event context tokens.</param>
    /// <param name="seed">Optional deterministic seed for template selection.</param>
    /// <returns>A <see cref="ChatResult"/> describing whether a message was emitted or suppressed.</returns>
    public ChatResult TryGenerateChat(
        string botId,
        Persona persona,
        Trigger trigger,
        Language language,
        ChatContext? context = null,
        int? seed = null)
    {
        if (string.IsNullOrWhiteSpace(botId))
        {
            return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.InvalidBotId);
        }

        var normalizedBotId = botId.Trim();
        var now = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            if (!this._isEnabled)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.Disabled);
            }

            if (this._options.GlobalCooldown > TimeSpan.Zero
                && this._lastGlobalEmitUtc is { } lastGlobal
                && (now - lastGlobal) < this._options.GlobalCooldown)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.GlobalCooldown);
            }

            PruneExpired(this._globalWindowTimestamps, now, this._options.GlobalWindow);
            if (this._globalWindowTimestamps.Count >= this._options.MaxGlobalMessagesPerWindow)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.GlobalWindowLimit);
            }

            if (!this._botStates.TryGetValue(normalizedBotId, out var botState))
            {
                botState = new BotRateLimitState();
                this._botStates[normalizedBotId] = botState;
            }

            if (this._options.PerBotCooldown > TimeSpan.Zero
                && botState.LastEmitUtc is { } lastBotEmit
                && (now - lastBotEmit) < this._options.PerBotCooldown)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.PerBotCooldown);
            }

            PruneExpired(botState.WindowTimestamps, now, this._options.PerBotWindow);
            if (botState.WindowTimestamps.Count >= this._options.MaxMessagesPerBotPerWindow)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.PerBotWindowLimit);
            }

            var message = RenderMessage(persona, trigger, language, context, seed);
            if (message is null)
            {
                return ChatResult.Suppressed(persona, trigger, language, SuppressionReason.MissingContext);
            }

            this._lastGlobalEmitUtc = now;
            this._globalWindowTimestamps.Enqueue(now);
            botState.LastEmitUtc = now;
            botState.WindowTimestamps.Enqueue(now);

            return new ChatResult(true, message, persona, trigger, language, SuppressionReason.None);
        }
    }

    private static void PruneExpired(Queue<DateTimeOffset> timestamps, DateTimeOffset now, TimeSpan window)
    {
        if (window <= TimeSpan.Zero)
        {
            timestamps.Clear();
            return;
        }

        var cutoff = now - window;
        while (timestamps.Count > 0 && timestamps.Peek() <= cutoff)
        {
            timestamps.Dequeue();
        }
    }

    private static string? RenderMessage(
        Persona persona,
        Trigger trigger,
        Language language,
        ChatContext? context,
        int? seed)
    {
        if (!Templates.TryGetValue((persona, trigger, language), out var candidates) || candidates.Length == 0)
        {
            candidates = Templates[(Persona.Friendly, Trigger.MarketChatter, language)];
        }

        var index = seed.HasValue
            ? new Random(seed.Value).Next(candidates.Length)
            : Random.Shared.Next(candidates.Length);

        var template = candidates[index];
        var safeContext = context ?? ChatContext.Empty;

        var needsItem = template.Contains("{ItemName}", StringComparison.Ordinal);
        var needsMap = template.Contains("{MapName}", StringComparison.Ordinal);
        if ((needsItem && string.IsNullOrWhiteSpace(safeContext.ItemName))
            || (needsMap && string.IsNullOrWhiteSpace(safeContext.MapName)))
        {
            return null;
        }

        var playerName = SanitizeToken(
            safeContext.PlayerName,
            language == Language.Vi ? "chiến hữu" : "adventurer");
        var itemName = needsItem ? SanitizeToken(safeContext.ItemName, string.Empty) : string.Empty;
        var bossName = SanitizeToken(
            safeContext.BossName,
            language == Language.Vi ? "Boss" : "the Boss");
        var mapName = needsMap ? SanitizeToken(safeContext.MapName, string.Empty) : string.Empty;

        return template
            .Replace("{PlayerName}", playerName, StringComparison.Ordinal)
            .Replace("{ItemName}", itemName, StringComparison.Ordinal)
            .Replace("{BossName}", bossName, StringComparison.Ordinal)
            .Replace("{MapName}", mapName, StringComparison.Ordinal)
            .Trim();
    }

    private static string SanitizeToken(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var builder = new StringBuilder(Math.Min(raw.Length, MaxContextTokenLength));
        var previousWasSpace = false;

        foreach (var ch in raw.Trim())
        {
            if (ch is '{' or '}')
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                    previousWasSpace = true;
                }
            }
            else if (char.IsControl(ch))
            {
                continue;
            }
            else
            {
                builder.Append(ch);
                previousWasSpace = false;
            }

            if (builder.Length >= MaxContextTokenLength)
            {
                break;
            }
        }

        var sanitized = builder.ToString().Trim();
        return string.IsNullOrEmpty(sanitized) ? fallback : sanitized;
    }

    private static IReadOnlyDictionary<(Persona, Trigger, Language), string[]> BuildTemplates()
    {
        return new Dictionary<(Persona, Trigger, Language), string[]>
        {
            // Friendly - VI
            [(Persona.Friendly, Trigger.ItemPlus15, Language.Vi)] =
            [
                "Chúc mừng {PlayerName} vừa đập thành công {ItemName} lên +15! Quá đỉnh luôn!",
                "Ôi {ItemName} +15 sáng rực trời rồi {PlayerName} ơi, xin vía may mắn nhé!",
                "Tuyệt vời quá {PlayerName}! {ItemName} +15 nhìn mê thật sự!",
            ],
            [(Persona.Friendly, Trigger.BossKill, Language.Vi)] =
            [
                "Hoan hô {PlayerName} đã hạ gục {BossName} tại {MapName}! Rớt đồ ngon không?",
                "Team hạ {BossName} ở {MapName} mượt quá, chúc mừng {PlayerName} nhé!",
                "{BossName} ở {MapName} cuối cùng cũng gục trước {PlayerName} rồi!",
            ],
            [(Persona.Friendly, Trigger.NewPlayerJoin, Language.Vi)] =
            [
                "Chào mừng {PlayerName} đến với {MapName}! Cần hỗ trợ gì cứ ới mình nhé.",
                "Chào bạn mới {PlayerName}! Chúc bạn có những giờ phút cày cuốc vui vẻ ở {MapName}.",
                "Rất vui được gặp {PlayerName} tại {MapName}, chúc bạn sớm săn được nhiều đồ xịn!",
            ],
            [(Persona.Friendly, Trigger.PkReaction, Language.Vi)] =
            [
                "Ái chà, ở {MapName} đang giao lưu PK căng thẳng quá {PlayerName} ơi, bình tĩnh nha!",
                "{PlayerName} vừa có pha so tài nảy lửa ở {MapName} kìa, anh em giữ hòa khí nhé!",
                "Đánh nhau vui vẻ thôi nha {PlayerName}, đừng để đỏ quạch ở {MapName} đó!",
            ],
            [(Persona.Friendly, Trigger.MarketChatter, Language.Vi)] =
            [
                "Hôm nay {MapName} đông vui ghê, chúc anh em cày cuốc thuận lợi nhé!",
                "Nghỉ tay một chút ở {MapName} rồi lát lại đi săn tiếp anh em ơi.",
                "Không khí ở {MapName} hôm nay nhộn nhịp thật, đi cùng đồng đội cho vui!",
            ],

            // Friendly - EN
            [(Persona.Friendly, Trigger.ItemPlus15, Language.En)] =
            [
                "Huge congrats {PlayerName} on hitting +15 on {ItemName}! Amazing luck!",
                "Whoa, {ItemName} +15 is shining bright, {PlayerName}! Share some of that luck!",
                "Awesome job {PlayerName}! That {ItemName} +15 looks incredible!",
            ],
            [(Persona.Friendly, Trigger.BossKill, Language.En)] =
            [
                "Way to go {PlayerName}! Taking down {BossName} in {MapName} was clean!",
                "Congrats to {PlayerName} on defeating {BossName} in {MapName}! Hope the drop was great!",
                "{BossName} in {MapName} stood no chance against {PlayerName}!",
            ],
            [(Persona.Friendly, Trigger.NewPlayerJoin, Language.En)] =
            [
                "Welcome to {MapName}, {PlayerName}! Let us know if you need a hand.",
                "Hey {PlayerName}, glad to have you in {MapName}! Enjoy the adventure!",
                "Welcome aboard {PlayerName}! Wishing you awesome drops in {MapName}.",
            ],
            [(Persona.Friendly, Trigger.PkReaction, Language.En)] =
            [
                "Whoa, things are heating up in {MapName}! Good fight {PlayerName}, keep it fun!",
                "Spicy duel in {MapName} with {PlayerName}! Stay friendly out there, folks!",
                "Careful out in {MapName}, {PlayerName}! Hope everyone is having a good duel.",
            ],
            [(Persona.Friendly, Trigger.MarketChatter, Language.En)] =
            [
                "It's lively around {MapName} today! Hope everyone is having a great hunt.",
                "Taking a short breather in {MapName}—good luck with your drops today!",
                "Great crowd in {MapName} today, always fun seeing players team up!",
            ],

            // Merchant - VI
            [(Persona.Merchant, Trigger.ItemPlus15, Language.Vi)] =
            [
                "{ItemName} +15 của {PlayerName} đúng là hàng hiếm khó gặp luôn!",
                "Chúc mừng {PlayerName}! {ItemName} +15 nhìn chất lượng thật sự!",
                "Đồ {ItemName} +15 thế này hiếm lắm {PlayerName}, giữ cẩn thận nhé!",
            ],
            [(Persona.Merchant, Trigger.BossKill, Language.Vi)] =
            [
                "{PlayerName} vừa hạ {BossName} ở {MapName} xong, chúc mừng rớt đồ ngon nhé!",
                "Săn {BossName} ở {MapName} mượt quá {PlayerName}, hy vọng nhặt được đồ xịn!",
                "Nghe tin {BossName} gục tại {MapName}, {PlayerName} đánh chuẩn thật!",
            ],
            [(Persona.Merchant, Trigger.NewPlayerJoin, Language.Vi)] =
            [
                "Chào {PlayerName} tới {MapName}! Chúc bạn khởi đầu thật nhiều may mắn!",
                "{PlayerName} mới vào {MapName} à? Nhớ cất ngọc và đồ quý vào hòm nhé.",
                "Chào mừng {PlayerName} đến {MapName}, chúc bạn săn được nhiều đồ đẹp!",
            ],
            [(Persona.Merchant, Trigger.PkReaction, Language.Vi)] =
            [
                "PK ở {MapName} căng thật đấy, {PlayerName} nhớ mang đủ bình máu nha!",
                "{PlayerName} giao tranh ở {MapName} quyết liệt quá, chú ý độ bền giáp nhé!",
                "Trận đấu ở {MapName} nảy lửa quá {PlayerName}, giữ vững phong độ nha.",
            ],
            [(Persona.Merchant, Trigger.MarketChatter, Language.Vi)] =
            [
                "Đứng nghỉ ở {MapName} kiểm tra lại rương đồ trước khi đi săn tiếp.",
                "Hôm nay {MapName} đông vui quá, chúc mọi người nhặt được nhiều ngọc!",
                "Chuẩn bị xong bình máu rồi, lát nữa xuất phát rời {MapName} đi train thôi!",
            ],

            // Merchant - EN
            [(Persona.Merchant, Trigger.ItemPlus15, Language.En)] =
            [
                "That {ItemName} +15 by {PlayerName} is a true treasure! Well played!",
                "Nice roll {PlayerName}! That {ItemName} +15 shines bright!",
                "{ItemName} +15 is a rare sight—congrats {PlayerName}!",
            ],
            [(Persona.Merchant, Trigger.BossKill, Language.En)] =
            [
                "Nice kill on {BossName} in {MapName}, {PlayerName}! Hope the drops were good!",
                "{BossName} down in {MapName}—great hunt, {PlayerName}!",
                "Clean takedown of {BossName} in {MapName}, {PlayerName}!",
            ],
            [(Persona.Merchant, Trigger.NewPlayerJoin, Language.En)] =
            [
                "Welcome {PlayerName} to {MapName}! Keep your spare jewels safe in the vault.",
                "New in {MapName}, {PlayerName}? Check your potions before heading out!",
                "Greetings {PlayerName}! Wishing you great drops around {MapName}!",
            ],
            [(Persona.Merchant, Trigger.PkReaction, Language.En)] =
            [
                "Fierce fights in {MapName}—watch your potion count, {PlayerName}!",
                "Tough fight in {MapName}, {PlayerName}? Remember to repair your gear at an NPC!",
                "Lots of action in {MapName} today, stay sharp {PlayerName}!",
            ],
            [(Persona.Merchant, Trigger.MarketChatter, Language.En)] =
            [
                "Sorting my inventory in {MapName} before heading back out to hunt.",
                "Busy day in {MapName}—hope everyone gets lucky with jewel drops!",
                "Restocked potions at the NPC in {MapName}, ready for the next run!",
            ],

            // Veteran - VI
            [(Persona.Veteran, Trigger.ItemPlus15, Language.Vi)] =
            [
                "Lên {ItemName} +15 không dễ đâu, {PlayerName} chắc tay thật đấy!",
                "Xưa mình đập {ItemName} lên +15 xịt lên xịt xuống, {PlayerName} làm gọn gàng quá.",
                "Chúc mừng {PlayerName}, cầm {ItemName} +15 là đủ tự tin chinh chiến mọi map rồi.",
            ],
            [(Persona.Veteran, Trigger.BossKill, Language.Vi)] =
            [
                "Hạ {BossName} tại {MapName} chuẩn bài đấy {PlayerName}, canh đúng nhịp kỹ năng luôn.",
                "{BossName} ở {MapName} đánh rát lắm, {PlayerName} xử lý thế là rất có kinh nghiệm.",
                "Một pha dứt điểm {BossName} đẹp mắt ở {MapName} của {PlayerName}.",
            ],
            [(Persona.Veteran, Trigger.NewPlayerJoin, Language.Vi)] =
            [
                "Chào {PlayerName}, mới vào {MapName} cứ ưu tiên làm nhiệm vụ và giữ ngọc cẩn thận nhé.",
                "Kinh nghiệm ở {MapName} cho {PlayerName}: đừng vội nâng đồ sớm, tích tài nguyên trước đã.",
                "Chào mừng {PlayerName} tới {MapName}, cần hỏi bãi train hay cách cộng điểm cứ nhắn.",
            ],
            [(Persona.Veteran, Trigger.PkReaction, Language.Vi)] =
            [
                "PK ở {MapName} quan trọng nhất là giữ vị trí và timing combo, {PlayerName} đánh hay đấy.",
                "Nhìn pha giao tranh ở {MapName} của {PlayerName} lại nhớ thời công thành chiến năm xưa.",
                "Đánh ở {MapName} nhớ chú ý hồi phục và kháng hiệu ứng nha {PlayerName}.",
            ],
            [(Persona.Veteran, Trigger.MarketChatter, Language.Vi)] =
            [
                "Ở {MapName} dạo này nhiều tổ đội đi săn lắm, anh em nhớ giữ đội hình nhé.",
                "Trước khi rời {MapName} đi map cao, nhớ kiểm tra kỹ bình máu và độ bền đồ nhé.",
                "Cảnh ở {MapName} vẫn y như những ngày đầu chơi MU, nhìn lại thấy nhớ thật.",
            ],

            // Veteran - EN
            [(Persona.Veteran, Trigger.ItemPlus15, Language.En)] =
            [
                "Hitting +15 on {ItemName} takes nerves of steel. Solid work, {PlayerName}.",
                "Back in the day, +15 {ItemName} took me weeks—{PlayerName} made it look easy.",
                "Respect, {PlayerName}. With {ItemName} +15, you're ready for endgame.",
            ],
            [(Persona.Veteran, Trigger.BossKill, Language.En)] =
            [
                "Clean execution on {BossName} in {MapName}, {PlayerName}. Textbook positioning.",
                "{BossName} in {MapName} hits hard—well handled, {PlayerName}.",
                "Seasoned takedown of {BossName} in {MapName} by {PlayerName}.",
            ],
            [(Persona.Veteran, Trigger.NewPlayerJoin, Language.En)] =
            [
                "Welcome to {MapName}, {PlayerName}. Save your jewels early and learn the spawn timers.",
                "Tip for {PlayerName} in {MapName}: focus on steady leveling before chasing expensive gear.",
                "Good to see fresh blood in {MapName}, {PlayerName}. Ask if you need build advice.",
            ],
            [(Persona.Veteran, Trigger.PkReaction, Language.En)] =
            [
                "Good spacing in that {MapName} skirmish, {PlayerName}. Timing is everything.",
                "That {MapName} clash with {PlayerName} reminds me of old Castle Siege days.",
                "Watch your SD and pot timing in {MapName}, {PlayerName}—clean fight.",
            ],
            [(Persona.Veteran, Trigger.MarketChatter, Language.En)] =
            [
                "Check your gear durability at the NPC before leaving {MapName}.",
                "Lots of parties grouping up in {MapName} today—solid teamwork.",
                "Standing in {MapName} always brings back memories of classic MU runs.",
            ],

            // Grumpy - VI
            [(Persona.Grumpy, Trigger.ItemPlus15, Language.Vi)] =
            [
                "Hừ, {PlayerName} đập {ItemName} lên +15 phát ăn ngay à? Tôi xịt ba lần rồi đấy.",
                "Lại thêm một cây {ItemName} +15 nữa từ {PlayerName}... sao server ưu ái thế nhỉ?",
                "Chúc mừng {PlayerName} nhé, dù nhìn {ItemName} +15 cũng hơi ghen tị đấy.",
            ],
            [(Persona.Grumpy, Trigger.BossKill, Language.Vi)] =
            [
                "Tôi vừa chạy tới {MapName} thì {PlayerName} đã dọn xong {BossName} rồi, nhanh vừa thôi chứ!",
                "{BossName} ở {MapName} cũng bị {PlayerName} hốt mất rồi, chán chả buồn đi săn.",
                "Lần sau {PlayerName} đánh {BossName} ở {MapName} nhớ chừa phần cho người khác với.",
            ],
            [(Persona.Grumpy, Trigger.NewPlayerJoin, Language.Vi)] =
            [
                "Lại thêm người mới {PlayerName} ở {MapName} à? Đừng có KS bãi của tôi đấy nhé.",
                "Chào {PlayerName}, vào {MapName} thì đi gọn vào, đường đã chật rồi.",
                "{PlayerName} mới tới {MapName} thì tự đọc hướng dẫn đi, đừng hỏi nhiều quá.",
            ],
            [(Persona.Grumpy, Trigger.PkReaction, Language.Vi)] =
            [
                "Ồn ào quá, đánh nhau ở {MapName} thì ra góc khác mà đánh nhé {PlayerName}!",
                "Suốt ngày PK ở {MapName}, {PlayerName} không lo đi train đi à?",
                "Lại đỏ tên ở {MapName} nữa rồi kìa {PlayerName}, lát bị săn lại đừng kêu.",
            ],
            [(Persona.Grumpy, Trigger.MarketChatter, Language.Vi)] =
            [
                "Đứng ở {MapName} đông quá, ai xong việc thì ra bãi train đi chứ.",
                "Gió ở {MapName} hôm nay mát đấy, nhưng tôi chỉ muốn đi săn cho nhanh lên cấp.",
                "Nghỉ chân ở {MapName} một lát thôi, lát nữa lại phải cày tiếp rồi.",
            ],

            // Grumpy - EN
            [(Persona.Grumpy, Trigger.ItemPlus15, Language.En)] =
            [
                "Seriously, {PlayerName} got {ItemName} +15 already? My Goblin just eats jewels.",
                "Another +15 {ItemName} for {PlayerName}... must be nice having all the luck.",
                "Fine, congrats {PlayerName}. Don't wave that {ItemName} +15 in my face.",
            ],
            [(Persona.Grumpy, Trigger.BossKill, Language.En)] =
            [
                "I barely walked into {MapName} and {PlayerName} already melted {BossName}. Great.",
                "{PlayerName} took {BossName} in {MapName} again—leave some bosses for the rest of us.",
                "Of course {BossName} in {MapName} is dead before I even buff up. Nice, {PlayerName}.",
            ],
            [(Persona.Grumpy, Trigger.NewPlayerJoin, Language.En)] =
            [
                "Great, another newcomer {PlayerName} in {MapName}. Just don't steal my spot.",
                "Welcome {PlayerName}, try not to crowd the {MapName} bridge.",
                "New in {MapName}, {PlayerName}? Keep the chatter down, some of us are grinding.",
            ],
            [(Persona.Grumpy, Trigger.PkReaction, Language.En)] =
            [
                "Take your {MapName} duel somewhere else, {PlayerName}, you're blocking the path!",
                "All this PK noise in {MapName}... don't you folks ever level up, {PlayerName}?",
                "Keep swinging like that in {MapName}, {PlayerName}, and you'll regret the outlaw timer.",
            ],
            [(Persona.Grumpy, Trigger.MarketChatter, Language.En)] =
            [
                "Too crowded in {MapName} today—shouldn't you all be out grinding?",
                "Taking a quick break in {MapName}, then right back to leveling.",
                "Quit standing around in {MapName} and go clear a spot.",
            ],
        };
    }

    private sealed class BotRateLimitState
    {
        public DateTimeOffset? LastEmitUtc { get; set; }

        public Queue<DateTimeOffset> WindowTimestamps { get; } = new();
    }

    /// <summary>
    /// Optional context tokens used to personalize generated chat messages.
    /// </summary>
    /// <param name="PlayerName">Optional player name.</param>
    /// <param name="ItemName">Optional item name.</param>
    /// <param name="BossName">Optional boss name.</param>
    /// <param name="MapName">Optional map name.</param>
    public sealed record ChatContext(
        string? PlayerName = null,
        string? ItemName = null,
        string? BossName = null,
        string? MapName = null)
    {
        /// <summary>
        /// Gets an empty context instance.
        /// </summary>
        public static ChatContext Empty { get; } = new();
    }

    /// <summary>
    /// Configuration options for <see cref="OfflineSmartBotChatEngine"/>.
    /// </summary>
    public sealed record Options
    {
        /// <summary>
        /// Gets a value indicating whether the engine starts enabled.
        /// </summary>
        public bool EnabledByDefault { get; init; } = false;

        /// <summary>
        /// Gets the minimum interval between consecutive messages from the same bot.
        /// </summary>
        public TimeSpan PerBotCooldown { get; init; } = TimeSpan.FromSeconds(15);

        /// <summary>
        /// Gets the maximum number of messages a single bot can emit within <see cref="PerBotWindow"/>.
        /// </summary>
        public int MaxMessagesPerBotPerWindow { get; init; } = 3;

        /// <summary>
        /// Gets the sliding window duration for <see cref="MaxMessagesPerBotPerWindow"/>.
        /// </summary>
        public TimeSpan PerBotWindow { get; init; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Gets the minimum interval between consecutive messages across all bots.
        /// </summary>
        public TimeSpan GlobalCooldown { get; init; } = TimeSpan.FromSeconds(3);

        /// <summary>
        /// Gets the maximum number of messages across all bots within <see cref="GlobalWindow"/>.
        /// </summary>
        public int MaxGlobalMessagesPerWindow { get; init; } = 10;

        /// <summary>
        /// Gets the sliding window duration for <see cref="MaxGlobalMessagesPerWindow"/>.
        /// </summary>
        public TimeSpan GlobalWindow { get; init; } = TimeSpan.FromMinutes(1);

        internal Options Validate()
        {
            if (this.PerBotCooldown < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(this.PerBotCooldown), "Cooldown cannot be negative.");
            }

            if (this.GlobalCooldown < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(this.GlobalCooldown), "Cooldown cannot be negative.");
            }

            if (this.PerBotWindow < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(this.PerBotWindow), "Window cannot be negative.");
            }

            if (this.GlobalWindow < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(this.GlobalWindow), "Window cannot be negative.");
            }

            if (this.MaxMessagesPerBotPerWindow < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(this.MaxMessagesPerBotPerWindow), "Window limit must be at least 1.");
            }

            if (this.MaxGlobalMessagesPerWindow < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(this.MaxGlobalMessagesPerWindow), "Window limit must be at least 1.");
            }

            return this;
        }
    }

    /// <summary>
    /// Result of a chat generation attempt.
    /// </summary>
    /// <param name="Emitted">Whether a chat message was emitted.</param>
    /// <param name="Message">The generated message, or empty when suppressed.</param>
    /// <param name="Persona">The requested persona.</param>
    /// <param name="Trigger">The requested trigger.</param>
    /// <param name="Language">The requested language.</param>
    /// <param name="SuppressionReason">The reason for suppression, or <see cref="SuppressionReason.None"/>.</param>
    public sealed record ChatResult(
        bool Emitted,
        string Message,
        Persona Persona,
        Trigger Trigger,
        Language Language,
        SuppressionReason SuppressionReason)
    {
        internal static ChatResult Suppressed(
            Persona persona,
            Trigger trigger,
            Language language,
            SuppressionReason reason)
            => new(false, string.Empty, persona, trigger, language, reason);
    }
}
