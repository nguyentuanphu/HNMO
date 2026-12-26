// <copyright file="QuestStepInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows a step of a quest.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStepInfoPlugIn_Name), Description = nameof(PlugInResources.QuestStepInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("099AACF3-2933-486C-83DE-01A340DACAA6")]
public class QuestStepInfoPlugIn(RemotePlayer player) : IQuestStepInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestStepInfoAsync(short questGroup, short stepNumber)
        => player.Connection.SendQuestStepInfoAsync((ushort)stepNumber, (ushort)questGroup);
}
