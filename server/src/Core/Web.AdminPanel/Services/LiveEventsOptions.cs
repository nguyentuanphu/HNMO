// <copyright file="LiveEventsOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Configuration options controlling access to the read-only live-events feed.</summary>
public sealed class LiveEventsOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "AdminPanel:LiveEvents";

    /// <summary>Gets or sets a value indicating whether callers must be authenticated with at least the <c>Viewer</c> role. Defaults to <c>true</c>.</summary>
    public bool RequireAuthenticatedViewer { get; set; } = true;
}
