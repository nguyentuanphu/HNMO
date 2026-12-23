// <copyright file="FeaturePlugInContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Finds the features which are switched on.</summary>
/// <param name="plugInManager">The plug-ins.</param>
public sealed class FeaturePlugInContainer(PlugInManager plugInManager)
{
    /// <summary>Gets a feature.</summary>
    /// <typeparam name="T">The type of the feature.</typeparam>
    /// <returns>The feature; <c>null</c> if it's switched off or unknown.</returns>
    public T? GetPlugIn<T>()
        where T : class, IFeaturePlugIn => plugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<T>().FirstOrDefault();
}
