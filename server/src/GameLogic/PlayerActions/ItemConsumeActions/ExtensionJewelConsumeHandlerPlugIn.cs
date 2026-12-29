// <copyright file="ExtensionJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// The consume handler for the jewel of extension: it restores the durability of a lucky armor, which can't be
/// repaired for zen. An armor which is worn out completely can't be restored anymore.
/// </summary>
[Guid("C1D7F2B4-6A38-4E95-9F0D-83B5E61A7C42")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExtensionJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.ExtensionJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExtensionJewelConsumeHandlerPlugIn : ItemModifyConsumeHandlerPlugIn, ISupportCustomConfiguration<ExtensionJewelConsumeHandlerPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.JewelOfExtension;

    /// <inheritdoc />
    public ExtensionJewelConsumeHandlerPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ExtensionJewelConsumeHandlerPlugInConfiguration();

    /// <inheritdoc />
    protected override bool ModifyItem(Item item, IContext persistenceContext)
    {
        var maximum = item.GetMaximumDurabilityOfOnePiece();
        if (item.Definition?.IsLuckyArmor() is not true || item.Durability <= 0 || item.Durability >= maximum)
        {
            return false;
        }

        var restored = Math.Max(1, (this.Configuration ?? new ExtensionJewelConsumeHandlerPlugInConfiguration()).RestoredDurability);
        item.Durability = Math.Min(maximum, item.Durability + restored);
        return true;
    }
}
