// <copyright file="AiGmQaResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AiGm;

using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supported languages for AI GM Q&amp;A responses.
/// </summary>
public enum AiGmLanguage
{
    /// <summary>English.</summary>
    English,

    /// <summary>Vietnamese.</summary>
    Vietnamese,
}

/// <summary>
/// Supported Q&amp;A topics grounded in live server configuration.
/// </summary>
public enum AiGmTopic
{
    /// <summary>Assistant is disabled by Hub switch or host toggle.</summary>
    Disabled,

    /// <summary>Experience and master experience rates.</summary>
    ExpRate,

    /// <summary>Reset level, Zen cost, points, and stat clearing.</summary>
    Reset,

    /// <summary>Item drop and jewel upgrade rates.</summary>
    DropAndJewels,

    /// <summary>Cash Shop status and currencies.</summary>
    CashShop,

    /// <summary>Elf Skill Orbs (Group 12) and merchant NPC locations.</summary>
    ElfSkillOrbsAndMerchants,

    /// <summary>Question outside live configuration scope.</summary>
    Unknown,
}

/// <summary>
/// Result of resolving a player question through <see cref="AiGmQaResolver"/>.
/// </summary>
public sealed record AiGmQaResult
{
    /// <summary>Gets a value indicating whether the AI GM Assistant was enabled.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>Gets the classified topic.</summary>
    public AiGmTopic Topic { get; init; }

    /// <summary>Gets the response language.</summary>
    public AiGmLanguage Language { get; init; }

    /// <summary>Gets the final answer text.</summary>
    public string Answer { get; init; } = string.Empty;

    /// <summary>Gets the deterministic fact-grounded built-in answer (never mutated by LLM hooks).</summary>
    public string GroundedFactAnswer { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether an optional Hub Pro LLM advisory hook was used.</summary>
    public bool UsedProLlm { get; init; }

    /// <summary>Gets a value indicating whether <see cref="Answer"/> is advisory LLM phrasing.</summary>
    public bool IsAdvisory { get; init; }
}

/// <summary>
/// Deterministic, zero-hallucination AI GM Q&amp;A resolver grounded strictly in <see cref="LiveConfigFactSnapshot"/>.
/// Supports English and Vietnamese, fail-closed gating via <see cref="AiGmAssistantPolicy"/>,
/// and optional advisory-only <see cref="IHubProLlmAdvisoryHook"/> enrichment.
/// </summary>
public sealed class AiGmQaResolver
{
    private static readonly string[] VietnameseIndicators =
    [
        "tỉ lệ", "ti le", "kinh nghiệm", "kinh nghiem", "ngọc", "ngoc", "bán", "ban ",
        "ở đâu", "o dau", "mua", "cấp", "cap ", "tẩy điểm", "tay diem", "cửa hàng", "cua hang",
        "tiên nữ", "tien nu", "bắn băng", "ban bang", "triệu hồi", "trieu hoi", "ngũ tiễn",
        "bao nhiêu", "bao nhieu", "nhóm 12", "nhom 12", "tọa độ", "toa do", "rơi đồ", "roi do",
        "tâm linh", "tam linh", "sinh mệnh", "sinh menh", "máy chủ", "may chu", "tiền tệ", "tien te",
    ];

    private static readonly string[] ElfOrbKeywords =
    [
        "orb", "skill orb", "group 12", "elf", "fairy elf", "ngọc skill", "ngoc skill",
        "nhóm 12", "nhom 12", "tiên nữ", "tien nu", "bắn băng", "ban bang", "ngũ tiễn",
        "ngu tien", "triệu hồi", "trieu hoi", "ice arrow", "multi-shot", "summon",
    ];

    private static readonly string[] MerchantKeywords =
    [
        "merchant", "npc", "vendor", "where to buy", "coords", "coordinates", "location",
        "bán đồ", "ban do", "mua ở đâu", "mua o dau", "tọa độ", "toa do", "shop npc",
    ];

