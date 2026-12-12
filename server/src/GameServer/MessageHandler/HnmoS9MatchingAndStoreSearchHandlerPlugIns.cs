// <copyright file="HnmoS9MatchingAndStoreSearchHandlerPlugIns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameLogic.PlugIns.S9StoreSearch;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>Handles <see cref="HnmoMatchingCommand"/> (<c>F5 67</c>): Season 9 Party and Guild matching.</summary>
[PlugIn]
[Display(Name = "HNMO Season 9 matching handler", Description = "Party and Guild matching: list, post, remove, join, cancel, accept, reject.")]
[Guid("C2E85A17-4B90-4F3D-A6C1-9D0E7B52F481")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoMatchingCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoMatchingCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || packet.Length < 5)
        {
            return;
        }

        HnmoMatchingCommand command = packet;
        await S9MatchingService.HandleAsync(player, command.Json).ConfigureAwait(false);
    }
}

/// <summary>Handles <see cref="HnmoStoreSearchRequest"/> (<c>F5 6A</c>): searches the open personal stores.</summary>
[PlugIn]
[Display(Name = "HNMO Season 9 personal store search handler", Description = "Finds items by name in the open personal stores of this game server.")]
[Guid("8D4B6E21-7A35-4C90-B1F8-2E6A0C9D5B73")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoStoreSearchRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoStoreSearchRequest.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || packet.Length < 5)
        {
            return;
        }

        HnmoStoreSearchRequest request = packet;
        await S9StoreSearchService.SearchAndSendAsync(player, request.Query).ConfigureAwait(false);
    }
}
