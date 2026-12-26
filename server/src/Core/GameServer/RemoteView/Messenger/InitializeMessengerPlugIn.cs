// <copyright file="InitializeMessengerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the friends, then the letters, then who wants to be a friend.
/// </summary>
/// <remarks>Unconfirmed: everybody is shown as offline first, because the data has only names. The friend server tells the rest.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.InitializeMessengerPlugIn_Name), Description = nameof(PlugInResources.InitializeMessengerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CB079C23-E90C-473D-87AE-317937158924")]
public class InitializeMessengerPlugIn(RemotePlayer player) : IInitializeMessengerPlugIn
{
    private const byte OfflineServerId = 0xFF;

    /// <inheritdoc />
    public async ValueTask InitializeMessengerAsync(MessengerInitializationData data, int maxLetters)
    {
        LetterHeader[] letters = [.. player.SelectedCharacter?.Letters ?? []];
        await player.Connection.SendPacketAsync(MessengerInitializationRef.GetRequiredSize(data.Friends.Count), span =>
        {
            var packet = new MessengerInitializationRef(span)
            {
                LetterCount = (byte)letters.Length,
                MaximumLetterCount = (byte)maxLetters,
                FriendCount = (byte)data.Friends.Count,
            };
            for (var i = 0; i < data.Friends.Count; i++)
            {
                var entry = packet[i];
                entry.Name = data.Friends[i];
                entry.ServerId = OfflineServerId;
            }
        }).ConfigureAwait(false);

        for (var i = 0; i < letters.Length; i++)
        {
            var index = (ushort)i;
            await player.InvokeViewPlugInAsync<IAddToLetterListPlugIn>(x => x.AddToLetterListAsync(letters[index], index, false)).ConfigureAwait(false);
        }

        foreach (var requester in data.OpenFriendRequests)
        {
            await player.InvokeViewPlugInAsync<IShowFriendRequestPlugIn>(x => x.ShowFriendRequestAsync(requester)).ConfigureAwait(false);
        }
    }
}
