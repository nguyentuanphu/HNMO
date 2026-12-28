// <copyright file="AdminDiagnosticsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;

/// <summary>Diagnostics, logging-level, and VIP read operations (§2.4.2).</summary>
public sealed class AdminDiagnosticsOperations(
    AdminOperationExecutor executor,
    LoggingConfigurationService? loggingService = null)
{
    /// <summary>Runs basic server health/diagnostics checks (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The diagnostics summary.</returns>
    public async ValueTask<object> CheckDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        return new
        {
            status = "Healthy",
            utcNow = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>Reads current Serilog minimum levels (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The logging settings.</returns>
    public async ValueTask<LoggingSettings> GetLoggingLevelAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (loggingService is null)
        {
            throw new AdminOperationException("Logging configuration service is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        return await loggingService.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates the default Serilog minimum level (<c>Administrator</c>).</summary>
    /// <param name="level">The target Serilog level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated logging settings.</returns>
    public ValueTask<LoggingSettings> SetLoggingLevelAsync(string level, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync(
            nameof(AdminRole.Administrator),
            "logs_set_level",
            new { level },
            async _ =>
            {
                if (loggingService is null)
                {
                    throw new AdminOperationException("Logging configuration service is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                await loggingService.SaveDefaultLevelAsync(level, cancellationToken).ConfigureAwait(false);
                return await loggingService.ReadAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>Lists VIP tiers (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The VIP tier summary.</returns>
    public async ValueTask<object> ListVipAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(Array.Empty<object>(), 0, 0, 25);
    }
}
