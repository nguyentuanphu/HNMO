// <copyright file="HnmoLeftoversCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for <see cref="HnmoLeftoversCommand"/> (<c>F5 40</c>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoLeftoversCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoLeftoversCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2F4B8A91-3C12-47D0-95E8-1A7C6D4E2B03")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoLeftoversCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoLeftoversCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 5)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        if (player.SelectedCharacter is null)
        {
            return;
        }

        if (CombiningLeftoversPlugIn.Get(player.GameContext) is not { } plugIn)
        {
            await player.InvokeViewPlugInAsync<IHnmoLeftoversViewPlugIn>(p =>
                p.ShowLeftoversAsync("{\"v\":1,\"enabled\":false,\"exchangeNpcNumber\":0,\"effectiveMaxBoxLevel\":0,\"recipes\":[],\"offers\":[]}", requested: true)).ConfigureAwait(false);
            return;
        }

        HnmoLeftoversCommand cmd = packet;
        switch (cmd.Action)
        {
            case 0:
                await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
                break;
            case 1:
                await plugIn.CombineAsync(player, cmd.Id ?? string.Empty).ConfigureAwait(false);
                break;
            case 2:
                await plugIn.ExchangeAsync(player, cmd.Id ?? string.Empty).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
                break;
        }
    }
}
