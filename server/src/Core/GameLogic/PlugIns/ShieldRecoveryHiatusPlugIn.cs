// <copyright file="ShieldRecoveryHiatusPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Counts how long the shield of each player was left alone. Without this plug-in it never recovers by itself outside of safe places.</summary>
[Guid("7B4A9E2D-C1F5-48E3-A6B2-1E7D4C8F3A5B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShieldRecoveryHiatusPlugIn_Name), Description = nameof(PlugInResources.ShieldRecoveryHiatusPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ShieldRecoveryHiatusPlugIn : PlayerTaskPlugInBase
{
    /// <inheritdoc />
    protected override ValueTask UpdateAsync(Player player)
    {
        player.UpdateShieldRecovery();
        return default;
    }
}
