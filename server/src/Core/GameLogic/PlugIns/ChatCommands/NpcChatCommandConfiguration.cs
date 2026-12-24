// <copyright file="NpcChatCommandConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Configuration;

/// <summary>The settings of <see cref="NpcChatCommandPlugIn"/>.</summary>
public class NpcChatCommandConfiguration : RemoteWindowConfiguration
{
    /// <summary>Gets or sets the merchant.</summary>
    public MonsterDefinition? OpenMerchantNpc { get; set; }

    /// <summary>Gets or sets the number of the merchant, if none is chosen.</summary>
    public short NpcNumber { get; set; } = 250;
}
