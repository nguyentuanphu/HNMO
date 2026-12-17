// <copyright file="CharacterListRequestPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for character list request packets (0xF3, 0x00 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterListRequestPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterListRequestPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EBB70865-EF6B-4178-A84A-F94015900812")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
internal class CharacterListRequestPacketHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 6, perSecond: 2.0);

    private readonly RequestCharacterListAction _requestCharacterListAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => 0;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            if (player.PlayerState.CurrentState == PlayerState.Authenticated)
            {
                // An Authenticated client blocks waiting for 0xF3 0x00 and MU has no failure packet
                // (an empty list hides characters); exit cleanly to server selection instead of hanging.
                await player.InvokeViewPlugInAsync<ILogoutPlugIn>(p => p.LogoutAsync(LogoutType.BackToServerSelection)).ConfigureAwait(false);
                await player.DisconnectAsync().ConfigureAwait(false);
            }
            else if (!player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                await player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi"
                    ? "Yêu cầu danh sách nhân vật quá nhanh, vui lòng chờ một chút."
                    : "Too many character list requests. Please wait a moment.").ConfigureAwait(false);
            }

            return;
        }

        await this._requestCharacterListAction.RequestCharacterListAsync(player).ConfigureAwait(false);
    }
}