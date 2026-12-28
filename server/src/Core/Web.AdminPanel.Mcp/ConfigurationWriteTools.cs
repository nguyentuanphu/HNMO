// <copyright file="ConfigurationWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

/// <summary>MCP write tools backed by <see cref="ConfigurationWriteOperations"/> (§2.4.2).</summary>
public sealed class ConfigurationWriteTools(
    ConfigurationWriteOperations configOps,
    ILogger<ConfigurationWriteTools> logger)
{
    /// <summary>Updates global normal and master experience rates (<c>Administrator</c>).</summary>
    /// <param name="experienceRate">The normal experience rate.</param>
    /// <param name="masterExperienceRate">The master experience rate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationWriteOperations), nameof(ConfigurationWriteOperations.SetRatesAsync))]
    public Task<CallToolResult> RatesSetAsync(float experienceRate, float masterExperienceRate, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(() => configOps.SetRatesAsync(experienceRate, masterExperienceRate, cancellationToken).AsTask(), logger);
}
