// <copyright file="ShowMiniGameEnterResultViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the player could enter a mini game.</summary>
/// <remarks>What a packet doesn't have is a failure. The Imperial Guardian says nothing about a success.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMiniGameEnterResultViewPlugIn_Name), Description = nameof(PlugInResources.ShowMiniGameEnterResultViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2BB953FC-7BF7-4B13-B602-E3CD56A5EED2")]
public class ShowMiniGameEnterResultViewPlugIn(RemotePlayer player) : IShowMiniGameEnterResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(MiniGameType miniGameType, EnterResult enterResult) => miniGameType switch
    {
        MiniGameType.DevilSquare => player.Connection.SendDevilSquareEnterResultAsync(ToKnown(enterResult, DevilSquareEnterResult.EnterResult.Failed)),
        MiniGameType.BloodCastle => player.Connection.SendBloodCastleEnterResultAsync(ToKnown(enterResult, BloodCastleEnterResult.EnterResult.Failed)),
        MiniGameType.ChaosCastle => player.Connection.SendChaosCastleEnterResultAsync(ToKnown(enterResult, ChaosCastleEnterResult.EnterResult.Failed)),
        MiniGameType.IllusionTemple => player.Connection.SendIllusionTempleEnterResultAsync(enterResult.ToIllusionTempleEnterResult()),
        MiniGameType.Doppelganger => player.Connection.SendDoppelgangerEnterResultAsync(enterResult switch
        {
            EnterResult.Success => DoppelgangerEnterResult.EnterResult.Success,
            EnterResult.NotOpen or EnterResult.Full => DoppelgangerEnterResult.EnterResult.AlreadyStarted,
            EnterResult.PlayerKillerCantEnter => DoppelgangerEnterResult.EnterResult.PlayerKiller,
            _ => DoppelgangerEnterResult.EnterResult.Failed,
        }),
        MiniGameType.Kanturu => player.Connection.SendKanturuEnterResultAsync(enterResult == EnterResult.Success ? KanturuEnterResult.EnterResult.Success : KanturuEnterResult.EnterResult.Failed),
        MiniGameType.ImperialGuardian when enterResult == EnterResult.Success => default,
        MiniGameType.ImperialGuardian => player.Connection.SendImperialGuardianEnterResultAsync(ToKnown(enterResult, ImperialGuardianEnterResult.EnterResult.NotOpen), 0, 0, default, 0),
        _ => default,
    };

    /// <summary>Gets the value with the same name, if the packet has it.</summary>
    private static T ToKnown<T>(EnterResult result, T other)
        where T : struct, Enum => Enum.TryParse<T>(result.ToString(), out var known) ? known : other;
}
