// <copyright file="PlayersExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>What happens to many players at once.</summary>
public static class PlayersExtensions
{
    /// <summary>Shows a message to players, without waiting for the clients. The text is made once for each language.</summary>
    /// <param name="players">The players.</param>
    /// <param name="make">Makes the text. If it's empty, nothing is shown.</param>
    /// <param name="type">The type of the message.</param>
    /// <returns>The number of players.</returns>
    public static int ShowMessage(this IEnumerable<Player> players, Func<string?> make, MessageType type = MessageType.GoldenCenter)
    {
        var texts = new Dictionary<string, string?>(StringComparer.Ordinal);
        var count = 0;
        foreach (var player in players)
        {
            if (!texts.TryGetValue(player.Culture.Name, out var text))
            {
                texts.Add(player.Culture.Name, text = player.GetText(make));
            }

            if (!string.IsNullOrEmpty(text))
            {
                player.Show<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, type));
                count++;
            }
        }

        return count;
    }
}
