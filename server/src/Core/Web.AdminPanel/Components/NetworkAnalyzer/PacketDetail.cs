// <copyright file="PacketDetail.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.NetworkAnalyzer;

using Microsoft.AspNetCore.Components;

/// <summary>Packet detail inspector component for the Network Analyzer (§2.6).</summary>
public sealed class PacketDetail : ComponentBase
{
    /// <summary>Gets or sets the selected packet.</summary>
    [Parameter]
    public object? Packet { get; set; }

    /// <summary>Gets or sets the client version string.</summary>
    [Parameter]
    public string? ClientVersion { get; set; }
}
