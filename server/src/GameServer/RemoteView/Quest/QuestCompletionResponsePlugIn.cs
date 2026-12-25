// <copyright file="QuestCompletionResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <seealso cref="IQuestCompletionResponsePlugIn" /> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestCompletionResponsePlugIn_Name), Description = nameof(PlugInResources.QuestCompletionResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4BCA9C67-A695-4244-9F5A-3B7CAC049DB4")]
public class QuestCompletionResponsePlugIn : IQuestCompletionResponsePlugIn
{
    /// <summary>
    /// The result of the completion response with which the client says that the zen limit is reached.
    /// </summary>
    private const byte ZenLimitReachedResult = 2;

    /// <summary>
    /// The index of the result in the completion response.
    /// </summary>
    private const int ResultIndex = 8;

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="QuestCompletionResponsePlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public QuestCompletionResponsePlugIn(RemotePlayer player)
    {
        this._player = player;
    }

    /// <inheritdoc />
    public async ValueTask QuestCompletedAsync(QuestDefinition quest)
    {
        if (quest.Group == QuestConstants.LegacyQuestGroup)
        {
            await this._player.Connection.SendLegacySetQuestStateResponseAsync((byte)quest.Number, 0, this._player.GetLegacyQuestStateByte()).ConfigureAwait(false);
        }
        else
        {
            await this._player.Connection.SendQuestCompletionResponseAsync((ushort)quest.Number, (ushort)quest.Group, true).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask MoneyLimitReachedAsync(QuestDefinition quest)
    {
        if (this._player.Connection is not { } connection)
        {
            return;
        }

        if (quest.Group == QuestConstants.LegacyQuestGroup)
        {
            // The legacy quest state response has no result for it, so a message tells the reason.
            await this._player.ShowBlueMessageAsync(this._player.Culture.TwoLetterISOLanguageName == "vi"
                ? "Bạn đã đạt giới hạn zen. Hãy cất bớt zen rồi trả nhiệm vụ lại."
                : "You have reached your zen limit. Store some zen and complete the quest again.").ConfigureAwait(false);
            return;
        }

        int WritePacket()
        {
            var length = QuestCompletionResponseRef.Length;
            var span = connection.Output.GetSpan(length)[..length];
            _ = new QuestCompletionResponseRef(span)
            {
                QuestNumber = (ushort)quest.Number,
                QuestGroup = (ushort)quest.Group,
            };
            span[ResultIndex] = ZenLimitReachedResult;
            return length;
        }

        await connection.SendAsync(WritePacket).ConfigureAwait(false);
    }
}