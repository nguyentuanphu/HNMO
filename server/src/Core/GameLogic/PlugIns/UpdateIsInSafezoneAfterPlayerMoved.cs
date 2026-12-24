// <copyright file="UpdateIsInSafezoneAfterPlayerMoved.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Notes whether the place of a player is safe, which changes how it recovers.</summary>
[Guid("396617CA-954A-45A1-A6DB-1AA65309A03D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateIsInSafezoneAfterPlayerMoved_Name), Description = nameof(PlugInResources.UpdateIsInSafezoneAfterPlayerMoved_Description), ResourceType = typeof(PlugInResources))]
public class UpdateIsInSafezoneAfterPlayerMoved : IAttackableMovedPlugIn
{
    /// <inheritdoc />
    public ValueTask AttackableMovedAsync(IAttackable attackable)
    {
        (attackable as Player)?.UpdateIsInSafezone();
        return default;
    }
}
