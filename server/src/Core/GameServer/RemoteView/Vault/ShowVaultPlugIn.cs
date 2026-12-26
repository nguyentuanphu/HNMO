// <copyright file="ShowVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.Properties;

/// <summary>Opens the vault, by using other views.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowVaultPlugIn_Name), Description = nameof(PlugInResources.ShowVaultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("AA20C7AA-08AD-4FEC-9138-88BCDC690AFA")]
public class ShowVaultPlugIn(RemotePlayer player) : IShowVaultPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowVaultAsync()
    {
        if (player.Vault is not { } vault)
        {
            return;
        }

        await player.InvokeViewPlugInAsync<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(NpcWindow.VaultStorage)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowMerchantStoreItemListPlugIn>(x => x.ShowMerchantStoreItemListAsync([.. vault.Items], StoreKind.Normal)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateVaultMoneyPlugIn>(x => x.UpdateVaultMoneyAsync(true)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateVaultStatePlugIn>(x => x.UpdateStateAsync()).ConfigureAwait(false);
    }
}
