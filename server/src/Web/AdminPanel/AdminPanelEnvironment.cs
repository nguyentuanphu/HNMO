// <copyright file="AdminPanelEnvironment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel;

/// <summary>
/// Environment information about the admin panel.
/// </summary>
public static class AdminPanelEnvironment
{
    /// <summary>
    /// Gets a value indicating whether the hosting of the admin panel is embedded into an all-in-one deployment.
    /// </summary>
    public static bool IsHostingEmbedded { get; internal set; }

    /// <summary>
    /// Gets a value indicating whether Grafana is available under <c>/grafana/</c> to look at the logs, metrics and traces.
    /// </summary>
    /// <remarks>
    /// The distributed deployment always comes with it. The all-in-one deployment only
    /// when it exports its telemetry, see the docker compose file for monitoring.
    /// </remarks>
    public static bool IsGrafanaAvailable { get; internal set; } = true;

    /// <summary>
    /// Gets a value indicating whether the test tools are shown: the simulated bank top-ups, the test coin packages and
    /// the Stripe test cards (#506 Phase 2, i048). They only work in the test mode of HNMO (started with <c>-demo</c>,
    /// see <see cref="Operations.AdminAuditSettings.IsDemo"/>), so normal hosts never see them.
    /// </summary>
    public static bool AreTestToolsAvailable { get; internal set; }
}