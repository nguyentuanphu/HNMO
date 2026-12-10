// <copyright file="ShowAvailableQuestsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.Runtime.InteropServices;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IShowAvailableQuestsPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAvailableQuestsPlugIn_Name), Description = nameof(PlugInResources.ShowAvailableQuestsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("63C7B3E2-EF66-49BB-A9F8-EFBD2389588F")]
public class ShowAvailableQuestsPlugIn : IShowAvailableQuestsPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShowAvailableQuestsPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ShowAvailableQuestsPlugIn(RemotePlayer player)
    {
        this._player = player;
    }

    /// <inheritdoc />
    public async ValueTask ShowAvailableQuestsAsync()
    {
        var connection = this._player.Connection;
        if (connection is null || this._player.OpenedNpc is null)
        {
            return;
        }

        var totalQuests = DistinctQuests(this._player.GetAvailableQuestsOfOpenedNpc());
        var questCount = totalQuests.Count;
        int Write()
        {
            var size = AvailableQuestsRef.GetRequiredSize(questCount);
            var span = connection.Output.GetSpan(size)[..size];
            var packet = new AvailableQuestsRef(span)
            {
                QuestCount = (ushort)questCount,
                QuestNpcNumber = (ushort)this._player.OpenedNpc.Definition.Number,
            };

            for (int i = 0; i < questCount; i++)
            {
                var block = packet[i];
                var quest = totalQuests[i];
                block.Number = (ushort)quest.StartingNumber;
                block.Group = (ushort)quest.Group;
            }

            return size;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }

    /// <summary>
    /// Deduplicates available quests by <c>(Group, StartingNumber)</c> so multi-step or per-class quest rows with the
    /// same starting entry only appear once in the NPC's quest list.
    /// </summary>
    /// <param name="quests">The raw available quests.</param>
    /// <returns>The distinct quests in order.</returns>
    public static IReadOnlyList<HNMO.DataModel.Configuration.Quests.QuestDefinition> DistinctQuests(
        IEnumerable<HNMO.DataModel.Configuration.Quests.QuestDefinition> quests)
        => quests.DistinctBy(quest => (quest.Group, quest.StartingNumber)).ToList();
}