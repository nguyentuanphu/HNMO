// <copyright file="ShowMessagePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows messages of the server.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMessagePlugIn_Name), Description = nameof(PlugInResources.ShowMessagePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E294F4CE-F2C6-4A92-8CD0-40D8D5AFAE66")]
public class ShowMessagePlugIn(RemotePlayer player) : IShowMessagePlugIn
{
    /// <summary>The longest text of one packet. With what comes before and behind it, such a packet has the greatest possible length.</summary>
    private const int MaximumBytes = 241;

    private const string Prefix = "000000000";

    /// <inheritdoc />
    public async ValueTask ShowMessageAsync(string message, MessageType messageType)
    {
        var isSeasonal = player.ClientVersion.Season > 0;
        for (var rest = message; !string.IsNullOrEmpty(rest);)
        {
            var length = Encoding.UTF8.GetCharacterCountOfMaxByteCount(rest, MaximumBytes);
            await this.SendAsync(rest[..length], messageType, isSeasonal).ConfigureAwait(false);
            rest = rest[length..];
        }
    }

    private ValueTask SendAsync(string text, MessageType type, bool isSeasonal) => (type, isSeasonal) switch
    {
        (MessageType.SlideNotice, true) => player.Connection.SendSlideNoticeAsync(0, uint.MaxValue, 0, text),
        (MessageType.SlideNotice, false) => player.Connection.SendServerMessageAsync(ServerMessage.MessageType.GoldenCenter, text),
        (_, true) => player.Connection.SendServerMessageAsync((ServerMessage.MessageType)type, Prefix + text),
        _ => player.Connection.SendServerMessageAsync((ServerMessage.MessageType)type, text),
    };
}
