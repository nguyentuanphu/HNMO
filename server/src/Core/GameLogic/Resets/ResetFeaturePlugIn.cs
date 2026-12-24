// <copyright file="ResetFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets characters begin again at a low level, and gives them points for it.</summary>
/// <remarks>Unconfirmed: it's switched off at first.</remarks>
[Guid("6A9D585D-79D7-4674-B6EA-7E87392FA501")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetFeaturePlugIn_Name), Description = nameof(PlugInResources.ResetFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ResetFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ResetConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public ResetConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ResetConfiguration();

    /// <summary>Finds the feature.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The feature; <c>null</c> if it's switched off.</returns>
    internal static ResetFeaturePlugIn? Find(IGameContext gameContext) => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<ResetFeaturePlugIn>();
}
