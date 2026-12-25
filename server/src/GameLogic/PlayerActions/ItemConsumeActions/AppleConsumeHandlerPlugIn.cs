// -----------------------------------------------------------------------
// <copyright file="AppleConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for apples.
/// </summary>
[Guid("58518298-42BC-48D1-AB07-17A9D83A2103")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AppleConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.AppleConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AppleConsumeHandlerPlugIn : HealthPotionConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.Apple;

    /// <inheritdoc/>
    protected override int Multiplier => 0;

    /// <inheritdoc />
    /// <remarks>
    /// The multiplier of 0 only gives the additional recover, which is reduced by the character level: without a percentage,
    /// an apple would heal nothing from level 50 on. The original apple heals 10 % of the maximum health.
    /// </remarks>
    public override object CreateDefaultConfig()
    {
        var configuration = (RecoverConsumeHandlerConfiguration)base.CreateDefaultConfig();
        configuration.TotalRecoverPercentage = 10;
        return configuration;
    }
}