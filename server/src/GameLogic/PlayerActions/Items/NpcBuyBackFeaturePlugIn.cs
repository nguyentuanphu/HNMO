// <copyright file="NpcBuyBackFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Admin-panel configurable feature plugin for NPC Buy-Back (on/off, max retained items, retention TTL, price multiplier).
/// Read live by <see cref="NpcBuyBackService"/> without requiring a server restart.
/// </summary>
[PlugIn]
[Display(Name = "NPC Buy-Back", Description = "Lets players buy back items recently sold to NPC merchants (on/off, max items, retention time, price factor).")]
[Guid("D7B4E210-8A5C-4F19-9E23-6B1D4A7C0F82")]
public sealed class NpcBuyBackFeaturePlugIn
    : IFeaturePlugIn,
      ISupportCustomConfiguration<NpcBuyBackConfig>,
      ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public NpcBuyBackConfig? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new NpcBuyBackConfig();
}
