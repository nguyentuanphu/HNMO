// <copyright file="HnmoPentagramCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for <see cref="HnmoPentagramCommand"/> (<c>F5 5B</c>): the Season 9 pentagram and errtel actions.
/// </summary>
[PlugIn]
[Display(Name = "HNMO Pentagram Handler", Description = "Handles the Season 9 pentagram and errtel packets from the client.")]
[Guid("8E2D6A47-1C93-4B5F-A07E-3F9B5C2D1E84")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoPentagramCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoPentagramCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        // An older web client sends 7 bytes, without the terms token: it can still wear, attach and ask for the state,
        // but a mix or an extraction is refused (it could not have shown the terms).
        const int legacyLength = 7;
        if (player.SelectedCharacter is null || packet.Length < legacyLength)
        {
            return;
        }

        var action = packet.Span[4];
        var slot = packet.Span[5];
        var index = packet.Span[6];
        uint? terms = null;
        if (packet.Length >= HnmoPentagramCommand.Length)
        {
            HnmoPentagramCommand command = packet;
            terms = command.Terms;
        }

        // A mix or an extraction without a token (an older client) is refused: the player could not have seen its terms.
        var needsTerms = action is 5 or 6 or 7;
        PentagramActionResult? result = needsTerms && terms is null
            ? PentagramActionResult.TermsChanged
            : await RunAsync(player, action, slot, index, terms).ConfigureAwait(false);

        await player.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(p => p.ShowPentagramAsync(PentagramStateWriter.Write(player, result))).ConfigureAwait(false);
    }

    private static async ValueTask<PentagramActionResult?> RunAsync(Player player, byte action, byte slot, byte index, uint? terms)
        => action switch
        {
            2 => await PentagramActions.EquipAsync(player, slot).ConfigureAwait(false),
            3 => await PentagramActions.UnequipAsync(player).ConfigureAwait(false),
            4 => await PentagramActions.AttachErrtelAsync(player, slot, index).ConfigureAwait(false),
            5 => await PentagramActions.RemoveErrtelAsync(player, index, terms).ConfigureAwait(false),
            6 => await PentagramActions.LevelUpErrtelAsync(player, slot, terms).ConfigureAwait(false),
            7 => await PentagramActions.RankUpErrtelAsync(player, slot, index, terms).ConfigureAwait(false),
            _ => null,
        };
}
