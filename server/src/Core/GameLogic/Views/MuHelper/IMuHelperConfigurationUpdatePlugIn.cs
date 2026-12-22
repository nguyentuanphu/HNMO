// <copyright file="IMuHelperConfigurationUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MuHelper;

/// <summary>
/// Shows the settings of the helper which plays for the player.
/// </summary>
public interface IMuHelperConfigurationUpdatePlugIn : IViewPlugIn
{
    /// <summary>Sends the saved settings.</summary>
    /// <param name="data">The settings.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateMuHelperConfigurationAsync(Memory<byte> data);
}