    private static readonly string[] CashShopKeywords =
    [
        "cash shop", "cashshop", "wcoin", "w coin", "goblin point", "in-game shop",
        "cửa hàng", "cua hang", "shop x", "x shop", "x-shop", "tiền tệ", "tien te",
    ];

    private static readonly string[] ResetKeywords =
    [
        "reset", "resets", "tẩy điểm", "tay diem", "cấp reset", "cap reset",
        "zen reset", "reset level", "reset cost", "points per reset",
    ];

    private static readonly string[] DropAndJewelKeywords =
    [
        "drop", "jewel", "soul", "life", "bless", "rơi đồ", "roi do", "tỉ lệ rơi", "ti le roi",
        "ngọc", "ngoc", "tâm linh", "tam linh", "sinh mệnh", "sinh menh", "tỉ lệ đập", "ti le dap",
    ];

    private static readonly string[] ExpKeywords =
    [
        "exp", "experience", "kinh nghiệm", "kinh nghiem", "master exp", "level rate",
    ];

    private readonly AiGmAssistantPolicy _policy;
    private readonly IHubProLlmAdvisoryHook? _advisoryHook;

    /// <summary>
    /// Initializes a new instance of the <see cref="AiGmQaResolver"/> class.
    /// </summary>
    /// <param name="policy">Fail-closed policy (defaults to <see cref="AiGmAssistantPolicy.Default"/>, which is OFF).</param>
    /// <param name="advisoryHook">Optional advisory-only Hub Pro LLM hook.</param>
    public AiGmQaResolver(AiGmAssistantPolicy? policy = null, IHubProLlmAdvisoryHook? advisoryHook = null)
    {
        this._policy = policy ?? AiGmAssistantPolicy.Default;
        this._advisoryHook = advisoryHook;
    }

    /// <summary>
    /// Resolves a player question synchronously using only the built-in grounded FAQ resolver.
    /// </summary>
    /// <param name="question">The player's question.</param>
    /// <param name="snapshot">The authoritative live server configuration snapshot.</param>
    /// <param name="language">Optional explicit language override.</param>
    /// <returns>A grounded <see cref="AiGmQaResult"/>.</returns>
    public AiGmQaResult ResolveBuiltIn(
        string? question,
        LiveConfigFactSnapshot? snapshot,
        AiGmLanguage? language = null)
    {
        var resolvedLanguage = language ?? DetectLanguage(question);

        if (!this._policy.EffectiveEnabled)
        {
            var disabledMessage = resolvedLanguage == AiGmLanguage.Vietnamese
                ? "Trợ lý AI GM hiện đang tắt theo cấu hình máy chủ."
                : "The AI GM Assistant is currently disabled by server policy.";

            return new AiGmQaResult
            {
                IsEnabled = false,
                Topic = AiGmTopic.Disabled,
                Language = resolvedLanguage,
                Answer = disabledMessage,
                GroundedFactAnswer = disabledMessage,
                UsedProLlm = false,
                IsAdvisory = false,
            };
        }

        var (topic, answer) = BuildGroundedAnswer(question ?? string.Empty, snapshot, resolvedLanguage);

        return new AiGmQaResult
        {
            IsEnabled = true,
            Topic = topic,
            Language = resolvedLanguage,
            Answer = answer,
            GroundedFactAnswer = answer,
            UsedProLlm = false,
            IsAdvisory = false,
        };
    }

