// <copyright file="UpdatePetCommandManagerOnItemMovePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Starts to lead the dark raven when it's put on, and ends when it's taken off.</summary>
[Guid("E25CBAE0-CFD2-4BAF-9178-4FBD90F26E4B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdatePetCommandManagerOnItemMovePlugIn_Name), Description = nameof(PlugInResources.UpdatePetCommandManagerOnItemMovePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class UpdatePetCommandManagerOnItemMovePlugIn : IItemMovedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemMovedAsync(Player player, Item item)
    {
        RavenCommandManager.Update(player);
        return default;
    }
}
