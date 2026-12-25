// <copyright file="IUsesConfiguredKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using HNMO.DataModel.Configuration;

/// <summary>A plug-in which needs a certain skill or item of the configuration.</summary>
internal interface IUsesConfiguredKind
{
    /// <summary>Says what is missing.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The skill or item, or <c>null</c> if it's there.</returns>
    string? GetMissingKind(GameConfiguration configuration);
}