    /// <summary>
    /// Resolves a player question asynchronously, optionally invoking <see cref="IHubProLlmAdvisoryHook"/>
    /// for advisory-only phrasing refinement when enabled.
    /// </summary>
    /// <param name="question">The player's question.</param>
    /// <param name="snapshot">The authoritative live server configuration snapshot.</param>
    /// <param name="language">Optional explicit language override.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A grounded <see cref="AiGmQaResult"/>.</returns>
    public async Task<AiGmQaResult> ResolveAsync(
        string? question,
        LiveConfigFactSnapshot? snapshot,
        AiGmLanguage? language = null,
        CancellationToken cancellationToken = default)
    {
        var builtIn = this.ResolveBuiltIn(question, snapshot, language);
        if (!builtIn.IsEnabled || this._advisoryHook is null || snapshot is null || builtIn.Topic == AiGmTopic.Unknown)
        {
            return builtIn;
        }

        try
        {
            var request = new AiGmAdvisoryRequest(
                question ?? string.Empty,
                builtIn.Language,
                builtIn.Topic,
                snapshot,
                builtIn.GroundedFactAnswer);

            var advisory = await this._advisoryHook.TryRefineAsync(request, cancellationToken).ConfigureAwait(false);
            if (advisory is { UsedProLlm: true } && !string.IsNullOrWhiteSpace(advisory.AdvisoryAnswer))
            {
                return builtIn with
                {
                    Answer = advisory.AdvisoryAnswer.Trim(),
                    UsedProLlm = true,
                    IsAdvisory = true,
                };
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Advisory hook failures must never break grounded FAQ answers.
        }

        return builtIn;
    }

    private static AiGmLanguage DetectLanguage(string? question)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return AiGmLanguage.English;
        }

        foreach (var ch in question)
        {
            if (ch > 127)
            {
                return AiGmLanguage.Vietnamese;
            }
        }

        var lower = question.ToLowerInvariant();
        return VietnameseIndicators.Any(token => lower.Contains(token, StringComparison.Ordinal))
            ? AiGmLanguage.Vietnamese
            : AiGmLanguage.English;
    }

    private static (AiGmTopic Topic, string Answer) BuildGroundedAnswer(
        string question,
        LiveConfigFactSnapshot? snapshot,
        AiGmLanguage language)
    {
        if (snapshot is null)
        {
            return (AiGmTopic.Unknown, FormatUnknownFallback(language));
        }

        var lower = question.Trim().ToLowerInvariant();

        if (ContainsAny(lower, ElfOrbKeywords) || ContainsAny(lower, MerchantKeywords))
        {
            return (AiGmTopic.ElfSkillOrbsAndMerchants, FormatMerchantAnswer(lower, snapshot, language));
        }

        if (ContainsAny(lower, CashShopKeywords))
        {
            return (AiGmTopic.CashShop, FormatCashShopAnswer(snapshot.CashShop, language));
        }

        if (ContainsAny(lower, ResetKeywords))
        {
            return (AiGmTopic.Reset, FormatResetAnswer(snapshot.Reset, language));
        }

        if (ContainsAny(lower, DropAndJewelKeywords))
        {
            return (AiGmTopic.DropAndJewels, FormatDropAndJewelAnswer(snapshot.DropAndJewels, language));
        }

        if (ContainsAny(lower, ExpKeywords))
        {
            return (AiGmTopic.ExpRate, FormatExpAnswer(snapshot, language));
        }

        return (AiGmTopic.Unknown, FormatUnknownFallback(language));
    }

    private static bool ContainsAny(string text, string[] keywords)
        => keywords.Any(keyword => text.Contains(keyword, StringComparison.Ordinal));

    private static string FormatExpAnswer(LiveConfigFactSnapshot snapshot, AiGmLanguage language)
    {
        var culture = language == AiGmLanguage.Vietnamese
            ? CultureInfo.GetCultureInfo("vi")
            : CultureInfo.GetCultureInfo("en");
        var exp = snapshot.ExperienceRate.ToString("0.##", culture);
        var masterExp = snapshot.MasterExperienceRate.ToString("0.##", culture);

        return language == AiGmLanguage.Vietnamese
            ? $"Tỉ lệ EXP hiện tại là {exp}x (Master EXP: {masterExp}x), cấp tối đa {snapshot.MaximumLevel} (Master: {snapshot.MaximumMasterLevel})."
            : $"Current EXP rate is {exp}x (Master EXP: {masterExp}x), max level {snapshot.MaximumLevel} (Master: {snapshot.MaximumMasterLevel}).";
    }

