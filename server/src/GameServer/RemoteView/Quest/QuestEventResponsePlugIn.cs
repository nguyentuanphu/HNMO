// <copyright file="QuestEventResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Views.Quest;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IQuestEventResponsePlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestEventResponsePlugIn_Name), Description = nameof(PlugInResources.QuestEventResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5EAE1634-9589-4DEB-AEBA-93D0AC8AC5DF")]
public class QuestEventResponsePlugIn : IQuestEventResponsePlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="QuestEventResponsePlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public QuestEventResponsePlugIn(RemotePlayer player)
    {
        this._player = player;
    }

    /// <inheritdoc/>
    public async ValueTask ShowActiveEventQuestsAsync()
    {
        var connection = this._player.Connection;
        if (connection is null
            || !IsNewCharacter(this._player.Level, this._player.SelectedCharacter?.CharacterClass?.LevelRequirementByCreation ?? 0))
        {
            // The two entries below make a client show a waiting quest (the Character button blinks: C1 F6 03 fills
            // the desktop's etc quest list), so every character would show one for good. Only a new character gets them.
            return;
        }

        // Hints: * This is only sent for new characters (level <= 1, no MG or DL).
        //        * I also found a struct which contains the following fields (each 2 bytes: NpcNumber (0), Count (1), QuestGroup (1), QuestNumber (0)).
        //        * Always: C1 0C F6 03 00 00 01 00 00 00 01 00
        int Write()
        {
            var size = QuestEventResponseRef.Length;
            var span = connection.Output.GetSpan(size)[..size];
            var packet = new QuestEventResponseRef(span);
            var vanertGroup = packet[0];
            vanertGroup.Number = 1;

            var duprianGroup = packet[1];
            duprianGroup.Number = 1;
            return size;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }

    /// <summary>
    /// Tells whether a character gets the event quest list: a new character (level 1 or below) of a class created
    /// without a level requirement (not a Magic Gladiator or Dark Lord), as the original server sent it.
    /// </summary>
    /// <param name="level">The character's level.</param>
    /// <param name="levelRequirementByCreation">Its class's <c>LevelRequirementByCreation</c>.</param>
    /// <returns><c>true</c> if the list is sent.</returns>
    internal static bool IsNewCharacter(int level, short levelRequirementByCreation)
        => level <= 1 && levelRequirementByCreation <= 0;
}