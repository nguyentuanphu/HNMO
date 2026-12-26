// <copyright file="BannedWordsConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BannedWords;

/// <summary>
/// Configuration for <see cref="BannedWordsPlugIn"/> (active by default).
/// </summary>
public sealed class BannedWordsConfiguration
{
    /// <summary>
    /// Gets the default reserved English terms evaluated with <see cref="BannedWordMatchMode.Substring"/>.
    /// </summary>
    public static readonly string[] DefaultEnglishReservedSubstringWords =
    [
        "administrator",
        "gamemaster",
        "moderator",
        "developer",
        "henryn",
        "hnmo",
        "official",
    ];

    /// <summary>
    /// Gets the default reserved English terms evaluated with <see cref="BannedWordMatchMode.WholeOrPrefix"/>.
    /// </summary>
    public static readonly string[] DefaultEnglishReservedWholeOrPrefixWords =
    [
        "gm",
        "mod",
        "dev",
        "sys",
        "host",
        "admin",
        "staff",
        "owner",
        "server",
        "system",
        "support",
    ];

    /// <summary>
    /// Gets the default reserved Vietnamese terms evaluated with <see cref="BannedWordMatchMode.Substring"/>.
    /// </summary>
    public static readonly string[] DefaultVietnameseReservedSubstringWords =
    [
        "quantrivien",
        "nhanvien",
    ];

    /// <summary>
    /// Gets the default reserved Vietnamese terms evaluated with <see cref="BannedWordMatchMode.WholeOrPrefix"/>.
    /// </summary>
    public static readonly string[] DefaultVietnameseReservedWholeOrPrefixWords =
    [
        "hotro",
        "quantri",
    ];

    /// <summary>
    /// Gets the starter English banned words and phrases (evaluated in chat and names).
    /// </summary>
    public static readonly string[] DefaultEnglishWords =
    [
        "fuck",
        "fucking",
        "fucker",
        "shit",
        "bitch",
        "cunt",
        "dick",
        "pussy",
        "asshole",
        "bastard",
        "motherfucker",
        "nigger",
        "retard",
        "whore",
        "slut",
    ];

    /// <summary>
    /// Gets the starter Vietnamese banned words, accented profanity, and unaccented slang (evaluated in chat and names).
    /// </summary>
    public static readonly string[] DefaultVietnameseWords =
    [
        "địt",
        "địt mẹ",
        "đụ",
        "đụ má",
        "đéo",
        "cặc",
        "lồn",
        "buồi",
        "đĩ",
        "óc chó",
        "mẹ mày",
        "con mẹ mày",
        "thằng chó",
        "chó chết",
        "súc vật",
        "đm",
        "dm",
        "đmm",
        "dmm",
        "đcm",
        "dcm",
        "đcmm",
        "dcmm",
        "vcl",
        "vkl",
        "clm",
        "cmm",
        "đkm",
        "dkm",
    ];

    /// <summary>
    /// Gets the starter English reserved staff and system words (enforced on names only, never in chat).
    /// </summary>
    public static readonly string[] DefaultEnglishReservedWords =
    [
        .. DefaultEnglishReservedSubstringWords,
        .. DefaultEnglishReservedWholeOrPrefixWords,
    ];

    /// <summary>
    /// Gets the starter Vietnamese reserved staff and system words (enforced on names only, never in chat).
    /// </summary>
    public static readonly string[] DefaultVietnameseReservedWords =
    [
        .. DefaultVietnameseReservedSubstringWords,
        .. DefaultVietnameseReservedWholeOrPrefixWords,
    ];

