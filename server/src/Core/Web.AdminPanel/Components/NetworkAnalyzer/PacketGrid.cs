// <copyright file="PacketGrid.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.NetworkAnalyzer;

using Microsoft.AspNetCore.Components;

/// <summary>Packet grid component for the Network Analyzer (§2.6).</summary>
public sealed class PacketGrid : ComponentBase
{
    /// <summary>Default visible row count (15).</summary>
    public const int DefaultVisibleRowCount = 15;

    /// <summary>Default maximum retained packet count (500).</summary>
    public const int DefaultMaximumRowCount = 500;

    /// <summary>Gets or sets the visible row count.</summary>
    [Parameter]
    public int VisibleRowCount { get; set; } = DefaultVisibleRowCount;

    /// <summary>Gets or sets a value indicating whether auto-scroll is enabled.</summary>
    [Parameter]
    public bool AutoScroll { get; set; } = true;

    /// <summary>Gets or sets the maximum row count.</summary>
    [Parameter]
    public int MaximumRowCount { get; set; } = DefaultMaximumRowCount;

    /// <summary>Gets or sets the packets collection.</summary>
    [Parameter]
    public IReadOnlyList<object> Packets { get; set; } = [];
}
