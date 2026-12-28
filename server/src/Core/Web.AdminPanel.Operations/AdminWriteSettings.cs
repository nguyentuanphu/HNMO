// <copyright file="AdminWriteSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Write-safety limits for Admin Panel, REST, and MCP operations.</summary>
public class AdminWriteSettings
{
    /// <summary>Gets or sets a value indicating whether write operations are disabled.</summary>
    public bool ReadOnly { get; set; } = true;

    /// <summary>Gets or sets the maximum batch size for bulk operations.</summary>
    public int MaxBulkSize { get; set; } = 100;

    /// <summary>Gets or sets the maximum JSON length for panel plugin configuration updates.</summary>
    public int MaxPanelPluginConfigurationLength { get; set; } = 1_048_576;

    /// <summary>Gets or sets allowed plugin write keys per section.</summary>
    public Dictionary<string, string[]> AllowedPluginWrites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
