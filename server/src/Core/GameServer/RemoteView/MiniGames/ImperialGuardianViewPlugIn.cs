// <copyright file="ImperialGuardianViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using ImperialGuardianEnterResult = HNMO.GameLogic.MiniGames.ImperialGuardianEnterResult;
using ImperialGuardianEnterResultPacket = HNMO.Network.Packets.ServerToClient.ImperialGuardianEnterResult;
using ImperialGuardianResult = HNMO.GameLogic.MiniGames.ImperialGuardianResult;
using ImperialGuardianResultPacket = HNMO.Network.Packets.ServerToClient.ImperialGuardianResult;

/// <summary>Shows a game in the fortress of the Imperial Guardian.</summary>
/// <remarks>Unconfirmed: the id of the target gets no mark for a skill which hits, like in the event of Raklion.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ImperialGuardianViewPlugIn_Name), Description = nameof(PlugInResources.ImperialGuardianViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9B47E2C1-6D35-4A80-B9F2-4E1C8D7A3056")]
public class ImperialGuardianViewPlugIn(RemotePlayer player) : IImperialGuardianViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowEnterResultAsync(ImperialGuardianEnterResult result, byte day, int zone, ImperialGuardianWeather weather, TimeSpan remainingTime)
        => player.Connection.SendImperialGuardianEnterResultAsync(
            result.ToPacketValue<ImperialGuardianEnterResultPacket.EnterResult>(),
            day,
            (zone + 1).ToByte(),
            weather.ToPacketValue<ImperialGuardianEnterResultPacket.WeatherType>(),
            remainingTime.TotalMilliseconds.ToInteger());

    /// <inheritdoc />
    public ValueTask ShowTimerAsync(ImperialGuardianTimerType type, TimeSpan remainingTime, int monsterCount)
        => player.Connection.SendImperialGuardianTimerAsync(type.ToPacketValue<ImperialGuardianTimer.TimerType>(), remainingTime.TotalMilliseconds.ToInteger(), monsterCount.ToByte());

    /// <inheritdoc />
    public ValueTask ShowResultAsync(ImperialGuardianResult result, int experience)
        => player.Connection.SendImperialGuardianResultAsync(result.ToPacketValue<ImperialGuardianResultPacket.ResultType>(), experience.ToInteger());

    /// <inheritdoc />
    public ValueTask ShowMonsterSkillAsync(IAttacker monster, IAttackable target, short skillNumber)
        => player.Connection.SendMonsterSkillAnimationAsync((ushort)skillNumber, monster.GetId(player), target.GetId(player));
}
