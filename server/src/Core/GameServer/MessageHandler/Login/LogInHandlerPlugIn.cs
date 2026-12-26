// <copyright file="LogInHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Xor;

/// <summary>Lets a player log in with a name and a password. There are three packets for it, which differ in their length.</summary>
/// <remarks>The version of a client which only sends three bytes for it isn't known, so it counts as the default one.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogInHandlerPlugIn_Name), Description = nameof(PlugInResources.LogInHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A816FE5-809B-4D42-AF9F-1929FABD3295")]
[BelongsToGroup(LogInOutGroup.GroupKey)]
public class LogInHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 2);
    private readonly LoginAction _action = new();

    /// <inheritdoc />
    public override byte Key => LoginLongPassword.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => Login075.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (!this._limiter.TryTake(player))
        {
            return;
        }

        var (name, password, version) = Read(packet);
        await this._action.LoginAsync(player, name, password).ConfigureAwait(false);

        // The answer still goes to the version with which the client has connected.
        if (player is RemotePlayer remotePlayer)
        {
            remotePlayer.ClientVersion = version;
        }
    }

    private static (string Name, string Password, ClientVersion Version) Read(Memory<byte> packet)
    {
        if (packet.Length >= LoginLongPassword.Length)
        {
            LoginLongPassword message = packet;
            return (Decrypt(message.Username), Decrypt(message.Password), ClientVersionResolver.Resolve(message.ClientVersion));
        }

        if (packet.Length >= LoginShortPassword.Length)
        {
            LoginShortPassword message = packet;
            return (Decrypt(message.Username), Decrypt(message.Password), ClientVersionResolver.Resolve(message.ClientVersion));
        }

        Login075 oldMessage = packet;
        return (Decrypt(oldMessage.Username), Decrypt(oldMessage.Password), ClientVersionResolver.Resolve(oldMessage.ClientVersion));
    }

    private static string Decrypt(Span<byte> text)
    {
        new Xor3Decryptor().Decrypt(text);
        return text.ExtractString(Encoding.UTF8);
    }
}
