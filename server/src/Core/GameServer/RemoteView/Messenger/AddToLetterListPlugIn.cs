// <copyright file="AddToLetterListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Adds a letter to the list.
/// </summary>
/// <remarks>Unconfirmed: how the date is written.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AddToLetterListPlugIn_Name), Description = nameof(PlugInResources.AddToLetterListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D30BEA99-9D77-4182-99BE-E08095C1969F")]
public class AddToLetterListPlugIn(RemotePlayer player) : IAddToLetterListPlugIn
{
    /// <inheritdoc />
    public ValueTask AddToLetterListAsync(LetterHeader letter, ushort index, bool newLetter) => player.Connection.SendAddLetterAsync(
        index,
        letter.SenderName ?? string.Empty,
        letter.LetterDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        letter.Subject ?? string.Empty,
        newLetter ? AddLetter.LetterState.New : letter.ReadFlag ? AddLetter.LetterState.Read : AddLetter.LetterState.Unread);
}
