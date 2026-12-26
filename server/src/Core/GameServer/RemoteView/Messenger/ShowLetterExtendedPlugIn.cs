// <copyright file="ShowLetterExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows extended clients a letter and how its sender looked.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowLetterExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowLetterExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9FC6D771-FCCE-4780-B68E-5FBFF3FE1EB0")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowLetterExtendedPlugIn(RemotePlayer player) : IShowLetterPlugIn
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

        return player.Connection.SendPacketAsync(OpenLetterExtendedRef.GetRequiredSize(letterBody.Message), data =>
        {
            var packet = new OpenLetterExtendedRef(data)
            {
                LetterIndex = (ushort)index,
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
