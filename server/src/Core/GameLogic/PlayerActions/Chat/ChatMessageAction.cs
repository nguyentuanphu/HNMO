// <copyright file="ChatMessageAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

/// <summary>Lets players chat. The beginning of a message says who may see it.</summary>
public class ChatMessageAction : IComparer<string>
{
    private readonly ChatMessageWhisperProcessor _whisper = new();
    private readonly SortedList<string, IChatMessageProcessor> _processors;

    /// <summary>Initializes a new instance of the <see cref="ChatMessageAction"/> class.</summary>
    public ChatMessageAction()
    {
        this._processors = new(this)
        {
            ["/"] = new ChatMessageCommandProcessor(),
            ["~"] = new ChatMessagePartyProcessor(),
            ["@"] = new ChatMessageGuildProcessor(),
            ["@@"] = new ChatMessageAllianceProcessor(),
            ["$"] = new ChatMessageGensProcessor(),
            ["!"] = new ChatMessageGlobalNotificationProcessor(),
            [string.Empty] = new ChatMessageNormalProcessor(),
        };
    }

    /// <summary>Sends a message.</summary>
    /// <param name="sender">The player.</param>
    /// <param name="playerName">The name of the one who gets a whispered message.</param>
    /// <param name="message">The message.</param>
    /// <param name="whisper">Whether only one other player may see it.</param>
    /// <returns>The task.</returns>
    public ValueTask ChatMessageAsync(Player sender, string playerName, string message, bool whisper)
    {
        if (sender.SelectedCharacter is null || string.IsNullOrEmpty(message))
        {
            return default;
        }

        var processor = whisper ? this._whisper : this._processors.First(x => message.StartsWith(x.Key, StringComparison.Ordinal)).Value;
        return processor.ProcessMessageAsync(sender, (message, playerName));
    }

    /// <summary>Compares two beginnings of messages. The longer one comes first, because it's looked for first.</summary>
    /// <param name="x">The first one.</param>
    /// <param name="y">The second one.</param>
    /// <returns>Less than zero if the first one comes first.</returns>
    public int Compare(string? x, string? y)
    {
        var byLength = (y?.Length ?? 0).CompareTo(x?.Length ?? 0);
        return byLength != 0 ? byLength : string.CompareOrdinal(x, y);
    }
}
