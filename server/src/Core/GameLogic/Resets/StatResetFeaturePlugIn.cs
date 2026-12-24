// <copyright file="StatResetFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets characters spend their points anew.</summary>
/// <remarks>Unconfirmed: it's switched off at first.</remarks>
[Guid("0F1E2D3C-4B5A-6978-8C7D-6E5F4A3B2C1D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.StatResetFeaturePlugIn_Name), Description = nameof(PlugInResources.StatResetFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class StatResetFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<StatResetConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public StatResetConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new StatResetConfiguration();

    /// <summary>Finds the feature.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The feature; <c>null</c> if it's switched off.</returns>
    internal static StatResetFeaturePlugIn? Find(IGameContext gameContext) => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<StatResetFeaturePlugIn>();
}
