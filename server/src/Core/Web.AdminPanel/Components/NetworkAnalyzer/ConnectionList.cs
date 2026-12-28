// <copyright file="ConnectionList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.NetworkAnalyzer;

using Microsoft.AspNetCore.Components;

/// <summary>Active connections list for the Network Analyzer (§2.6).</summary>
public sealed class ConnectionList : ComponentBase
{
    /// <summary>Gets or sets the active connections.</summary>
    [Parameter]
    public IReadOnlyList<object> Connections { get; set; } = [];

    /// <summary>Gets or sets the selected connection ID.</summary>
    [Parameter]
    public string? SelectedConnectionId { get; set; }

    /// <summary>Gets or sets the selection callback.</summary>
    [Parameter]
    public EventCallback<string> OnSelect { get; set; }

    /// <summary>Gets or sets the disconnect callback.</summary>
    [Parameter]
    public EventCallback<string> OnDisconnect { get; set; }

    /// <summary>Gets or sets the refresh callback.</summary>
    [Parameter]
    public EventCallback OnRefresh { get; set; }
}
