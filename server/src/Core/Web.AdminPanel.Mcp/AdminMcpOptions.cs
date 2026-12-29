// <copyright file="AdminMcpOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using HNMO.Web.AdminPanel.Operations;

/// <summary>Configuration options for the Admin Panel MCP endpoint (§2.4.1).</summary>
public sealed class AdminMcpOptions : AdminWriteSettings
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "AdminPanel:Mcp";

    /// <summary>Environment variable overriding <see cref="Enabled"/>.</summary>
    public const string EnabledVariableName = "HNMO_MCP_ENABLED";

    /// <summary>Default MCP HTTP route.</summary>
    public const string DefaultPath = "/mcp";

    /// <summary>Gets or sets a value indicating whether the MCP endpoint is enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the per-key requests-per-minute rate limit.</summary>
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>Gets or sets the maximum allowed HTTP request body size in bytes for <c>/mcp</c>.</summary>
    public long MaxRequestBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets a value indicating whether plain HTTP is allowed on non-loopback hosts.</summary>
    public bool AllowPlainHttp { get; set; }

    /// <summary>Gets or sets the optional server-wide MCP tool-group allowlist.</summary>
    public string? AllowedToolGroups { get; set; }
}