    private static string FormatResetAnswer(ResetFactSnapshot? reset, AiGmLanguage language)
    {
        if (reset is null || !reset.IsEnabled)
        {
            return language == AiGmLanguage.Vietnamese
                ? "Hệ thống Reset hiện chưa bật hoặc chưa được cấu hình trên máy chủ này."
                : "The Reset system is currently disabled or not configured on this server.";
        }

        var culture = language == AiGmLanguage.Vietnamese
            ? CultureInfo.GetCultureInfo("vi")
            : CultureInfo.GetCultureInfo("en");
        var zen = reset.RequiredZen.ToString("N0", culture);
        var points = reset.PointsPerReset.ToString("N0", culture);

        if (language == AiGmLanguage.Vietnamese)
        {
            var zenMode = reset.MultiplyZenByResetCount ? " (nhân theo số lần reset)" : string.Empty;
            var pointsMode = reset.MultiplyPointsByResetCount ? " (nhân theo số lần reset)" : string.Empty;
            var clearStats = reset.ClearStats ? "có tẩy điểm gốc" : "giữ nguyên điểm gốc";
            return $"Cần cấp {reset.RequiredLevel} để Reset; phí {zen} Zen{zenMode}; nhận {points} điểm{pointsMode}; {clearStats}.";
        }

        var enZenMode = reset.MultiplyZenByResetCount ? " (multiplied by reset count)" : string.Empty;
        var enPointsMode = reset.MultiplyPointsByResetCount ? " (multiplied by reset count)" : string.Empty;
        var enClearStats = reset.ClearStats ? "stats are cleared" : "stats are kept";
        return $"Reset requires level {reset.RequiredLevel}, costs {zen} Zen{enZenMode}, grants {points} points{enPointsMode}, and {enClearStats}.";
    }

    private static string FormatDropAndJewelAnswer(DropAndJewelFactSnapshot? drops, AiGmLanguage language)
    {
        if (drops is null)
        {
            return language == AiGmLanguage.Vietnamese
                ? "Chưa có thông số tỉ lệ rơi đồ hoặc ngọc tùy chỉnh được cấu hình; máy chủ dùng mặc định."
                : "No custom drop or jewel upgrade rates are configured; the server uses default settings.";
        }

        var parts = new List<string>();
        var culture = language == AiGmLanguage.Vietnamese
            ? CultureInfo.GetCultureInfo("vi")
            : CultureInfo.GetCultureInfo("en");

        if (drops.BaseItemDropChance is { } baseDrop)
        {
            var pct = (baseDrop * 100.0).ToString("0.##", culture);
            parts.Add(language == AiGmLanguage.Vietnamese
                ? $"Tỉ lệ rơi đồ cơ bản: {pct}%"
                : $"Base item drop rate: {pct}%");
        }

        if (drops.JewelDropChance is { } jewelDrop)
        {
            var pct = (jewelDrop * 100.0).ToString("0.##", culture);
            parts.Add(language == AiGmLanguage.Vietnamese
                ? $"Tỉ lệ rơi ngọc: {pct}%"
                : $"Jewel drop rate: {pct}%");
        }

        if (drops.OverrideSoulRates && drops.SoulSuccessRatePercent is { } soulRate)
        {
            var luck = drops.SoulLuckBonusPercent ?? 0;
            parts.Add(language == AiGmLanguage.Vietnamese
                ? $"Jewel of Soul: {soulRate}% (+{luck}% nếu có Luck)"
                : $"Jewel of Soul: {soulRate}% (+{luck}% with Luck)");
        }

        if (drops.OverrideLifeRate && drops.LifeSuccessRatePercent is { } lifeRate)
        {
            parts.Add(language == AiGmLanguage.Vietnamese
                ? $"Jewel of Life: {lifeRate}%"
                : $"Jewel of Life: {lifeRate}%");
        }

        if (drops.RateTuningEnabled && drops.MaxLifeOptionLevel is { } maxLife)
        {
            parts.Add(language == AiGmLanguage.Vietnamese
                ? $"Giới hạn option Life: +{maxLife * 4}"
                : $"Max Life option: +{maxLife * 4}");
        }

        if (parts.Count == 0)
        {
            return language == AiGmLanguage.Vietnamese
                ? "Chưa có thông số tỉ lệ rơi đồ hoặc ngọc tùy chỉnh được cấu hình."
                : "No custom drop or jewel upgrade rates are configured.";
        }

        return string.Join("; ", parts) + ".";
    }

