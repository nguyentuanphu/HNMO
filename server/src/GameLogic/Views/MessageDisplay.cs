// <copyright file="MessageDisplay.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

using HNMO.Interfaces;

/// <summary>
/// The rules by which a server message reaches the game client. The game server sends by them, and the admin panel
/// uses them to show the host what players will see.
/// </summary>
public static class MessageDisplay
{
    /// <summary>The most bytes (UTF-8) of one message; a longer one is shown as several.</summary>
    public const int MaximumBytes = 241;

    /// <summary>Splits a message into the parts which players see one after another.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The parts in their order; none for an empty message.</returns>
    public static IEnumerable<string> Split(string? message)
    {
        var rest = message ?? string.Empty;
        while (rest.Length > 0)
        {
            var size = FittingLength(rest);
            yield return rest[..size];
            rest = rest[size..];
        }
    }

    /// <summary>Gets the way in which a client shows a message.</summary>
    /// <param name="type">The wanted way.</param>
    /// <param name="clientSeason">The season of the client; 0 for the clients before season 1, which Classic uses.</param>
    /// <returns>The way; the clients before season 1 don't know the slide notice and show the golden text instead.</returns>
    public static MessageType ShownAs(MessageType type, int clientSeason) =>
        type == MessageType.SlideNotice && clientSeason <= 0 ? MessageType.GoldenCenter : type;

    private static int FittingLength(string text)
    {
        // Every character needs at least one byte, so more characters than bytes never fit.
        var length = Math.Min(MaximumBytes, text.Length);
        while (Encoding.UTF8.GetByteCount(text, 0, length) > MaximumBytes)
        {
            --length;
        }

        // The two halves of one sign (for example a smiley) stay together.
        return length < text.Length && length > 1 && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
    }
}
