// <copyright file="HnmoPentagramCommandHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for <see cref="HnmoPentagramCommand"/> (<c>F5 5B</c>): the Season 9 pentagram and errtel actions.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameServer.Properties.PlugInResources.HnmoPentagramCommandHandlerPlugIn_Name), Description = nameof(HNMO.GameServer.Properties.PlugInResources.HnmoPentagramCommandHandlerPlugIn_Description), ResourceType = typeof(HNMO.GameServer.Properties.PlugInResources))]
[Guid("8E2D6A47-1C93-4B5F-A07E-3F9B5C2D1E84")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoPentagramCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const int LegacyLength = 7;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoPentagramCommand.SubCode;

    /// <summary>Gets or sets the Season 9 check (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!IsSeasonNineRealm() || player.SelectedCharacter is null || !IsWellFormed(packet.Span))
        {
            return;
        }

        var action = packet.Span[4];
        if (action is < 1 or > 8)
        {
            return;
        }

        var slot = packet.Span[5];
        var index = packet.Span[6];
        uint? terms = null;
        if (packet.Length == HnmoPentagramCommand.Length)
        {
            HnmoPentagramCommand command = packet;
            terms = command.Terms;
        }

        // A mix or an extraction without a token (an older client) is refused: the player could not have seen its terms.
        // An older web page shows nothing for that answer, so the player is also told to reload the page.
        var needsTerms = action is 5 or 6 or 7 or 8;
        if (needsTerms && terms is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PentagramReloadPage)).ConfigureAwait(false);
        }

        PentagramActionResult? result = needsTerms && terms is null
            ? PentagramActionResult.TermsChanged
            : await RunAsync(player, action, slot, index, terms).ConfigureAwait(false);

        await player.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(p => p.ShowPentagramAsync(PentagramStateWriter.Write(player, result))).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the packet's shape: exactly 7 bytes (older clients, no terms token) or exactly 11 bytes (with the token),
    /// a C1 header whose length is the real length. Anything else is ignored.
    /// </summary>
    /// <param name="packet">The packet.</param>
    /// <returns><c>true</c> when the packet may be handled.</returns>
    internal static bool IsWellFormed(ReadOnlySpan<byte> packet)
        => (packet.Length == LegacyLength || packet.Length == HnmoPentagramCommand.Length)
           && packet[0] == 0xC1
           && packet[1] == packet.Length;

    private static async ValueTask<PentagramActionResult?> RunAsync(Player player, byte action, byte slot, byte index, uint? terms)
        => action switch
        {
            2 => await PentagramActions.EquipAsync(player, slot).ConfigureAwait(false),
            3 => await PentagramActions.UnequipAsync(player).ConfigureAwait(false),
            4 => await PentagramActions.AttachErrtelAsync(player, slot, index).ConfigureAwait(false),
            5 => await PentagramActions.RemoveErrtelAsync(player, index, terms).ConfigureAwait(false),
            6 => await PentagramActions.LevelUpErrtelAsync(player, slot, terms).ConfigureAwait(false),
            7 => await PentagramActions.RankUpErrtelAsync(player, slot, index, terms).ConfigureAwait(false),
            8 => await PentagramActions.MixAsync(player, index, slot, terms).ConfigureAwait(false),
            _ => null,
        };
}
