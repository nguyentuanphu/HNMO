// <copyright file="ArchiveList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.NetworkAnalyzer;

using Microsoft.AspNetCore.Components;

/// <summary>Archived capture sessions list for the Network Analyzer (§2.6).</summary>
public sealed class ArchiveList : ComponentBase
{
    /// <summary>Gets or sets the archived sessions.</summary>
    [Parameter]
    public IReadOnlyList<object> Sessions { get; set; } = [];

    /// <summary>Gets or sets the selected session ID.</summary>
    [Parameter]
    public string? SelectedSessionId { get; set; }

    /// <summary>Gets or sets the download route prefix.</summary>
    [Parameter]
    public string DownloadRoute { get; set; } = "/api/network-archive";

    /// <summary>Gets or sets the selection callback.</summary>
    [Parameter]
    public EventCallback<string> OnSelect { get; set; }

    /// <summary>Gets or sets the delete callback.</summary>
    [Parameter]
    public EventCallback<string> OnDelete { get; set; }

    /// <summary>Gets or sets the refresh callback.</summary>
    [Parameter]
    public EventCallback OnRefresh { get; set; }
}