    private static readonly HashSet<string> ShortProfanitySubstringDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        "dkm",
        "đkm",
        "vcl",
        "vkl",
        "dcm",
        "đcm",
    };

    private static readonly IReadOnlyDictionary<string, BannedWordMatchMode> DefaultMatchModeLookup = BuildDefaultMatchModes();

    private Dictionary<string, BannedWordMatchMode> _wordMatchModes = CreateDefaultWordMatchModes();

    /// <summary>
    /// Gets or sets the English banned words and phrases (evaluated in chat and names).
    /// </summary>
    public List<string> EnglishWords { get; set; } = [.. DefaultEnglishWords];

    /// <summary>
    /// Gets or sets the Vietnamese banned words and phrases (evaluated in chat and names).
    /// </summary>
    public List<string> VietnameseWords { get; set; } = [.. DefaultVietnameseWords];

    /// <summary>
    /// Gets or sets the English reserved staff and system words enforced on character, guild, and account names only (never filtered in chat).
    /// </summary>
    public List<string> ReservedEnglishWords { get; set; } = [.. DefaultEnglishReservedWords];

    /// <summary>
    /// Gets or sets the Vietnamese reserved staff and system words enforced on character, guild, and account names only (never filtered in chat).
    /// </summary>
    public List<string> ReservedVietnameseWords { get; set; } = [.. DefaultVietnameseReservedWords];

    /// <summary>
    /// Gets or sets per-entry match modes for name evaluation (<see cref="BannedWordMatchMode.Substring"/> or <see cref="BannedWordMatchMode.WholeOrPrefix"/>).
    /// Stored alongside word lists for backward-compatible JSON deserialization.
    /// </summary>
    public Dictionary<string, BannedWordMatchMode> WordMatchModes
    {
        get => this._wordMatchModes;
        set => this._wordMatchModes = value is null
            ? CreateDefaultWordMatchModes()
            : new Dictionary<string, BannedWordMatchMode>(value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the one-time 1.0.8 reserved-words migration has completed for this configuration.
    /// </summary>
    public bool Migrated { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the host has dismissed the one-time post-migration notice.
    /// </summary>
    // The panel remembers here that its notice was read.
    [System.ComponentModel.Browsable(false)]
    public bool MigrationNoticeDismissed { get; set; } = true;

    /// <summary>
    /// Gets or sets how matching chat messages are handled (<see cref="BannedWordChatAction.Censor"/> or <see cref="BannedWordChatAction.Block"/>).
    /// </summary>
    public BannedWordChatAction ChatAction { get; set; } = BannedWordChatAction.Censor;

    /// <summary>
    /// Gets or sets a value indicating whether chat messages (normal, whisper, party, guild, alliance, gens, /post, /world) are filtered.
    /// </summary>
    public bool FilterChat { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether new character names are checked on creation.
    /// </summary>
    public bool FilterCharacterNames { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether new guild names are checked on creation.
    /// </summary>
    public bool FilterGuildNames { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Vietnamese diacritics are stripped during comparison.
    /// Keep <c>false</c> to avoid flagging everyday words like <c>các</c> or <c>lớn</c>.
    /// </summary>
    public bool IgnoreVietnameseDiacritics { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether CamelCase/digit tokens and substrings of length 4+ are checked inside character and guild names.
    /// </summary>
    public bool CheckNameSubstrings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Game Masters bypass the chat and name filter.
    /// </summary>
    public bool ExemptGameMasters { get; set; } = true;

    /// <summary>
    /// Creates a mutable copy of the default per-entry match mode table.
    /// </summary>
    /// <returns>The default per-entry match mode dictionary.</returns>
    public static Dictionary<string, BannedWordMatchMode> CreateDefaultWordMatchModes()
        => new(DefaultMatchModeLookup, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the effective <see cref="BannedWordMatchMode"/> for a configured entry.
    /// </summary>
    /// <param name="rawEntry">The raw entry text.</param>
    /// <param name="foldedKey">The folded alphanumeric key of the entry.</param>
    /// <returns>The resolved match mode.</returns>
    public BannedWordMatchMode ResolveMatchMode(string rawEntry, string? foldedKey = null)
    {
        var trimmed = (rawEntry ?? string.Empty).Trim();
        var folded = foldedKey ?? BannedWordsEngine.FoldTermForKey(trimmed);

        if (this.WordMatchModes is { Count: > 0 } modes)
        {
            if (trimmed.Length > 0 && modes.TryGetValue(trimmed, out var direct))
            {
                return direct;
            }

            if (folded.Length > 0 && modes.TryGetValue(folded, out var foldedMatch))
            {
                return foldedMatch;
            }
        }

        if (trimmed.Length > 0 && DefaultMatchModeLookup.TryGetValue(trimmed, out var defaultDirect))
        {
            return defaultDirect;
        }

        if (folded.Length > 0 && DefaultMatchModeLookup.TryGetValue(folded, out var defaultFolded))
        {
            return defaultFolded;
        }

        if (folded.Length > 0 && folded.Length < BannedWordsEngine.MinimumSubstringTermLength && !ShortProfanitySubstringDefaults.Contains(folded))
        {
            return BannedWordMatchMode.WholeOrPrefix;
        }

        return this.CheckNameSubstrings ? BannedWordMatchMode.Substring : BannedWordMatchMode.WholeOrPrefix;
    }

    private static IReadOnlyDictionary<string, BannedWordMatchMode> BuildDefaultMatchModes()
    {
        var map = new Dictionary<string, BannedWordMatchMode>(StringComparer.OrdinalIgnoreCase);

        foreach (var word in DefaultEnglishWords
            .Concat(DefaultVietnameseWords)
            .Concat(DefaultEnglishReservedWords)
            .Concat(DefaultVietnameseReservedWords))
        {
            if (DefaultEnglishReservedWholeOrPrefixWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                || DefaultVietnameseReservedWholeOrPrefixWords.Contains(word, StringComparer.OrdinalIgnoreCase))
            {
                map[word] = BannedWordMatchMode.WholeOrPrefix;
                continue;
            }

            if (DefaultEnglishReservedSubstringWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                || DefaultVietnameseReservedSubstringWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                || ShortProfanitySubstringDefaults.Contains(word))
            {
                map[word] = BannedWordMatchMode.Substring;
                continue;
            }

            var compactLength = word.Count(char.IsLetterOrDigit);
            map[word] = compactLength < 4 ? BannedWordMatchMode.WholeOrPrefix : BannedWordMatchMode.Substring;
        }

        return map;
    }
}
