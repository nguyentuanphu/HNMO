// <copyright file="HnmoGremoryCaseHandlerPlugIns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameServer.Properties;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>Handles <see cref="HnmoGremoryCaseRequest"/> (<c>F5 61</c>): sends the Gremory Case list.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGremoryCaseRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGremoryCaseRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5E2A9C71-3D84-4B6F-A1E5-0C7B92D4F638")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoGremoryCaseRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoGremoryCaseRequest.SubCode;

    /// <summary>Gets or sets the Season 9 check (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || player.Account is null)
        {
            return;
        }

        if (!IsSeasonNineRealm())
        {
            var entries = await GremoryCaseStore.ListAsync(
                player.GameContext.PersistenceContextProvider,
                player.GameContext.Configuration,
                player.Account.GetId(),
                player.SelectedCharacter.GetId(),
                player.Logger).ConfigureAwait(false);
            if (entries.Count == 0)
            {
                return;
            }
        }

        await GremoryCaseService.SendListAsync(player).ConfigureAwait(false);
    }
}

/// <summary>Handles <see cref="HnmoGremoryCaseClaim"/> (<c>F5 63</c>): claims one reward.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoGremoryCaseClaimHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoGremoryCaseClaimHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A87D3F10-52C6-4E9B-8D24-6B1F0E7C95A3")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoGremoryCaseClaimHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoGremoryCaseClaim.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || player.Account is null || packet.Length < HnmoGremoryCaseClaim.Length)
        {
            return;
        }

        var claim = new HnmoGremoryCaseClaim(packet);
        if (!TryReadId(claim.RewardId, out var rewardId))
        {
            return;
        }

        if (!HnmoGremoryCaseRequestHandlerPlugIn.IsSeasonNineRealm())
        {
            var entries = await GremoryCaseStore.ListAsync(
                player.GameContext.PersistenceContextProvider,
                player.GameContext.Configuration,
                player.Account.GetId(),
                player.SelectedCharacter.GetId(),
                player.Logger).ConfigureAwait(false);
            if (!entries.Any(e => e.Id == rewardId))
            {
                return;
            }
        }

        var auth = claim.AuthCode;
        await GremoryCaseService.ClaimAsync(player, rewardId, auth > int.MaxValue ? 0 : (int)auth).ConfigureAwait(false);
    }

    /// <summary>Reads a reward id: the 16 bytes of its 32 hex digits, in written order.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="id">The id.</param>
    /// <returns><c>true</c> when read.</returns>
    internal static bool TryReadId(ReadOnlySpan<byte> bytes, out Guid id)
    {
        id = Guid.Empty;
        return bytes.Length == 16 && Guid.TryParseExact(Convert.ToHexString(bytes), "N", out id) && id != Guid.Empty;
    }
}
