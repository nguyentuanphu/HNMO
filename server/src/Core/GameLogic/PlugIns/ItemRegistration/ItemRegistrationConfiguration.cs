// <copyright file="ItemRegistrationConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemRegistration;

/// <summary>The settings for registering items.</summary>
public class ItemRegistrationConfiguration
{
    /// <summary>Gets or sets the rules of the NPCs.</summary>
    public IList<NpcItemRegistrationRule> Rules { get; set; } = [];
}
