// <copyright file="IApplyKeyConfigurationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Sends the key configuration of the character.
/// </summary>
public interface IApplyKeyConfigurationPlugIn : IViewPlugIn
{
    /// <summary>Sends the saved key configuration.</summary>
    /// <returns>The task.</returns>
    ValueTask ApplyKeyConfigurationAsync();
}
