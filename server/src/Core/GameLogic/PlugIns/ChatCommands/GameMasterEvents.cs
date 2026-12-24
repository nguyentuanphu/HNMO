// <copyright file="GameMasterEvents.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Properties;

/// <summary>Starts events for a game master.</summary>
internal static class GameMasterEvents
{
    /// <summary>Stops the running mini games of a kind which are for everybody, and lets new ones begin.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="type">The kind.</param>
    /// <remarks>
    /// The plug-in begins them the next time it looks what there is to do. Nothing starts where the plug-in is switched off, and no event
    /// which doesn't exist in this realm.
    /// </remarks>
    public static void Start(Player player, MiniGameType type)
    {
        var context = player.GameContext;
        if (GameMasterEventActions.FindStartable(context, type) is not { } plugIn)
        {
            Tell(player, () => PlayerMessage.MiniGameForceStartUnavailableFormat, type);
            return;
        }

        // The game master can be in one of these games, which waits until everybody has left.
        player.RunInBackground(async () =>
        {
            var isRunning = plugIn.IsEventActive(context);
            var result = await GameMasterEventActions.StartAsync(context, type, true, CancellationToken.None).ConfigureAwait(false);
            Tell(player, !result.Succeeded ? () => PlayerMessage.MiniGameForceStartUnavailableFormat : isRunning ? () => PlayerMessage.MiniGameForceRestartFormat : () => PlayerMessage.MiniGameForceStartInitiatedFormat, type);
        });
    }

    private static void Tell(Player player, Func<string> getFormat, MiniGameType type)
        => player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, getFormat(), GetName(player, type)));

    private static string GetName(Player player, MiniGameType type) => type switch
    {
        MiniGameType.BloodCastle => player.GetText("Blood Castle", "Huyết Lâu"),
        MiniGameType.ChaosCastle => player.GetText("Chaos Castle", "Hỗn Nguyên Lâu"),
        MiniGameType.DevilSquare => player.GetText("Devil Square", "Quảng Trường Quỷ"),
        MiniGameType.IllusionTemple => player.GetText("Illusion Temple", "Đền Ảo Ảnh"),
        _ => type.ToString(),
    };
}
