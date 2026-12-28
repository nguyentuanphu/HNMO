// <copyright file="AdminPanelEnvironment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

/// <summary>Host deployment flags for Admin Panel feature gating (§2.1).</summary>
public sealed class AdminPanelEnvironment
{
    /// <summary>Gets or sets a value indicating whether Admin Panel is embedded inside the game server host.</summary>
    public bool IsHostingEmbedded { get; set; }

    /// <summary>Gets or sets a value indicating whether demo/test tools are enabled.</summary>
    public bool AreTestToolsAvailable { get; set; }
}
