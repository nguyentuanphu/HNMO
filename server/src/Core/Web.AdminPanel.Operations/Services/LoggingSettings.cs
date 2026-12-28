// <copyright file="LoggingSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Snapshot of the <c>Serilog</c> configuration section in <c>appsettings.json</c> (§3.7).</summary>
public sealed class LoggingSettings
{
    /// <summary>Gets or sets the default minimum log level.</summary>
    public string DefaultLevel { get; set; } = LoggingConfigurationService.DefaultLevel;

    /// <summary>Gets the per-source minimum log-level overrides.</summary>
    public IReadOnlyList<LogLevelOverride> Overrides { get; init; } = [];

    /// <summary>Gets or sets the full indented JSON of the logging section.</summary>
    public string SectionJson { get; set; } = "{}";
}
