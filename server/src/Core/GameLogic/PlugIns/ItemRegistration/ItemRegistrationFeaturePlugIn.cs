// <copyright file="ItemRegistrationFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemRegistration;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Lets players register items at NPCs. By default, the Golden Archer gives 5,000,000 Zen for each Rena.</summary>
[Guid("E3D4C5B6-A789-4012-B345-C67890D1E2F3")]
[PlugIn]
public class ItemRegistrationFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ItemRegistrationConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ItemRegistrationConfiguration? Configuration { get; set; } = CreateDefault();

    /// <inheritdoc />
    public object CreateDefaultConfig() => CreateDefault();

    private static ItemRegistrationConfiguration CreateDefault() => new()
    {
        Rules = [new() { NpcNumber = 236, AcceptedItemGroup = 14, AcceptedItemNumber = 21, RequiredItemsCount = 1, RewardZen = 5_000_000 }],
    };
}
