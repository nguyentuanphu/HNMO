// <copyright file="MuHelperSaveDataRequestHandlerPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView.MuHelper;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Keeps the settings of the helper.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperSaveDataRequestHandlerPlugin_Name), Description = nameof(PlugInResources.MuHelperSaveDataRequestHandlerPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("493B12F2-5115-4587-B0CF-B1E4F9B77249")]
public class MuHelperSaveDataRequestHandlerPlugin : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <summary>The maximum accepted size for a serialized helper configuration payload.</summary>
    public const int MaximumConfigurationBytes = 1024;

    private readonly UpdateMuHelperConfigurationAction _action = new();

    /// <inheritdoc />
    public override byte Key => MuHelperSaveDataRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => MuHelperSaveDataRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length > MaximumConfigurationBytes)
        {
            return;
        }

        var data = ((MuHelperSaveDataRequest)packet).HelperData.ToArray();
        if (MuHelperSettingsSerializer.TryDeserialize(data) is not { } settings)
        {
            return;
        }

        await this._action.SaveDataAsync(player, data).ConfigureAwait(false);
        player.MuHelperSettings = settings;
    }
}
