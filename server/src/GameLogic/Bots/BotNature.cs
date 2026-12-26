// <copyright file="BotNature.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>
/// The own character of a bot (see <see cref="BotConfiguration.OwnNature"/>): what it leans to and when it plays. It follows
/// from the account and the character slot, so it stays the same after every restart and nothing has to be saved.
/// </summary>
/// <param name="Leaning">What the bot leans to.</param>
/// <param name="HourShift">How many hours later than the average (or earlier, if negative) the bot plays.</param>
internal readonly record struct BotNature(BotNature.Leanings Leaning, int HourShift)
{
    /// <summary>
    /// What a bot leans to.
    /// </summary>
    internal enum Leanings
    {
        /// <summary>Only its training counts: it talks little and doesn't take revenge.</summary>
        Training,

        /// <summary>Nothing special.</summary>
        Balanced,

        /// <summary>It comes back for revenge once more than the others.</summary>
        Fighting,

        /// <summary>It talks the longest.</summary>
        Talking,
    }

    /// <summary>
    /// Gets how much a bot answers a player in a row, compared to the talkative ones.
    /// </summary>
    public double Talkativeness => this.Leaning switch
    {
        Leanings.Talking => 1,
        Leanings.Training => 0.5,
        _ => 0.8,
    };

    /// <summary>
    /// Gets the nature of a character.
    /// </summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="slot">The slot of the character.</param>
    /// <returns>The nature.</returns>
    public static BotNature Of(string loginName, byte slot)
    {
        // string.GetHashCode differs at every start of the program, so this is an own one (FNV-1a).
        var hash = 2166136261u;
        foreach (var c in loginName)
        {
            hash = (hash ^ char.ToLowerInvariant(c)) * 16777619u;
        }

        hash = (hash ^ slot) * 16777619u;
        hash ^= hash >> 15;
        hash *= 2246822519u;
        hash ^= hash >> 13;

        // The sum of two dice: most play at about the usual hours, a few much earlier or later.
        var shift = (int)((hash >> 8) % 7) + (int)((hash >> 16) % 7) - 6;
        return new BotNature((Leanings)(hash % 4), shift);
    }

    /// <summary>
    /// Gets the nature of a bot.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The nature; <c>null</c>, if the host switched it off.</returns>
    public static BotNature? Of(Player bot)
        => BotFeaturePlugIn.GetConfiguration(bot.GameContext) is not { OwnNature: false }
           && bot.Account?.LoginName is { } loginName
           && bot.SelectedCharacter is { } character
            ? Of(loginName, character.CharacterSlot)
            : null;
}
