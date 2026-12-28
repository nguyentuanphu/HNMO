// <copyright file="StorageType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

/// <summary>Supported item grid storage categories.</summary>
public enum StorageType
{
    /// <summary>NPC merchant shop grid.</summary>
    Merchant,

    /// <summary>Main character inventory grid (8x8).</summary>
    Inventory,

    /// <summary>Character inventory extension grid (8x4).</summary>
    InventoryExtension,

    /// <summary>Character personal store grid (8x4).</summary>
    PersonalStore,

    /// <summary>Account vault grid (8x15).</summary>
    Vault,

    /// <summary>Account vault extension grid (8x15).</summary>
    VaultExtension,
}
