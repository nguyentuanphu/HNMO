// <copyright file="MuHelperSettingsInitializationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameServer.Properties;

/// <summary>Reads the settings of the helper when a character comes into the world, and sends them to the client.</summary>
/// <remarks>Players who play on without a client keep their settings.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperSettingsInitializationPlugIn_Name), Description = nameof(PlugInResources.MuHelperSettingsInitializationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E2306042-8484-4082-9421-7D2DC03F7D51")]
public class MuHelperSettingsInitializationPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (player is OfflinePlayer || previousState != PlayerState.CharacterSelection || currentState != PlayerState.EnteredWorld)
        {
            return default;
        }

        var data = player.SelectedCharacter?.MuHelperConfiguration;
        player.MuHelperSettings = MuHelperSettingsSerializer.TryDeserialize(data);
        return data is null ? default : player.InvokeViewPlugInAsync<IMuHelperConfigurationUpdatePlugIn>(x => x.UpdateMuHelperConfigurationAsync(data));
    }
}