    private static string FormatCashShopAnswer(CashShopFactSnapshot cashShop, AiGmLanguage language)
    {
        if (!cashShop.IsEnabled)
        {
            return language == AiGmLanguage.Vietnamese
                ? "Cash Shop hiện đang tắt trên máy chủ này."
                : "Cash Shop is currently disabled on this server.";
        }

        var currencies = cashShop.CurrencyNames.Count > 0
            ? string.Join(", ", cashShop.CurrencyNames)
            : (language == AiGmLanguage.Vietnamese ? "chưa có tiền tệ gói bán" : "no package currencies configured");

        return language == AiGmLanguage.Vietnamese
            ? $"Cash Shop đang mở ({cashShop.PackageCount} gói), tiền tệ: {currencies}."
            : $"Cash Shop is enabled ({cashShop.PackageCount} packages), currencies: {currencies}.";
    }

    private static string FormatMerchantAnswer(string lowerQuestion, LiveConfigFactSnapshot snapshot, AiGmLanguage language)
    {
        var askingElfOrbs = ContainsAny(lowerQuestion, ElfOrbKeywords);
        var merchants = askingElfOrbs
            ? snapshot.Merchants.Where(m => m.ElfSkillOrbs.Count > 0).ToList()
            : snapshot.Merchants.ToList();

        if (merchants.Count == 0)
        {
            if (askingElfOrbs)
            {
                return language == AiGmLanguage.Vietnamese
                    ? "Hiện không có NPC bán hàng nào đang bán Ngọc Kỹ Năng Tiên Nữ (Nhóm 12) trong cấu hình máy chủ."
                    : "No active merchant NPC is currently configured to sell Elf Skill Orbs (Group 12).";
            }

            return language == AiGmLanguage.Vietnamese
                ? "Hiện không có NPC bán hàng nào được cấu hình trên máy chủ."
                : "No active merchant NPCs are configured on this server.";
        }

        var entries = merchants.Select(m =>
        {
            var npcName = language == AiGmLanguage.Vietnamese && !string.IsNullOrWhiteSpace(m.NpcNameVi) ? m.NpcNameVi : m.NpcNameEn;
            var mapName = language == AiGmLanguage.Vietnamese && !string.IsNullOrWhiteSpace(m.MapNameVi) ? m.MapNameVi : m.MapNameEn;
            var relevantItems = askingElfOrbs ? m.ElfSkillOrbs : m.Items.Take(5).ToList();
            var itemNames = string.Join(", ", relevantItems.Select(i =>
                language == AiGmLanguage.Vietnamese && !string.IsNullOrWhiteSpace(i.NameVi) ? i.NameVi : i.NameEn));

            return language == AiGmLanguage.Vietnamese
                ? $"{npcName} tại {mapName} ({m.X}, {m.Y}) [{itemNames}]"
                : $"{npcName} in {mapName} ({m.X}, {m.Y}) [{itemNames}]";
        });

        var prefix = askingElfOrbs
            ? (language == AiGmLanguage.Vietnamese ? "Ngọc Kỹ Năng Tiên Nữ (Nhóm 12) bán tại: " : "Elf Skill Orbs (Group 12) are sold by: ")
            : (language == AiGmLanguage.Vietnamese ? "NPC bán hàng đang hoạt động: " : "Active merchant NPCs: ");

        return prefix + string.Join("; ", entries) + ".";
    }

    private static string FormatUnknownFallback(AiGmLanguage language)
    {
        return language == AiGmLanguage.Vietnamese
            ? "Tôi không có thông số cấu hình trực tiếp cho câu hỏi này. Vui lòng liên hệ chủ phòng (host) hoặc admin để được hỗ trợ."
            : "I don't have a live server setting for that question. Please contact the server host or admin for details.";
    }
}
