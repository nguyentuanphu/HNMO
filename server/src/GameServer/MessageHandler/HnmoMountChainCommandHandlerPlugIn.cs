// <copyright file="HnmoMountChainCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for <see cref="HnmoMountChainCommand"/> (<c>F5 42</c>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMountChainCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMountChainCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B1D4A82-7E93-46F1-92A0-3C7E8D4B1954")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoMountChainCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoMountChainCommand.SubCode;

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

        if (MountChainPlugIn.Get(player.GameContext) is not { } plugIn)
        {
            await player.InvokeViewPlugInAsync<IHnmoMountChainViewPlugIn>(p =>
                p.ShowMountChainAsync("{\"v\":1,\"enabled\":false,\"shards\":0,\"activeTierId\":\"\",\"tiers\":[]}", requested: true)).ConfigureAwait(false);
            return;
        }

        HnmoMountChainCommand cmd = packet;
        var tierId = cmd.Id ?? string.Empty;
        switch (cmd.Action)
        {
            case 1:
                await plugIn.CraftTierAsync(player, tierId).ConfigureAwait(false);
                break;
            case 2:
                await plugIn.ActivateTierAsync(player, tierId).ConfigureAwait(false);
                break;
            case 3:
                await plugIn.SalvageDuplicateAsync(player, tierId).ConfigureAwait(false);
                break;
            default:
                await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
                break;
        }
    }
}
