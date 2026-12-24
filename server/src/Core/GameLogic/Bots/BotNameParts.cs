// <copyright file="BotNameParts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>The pieces of the names of bots.</summary>
internal static class BotNameParts
{
    /// <summary>Gets how invented names begin.</summary>
    public static IReadOnlyList<string> Starts { get; } =
    [
        "Al", "Bra", "Cor", "Dar", "El", "Fen", "Gar", "Hel", "Is", "Jor", "Kal", "Lor", "Mor", "Nim", "Or", "Per", "Quin", "Ro", "Syl", "Tor", "Ul",
        "Val", "Wil", "Yor", "Zan", "Bel", "Cas", "Dru", "Eri", "Fal", "Gri", "Hal", "Ka", "Lu", "Mir", "Ne", "Os", "Pra", "Rhy", "Sa", "Tha", "Ve",
        "Xan", "Bo", "Che", "Dre", "Fi", "Gwe",
    ];

    /// <summary>Gets the middles of invented names.</summary>
    public static IReadOnlyList<string> Middles { get; } =
    [
        "a", "e", "i", "o", "u", "ad", "ar", "en", "il", "or", "um", "an", "ev", "ir", "ol", "us", "ath", "el", "in", "om",
    ];

    /// <summary>Gets how invented names end.</summary>
    public static IReadOnlyList<string> Ends { get; } =
    [
        "dan", "ric", "mir", "wen", "thas", "gor", "lin", "dur", "nek", "vos", "ras", "bel", "dor", "fyr", "gan", "hus", "kit", "lam", "mos", "nar",
        "pol", "rok", "sin", "tan", "vik", "wyn", "zed", "bur", "cot", "dil",
    ];

    /// <summary>Gets the first words of names with two words.</summary>
    public static IReadOnlyList<string> Prefixes { get; } =
    [
        "Dark", "Iron", "Storm", "Frost", "Night", "Blood", "Moon", "Fire", "Stone", "Wild", "Grim", "Swift", "Gold", "Lone", "Sky", "Ash", "Bone",
        "Mad", "Cold", "Red", "Star", "Thorn", "Dusk", "Rune",
    ];

    /// <summary>Gets the second words of names with two words.</summary>
    public static IReadOnlyList<string> Suffixes { get; } =
    [
        "Blade", "Wolf", "Hawk", "Bane", "Fang", "Claw", "Rider", "Heart", "Fist", "Song", "Hunt", "Ward", "Born", "Arrow", "Shot", "Mage", "Lord",
        "King", "Edge", "Wing", "Smith", "Reaper", "Star", "Fox",
    ];

    /// <summary>Gets the words which are a name alone.</summary>
    public static IReadOnlyList<string> Words { get; } =
    [
        "Raven", "Viper", "Ghost", "Titan", "Comet", "Falcon", "Panda", "Tiger", "Shadow", "Nomad", "Joker", "Pirate", "Cobra", "Phantom", "Mystic",
        "Lucky", "Rocket", "Ninja", "Turtle", "Bandit", "Dragon", "Zephyr", "Karma", "Echo", "Onyx", "Blaze",
    ];

    /// <summary>Gets the longer middles for the time when most names are taken.</summary>
    public static IReadOnlyList<string> CrowdedMiddles { get; } =
    [
        "ab", "ac", "ag", "ak", "al", "am", "ap", "as", "at", "av", "az", "eb", "ec", "ed", "ef", "eg", "ek", "em", "ep", "er", "es", "et", "ez",
        "ib", "ic", "id", "if", "ig", "ik", "im", "ip", "is", "it", "iv", "ob", "oc", "od", "og", "ok", "op", "os", "ot", "ov", "ub", "uc", "ud",
        "ug", "uk", "ul", "ur", "ut",
    ];

    /// <summary>Gets what else can follow then.</summary>
    public static IReadOnlyList<string> CrowdedTails { get; } =
    [
        "b", "c", "d", "f", "g", "h", "k", "l", "m", "n", "p", "r", "s", "t", "v", "w",
    ];
}
