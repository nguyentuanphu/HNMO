// <copyright file="HnmoAccountLanguageHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles <see cref="HnmoAccountLanguage"/> (<c>F5 70</c>): aligns the session culture and
/// persisted account language with the language chosen in the web or desktop game UI.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAccountLanguageHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoAccountLanguageHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7F2B4E91-5A3D-48C2-9E16-3C8B2D4F9A10")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoAccountLanguageHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoAccountLanguage.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.Account is null
            || !player.PlayerState.CurrentState.IsLoggedIn()
            || packet.Length < HnmoAccountLanguage.Length)
        {
            return;
        }

        var message = new HnmoAccountLanguage(packet);
        await AccountLanguagePreferences.ApplyAsync(player, message.Language).ConfigureAwait(false);
    }
}
