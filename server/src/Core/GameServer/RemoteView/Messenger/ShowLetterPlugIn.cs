// <copyright file="ShowLetterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows a letter and how its sender looked.
/// </summary>
/// <remarks>Unconfirmed: the size is the one of the text without the end mark.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowLetterPlugIn_Name), Description = nameof(PlugInResources.ShowLetterPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6CE73080-6916-465F-B6D1-34641687DED3")]
public class ShowLetterPlugIn(RemotePlayer player) : IShowLetterPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLetterAsync(LetterBody letterBody)
    {
        var letters = player.SelectedCharacter?.Letters ?? [];
        var index = letters.TakeWhile(x => x.Id != letterBody.Header?.Id).Count();
        if (index == letters.Count)
        {
            return default;
        }

        return player.Connection.SendPacketAsync(OpenLetterRef.GetRequiredSize(letterBody.Message), data =>
        {
            var packet = new OpenLetterRef(data)
            {
                LetterIndex = (ushort)index,
                MessageSize = (ushort)Encoding.UTF8.GetByteCount(letterBody.Message),
                Rotation = letterBody.Rotation,
                Animation = letterBody.Animation,
                Message = letterBody.Message,
            };
            if (letterBody.SenderAppearance is { } appearance)
            {
                player.AppearanceSerializer.WriteAppearanceData(packet.SenderAppearance, appearance, false);
            }
        });
    }
}
