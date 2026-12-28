// <copyright file="HnmoBannedWordsFilterConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="HnmoBannedWordsFilterPlugIn"/>.</summary>
public class HnmoBannedWordsFilterConfiguration
{
    /// <summary>Gets or sets the English banned words and phrases (evaluated in chat and names).</summary>
    public List<string> EnglishWords { get; set; } =
    [
        "fuck", "fucking", "fucker", "shit", "bitch", "cunt", "dick", "pussy",
        "asshole", "bastard", "motherfucker", "nigger", "retard", "whore", "slut",
    ];

    /// <summary>Gets or sets the Vietnamese banned words and phrases (evaluated in chat and names).</summary>
    public List<string> VietnameseWords { get; set; } =
    [
        "địt", "địt mẹ", "đụ", "đụ má", "đéo", "cặc", "lồn", "buồi", "đĩ",
        "óc chó", "mẹ mày", "con mẹ mày", "thằng chó", "chó chết", "súc vật",
        "đm", "dm", "đmm", "dmm", "đcm", "dcm", "đcmm", "dcmm", "vcl", "vkl",
        "clm", "cmm", "đkm", "dkm",
    ];

    /// <summary>Gets or sets the English reserved staff/system words (enforced on names only, never filtered in chat).</summary>
    public List<string> ReservedEnglishWords { get; set; } =
    [
        "administrator", "gamemaster", "moderator", "developer", "henryn", "hnmo",
        "official", "gm", "mod", "dev", "sys", "host", "admin", "staff",
        "owner", "server", "system", "support",
    ];

    /// <summary>Gets or sets the Vietnamese reserved staff/system words (enforced on names only, never filtered in chat).</summary>
    public List<string> ReservedVietnameseWords { get; set; } =
    [
        "quantrivien", "nhanvien", "hotro", "quantri",
    ];

    /// <summary>Gets or sets per-word match modes (<c>Substring</c> or <c>WholeOrPrefix</c>).</summary>
    public Dictionary<string, string> WordMatchModes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fuck"] = "Substring",
        ["fucking"] = "Substring",
        ["fucker"] = "Substring",
        ["shit"] = "Substring",
        ["bitch"] = "Substring",
        ["cunt"] = "Substring",
        ["dick"] = "Substring",
        ["pussy"] = "Substring",
        ["asshole"] = "Substring",
        ["bastard"] = "Substring",
        ["motherfucker"] = "Substring",
        ["nigger"] = "Substring",
        ["retard"] = "Substring",
        ["whore"] = "Substring",
        ["slut"] = "Substring",
        ["địt"] = "WholeOrPrefix",
        ["địt mẹ"] = "Substring",
        ["đụ"] = "WholeOrPrefix",
        ["đụ má"] = "Substring",
        ["đéo"] = "WholeOrPrefix",
        ["cặc"] = "WholeOrPrefix",
        ["lồn"] = "WholeOrPrefix",
        ["buồi"] = "Substring",
        ["đĩ"] = "WholeOrPrefix",
        ["óc chó"] = "Substring",
        ["mẹ mày"] = "Substring",
        ["con mẹ mày"] = "Substring",
        ["thằng chó"] = "Substring",
        ["chó chết"] = "Substring",
        ["súc vật"] = "Substring",
        ["đm"] = "WholeOrPrefix",
        ["dm"] = "WholeOrPrefix",
        ["đmm"] = "WholeOrPrefix",
        ["dmm"] = "WholeOrPrefix",
        ["đcm"] = "Substring",
        ["dcm"] = "Substring",
        ["đcmm"] = "Substring",
        ["dcmm"] = "Substring",
        ["vcl"] = "Substring",
        ["vkl"] = "Substring",
        ["clm"] = "WholeOrPrefix",
        ["cmm"] = "WholeOrPrefix",
        ["đkm"] = "Substring",
        ["dkm"] = "Substring",
        ["administrator"] = "Substring",
        ["gamemaster"] = "Substring",
        ["moderator"] = "Substring",
        ["developer"] = "Substring",
        ["henryn"] = "Substring",
        ["hnmo"] = "Substring",
        ["official"] = "Substring",
        ["gm"] = "WholeOrPrefix",
        ["mod"] = "WholeOrPrefix",
        ["dev"] = "WholeOrPrefix",
        ["sys"] = "WholeOrPrefix",
        ["host"] = "WholeOrPrefix",
        ["admin"] = "WholeOrPrefix",
        ["staff"] = "WholeOrPrefix",
        ["owner"] = "WholeOrPrefix",
        ["server"] = "WholeOrPrefix",
        ["system"] = "WholeOrPrefix",
        ["support"] = "WholeOrPrefix",
        ["quantrivien"] = "Substring",
        ["nhanvien"] = "Substring",
        ["hotro"] = "WholeOrPrefix",
        ["quantri"] = "WholeOrPrefix",
    };

    /// <summary>Gets or sets a value indicating whether one-time 1.0.8 reserved-words migration has completed.</summary>
    public bool Migrated { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the migration notice was dismissed.</summary>
    public bool MigrationNoticeDismissed { get; set; } = true;

    /// <summary>Gets or sets how matching chat messages are handled.</summary>
    public BannedWordChatAction ChatAction { get; set; } = BannedWordChatAction.Censor;

    /// <summary>Gets or sets a value indicating whether chat messages are filtered.</summary>
    public bool FilterChat { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new character names are checked on creation.</summary>
    public bool FilterCharacterNames { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new guild names are checked on creation.</summary>
    public bool FilterGuildNames { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Vietnamese diacritics are stripped during comparison.</summary>
    public bool IgnoreVietnameseDiacritics { get; set; }

    /// <summary>Gets or sets a value indicating whether CamelCase/digit tokens and substrings of length 4+ are checked inside names.</summary>
    public bool CheckNameSubstrings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Game Masters bypass the chat and name filter.</summary>
    public bool ExemptGameMasters { get; set; } = true;
}
