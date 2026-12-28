// <copyright file="HnmoS9MatchingAndStoreSearchHandlerPlugIns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameLogic.PlugIns.S9StoreSearch;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>Handles <see cref="HnmoMatchingCommand"/> (<c>F5 67</c>): Season 9 Party and Guild matching.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMatchingCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMatchingCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C2E85A17-4B90-4F3D-A6C1-9D0E7B52F481")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoMatchingCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Gets or sets the Season 9 check (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoMatchingCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!IsSeasonNineRealm() || player.SelectedCharacter is null || packet.Length < 5)
        {
            return;
        }

        HnmoMatchingCommand command = packet;
        await S9MatchingService.HandleAsync(player, command.Json).ConfigureAwait(false);
    }
}

/// <summary>Handles <see cref="HnmoStoreSearchRequest"/> (<c>F5 6A</c>): searches the open personal stores.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoStoreSearchRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoStoreSearchRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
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
        if (!HnmoMatchingCommandHandlerPlugIn.IsSeasonNineRealm() || player.SelectedCharacter is null || packet.Length < 5)
        {
            return;
        }

        HnmoStoreSearchRequest request = packet;
        await S9StoreSearchService.SearchAndSendAsync(player, request.Query).ConfigureAwait(false);
    }
}

/// <summary>Handles <see cref="HnmoMuRummyCommand"/> (<c>F5 6C</c>): server-authoritative MU Rummy actions.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMuRummyCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoMuRummyCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5F1B9D3A-8C42-4E70-9A14-3D2C6E8B1052")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoMuRummyCommandHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoMuRummyCommand.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || packet.Length < 5)
        {
            return;
        }

        HnmoMuRummyCommand command = packet;
        if (S6EventsPlugIn.Get(player.GameContext) is { } plugin)
        {
            await plugin.HandleRummyPacketAsync(player, command.Json).ConfigureAwait(false);
            return;
        }

        var message = S6EventsPlugIn.IsVietnamese(player)
            ? "Sự kiện Mu Rummy đang tắt."
            : "Mu Rummy is disabled on this server.";
        var disabledJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            action = "status",
            ok = false,
            enabled = false,
            error = "disabled",
            message,
            pieces = 0,
            requiredPieces = 24,
            decks = 0,
            active = false,
            rev = 0,
            score = 0,
            deckLeft = 0,
            rewardScoreFirst = 250,
            rewardScoreSecond = 400,
            hand = Array.Empty<object>(),
        });
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowMuRummyStateAsync(disabledJson)).ConfigureAwait(false);
    }
}
