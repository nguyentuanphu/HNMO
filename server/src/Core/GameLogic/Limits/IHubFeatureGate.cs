// <copyright file="IHubFeatureGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Knows which features the hub allows at this moment.</summary>
public interface IHubFeatureGate
{
    /// <summary>Determines whether a feature is allowed.</summary>
    /// <param name="feature">The key of the feature.</param>
    /// <returns><c>true</c> if so.</returns>
    bool IsAllowed(string feature);
}
