// <copyright file="QuestStateSetLegacyRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Starts, completes or cancels a quest of old clients.</summary>
/// <remarks>Unconfirmed: a quest which is already active is completed, and any other one is started.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStateSetLegacyRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestStateSetLegacyRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3D8D1510-E92C-4D0E-9282-1A932B1B8195")]
public class QuestStateSetLegacyRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <summary>The group of these quests.</summary>
    internal const short QuestGroup = 0;

    private readonly QuestStartAction _startAction = new();
    private readonly QuestCompletionAction _completionAction = new();
    private readonly QuestCancelAction _cancelAction = new();

    /// <inheritdoc />
    public override byte Key => LegacyQuestStateSetRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => LegacyQuestStateSetRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        LegacyQuestStateSetRequest message = packet;
        var number = message.QuestNumber;
        switch (message.NewState)
        {
            case LegacyQuestState.Active when player.GetQuestState(QuestGroup, number) is null:
                await this._startAction.StartQuestAsync(player, QuestGroup, number).ConfigureAwait(false);
                break;
            case LegacyQuestState.Active or LegacyQuestState.Complete:
                await this._completionAction.CompleteQuestAsync(player, QuestGroup, number).ConfigureAwait(false);
                break;
            case LegacyQuestState.Inactive:
                await this._cancelAction.CancelQuestAsync(player, QuestGroup, number).ConfigureAwait(false);
                break;
            default:
                player.Logger.LogError("{Player} wants the unknown state {State} for the quest {Quest}.", player.Name, message.NewState, number);
                break;
        }
    }
}
