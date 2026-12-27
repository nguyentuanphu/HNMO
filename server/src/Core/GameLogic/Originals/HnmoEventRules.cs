// <copyright file="HnmoEventRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;

/// <summary>Default stand-in for <see cref="IHnmoEventRules"/> until Group 3/4 event plug-ins are installed.</summary>
public sealed class HnmoEventRules : IHnmoEventRules
{
    /// <summary>Gets the default instance.</summary>
    public static HnmoEventRules Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<string> HandleEventCommandAsync(Player player, string eventKey, int? durationSeconds = null)
        => new(player.GetText($"{GetEnglishTitle(eventKey)} is off.", $"{GetVietnameseTitle(eventKey)} đang tắt."));

    /// <inheritdoc />
    public ValueTask<bool> TryExchangeBattleTrophiesAsync(Player player, NonPlayerCharacter npc)
        => new(false);

    private static string GetEnglishTitle(string eventKey) => eventKey switch
    {
        "acheron" => "Acheron Guardian",
        "arcabattle" => "Arca Battle",
        "ccs" => "Chaos Castle Survival",
        "tsquare" => "Tormented Square",
        "startroyale" => "Battle Royale",
        "startguildwar" => "Arena Guild War",
        _ => "Event",
    };

    private static string GetVietnameseTitle(string eventKey) => eventKey switch
    {
        "acheron" => "Acheron Guardian",
        "arcabattle" => "Arca Battle",
        "ccs" => "Chaos Castle Survival",
        "tsquare" => "Tormented Square",
        "startroyale" => "Đấu trường Sinh Tử",
        "startguildwar" => "Bang Hội Đại Chiến Arena",
        _ => "Sự kiện",
    };
}
