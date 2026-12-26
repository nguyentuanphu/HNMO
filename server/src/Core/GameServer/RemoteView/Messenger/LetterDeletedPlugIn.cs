// <copyright file="LetterDeletedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Takes a letter out of the list.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.LetterDeletedPlugIn_Name), Description = nameof(PlugInResources.LetterDeletedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3BCD507E-CB61-4B25-A208-4EE264F4793E")]
public class LetterDeletedPlugIn(RemotePlayer player) : ILetterDeletedPlugIn
{
    /// <inheritdoc />
    public ValueTask LetterDeletedAsync(ushort letterIndex)
        => player.Connection.SendRemoveLetterAsync(letterIndex);
}
