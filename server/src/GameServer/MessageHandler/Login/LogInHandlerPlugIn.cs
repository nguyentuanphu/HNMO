// <copyright file="LogInHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Login;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Packet handler for login packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogInHandlerPlugIn_Name), Description = nameof(PlugInResources.LogInHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A816FE5-809B-4D42-AF9F-1929FABD3295")]
[BelongsToGroup(LogInOutGroup.GroupKey)]
public class LogInHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 2.0);

    private readonly ISpanDecryptor _decryptor = new Xor3Decryptor(0);

    private readonly LoginAction _loginAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => LoginLongPassword.SubCode;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        if (packet.Length >= LoginLongPassword.Length)
        {
            LoginLongPassword message = packet;
            await this.HandleLoginAsync(player, this.Decrypt(message.Username), this.Decrypt(message.Password), message.TickCount, ClientVersionResolver.Resolve(message.ClientVersion)).ConfigureAwait(false);
        }
        else if (packet.Length >= LoginShortPassword.Length)
        {
            LoginShortPassword message = packet;
            await this.HandleLoginAsync(player, this.Decrypt(message.Username), this.Decrypt(message.Password), message.TickCount, ClientVersionResolver.Resolve(message.ClientVersion)).ConfigureAwait(false);
        }
        else if (packet.Length >= Login075.Length)
        {
            // we have some version like 0.75 which just uses three bytes as version identifier
            Login075 message = packet;
            await this.HandleLoginAsync(player, this.Decrypt(message.Username), this.Decrypt(message.Password), message.TickCount, ClientVersionResolver.Resolve(message.ClientVersion)).ConfigureAwait(false);
        }
        else
        {
            // Ignore truncated login frames instead of decoding past packet bounds.
            return;
        }
    }

    private string Decrypt(Span<byte> stringSpan)
    {
        this._decryptor.Decrypt(stringSpan);
        return stringSpan.ExtractString(0, stringSpan.Length, Encoding.UTF8);
    }

    private async ValueTask HandleLoginAsync(Player player, string username, string password, uint tickCount, ClientVersion version)
    {
        if (player.Logger.IsEnabled(LogLevel.Debug))
        {
            player.Logger.LogDebug($"User tries to log in. username:{username}, version:{version}, tickCount:{tickCount} ");
        }

        await this._loginAction.LoginAsync(player, username, password).ConfigureAwait(false);
        if (player is RemotePlayer remotePlayer)
        {
            // Set Version in RemotePlayer so that the right plugins will be selected
            remotePlayer.ClientVersion = version;
        }
    }
}