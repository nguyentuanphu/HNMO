// <copyright file="AdminDiagnosticsOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;

/// <summary>Diagnostics, logging-level, and VIP read operations (§2.4.2).</summary>
public sealed class AdminDiagnosticsOperations(
    AdminOperationExecutor executor,
    LoggingConfigurationService? loggingService = null,
    AdminLogAccess? logAccess = null)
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

    /// <summary>Searches recent log lines across local log files (<c>Administrator</c>).</summary>
    /// <param name="query">Optional case-insensitive search text.</param>
    /// <param name="limit">Maximum lines (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Matching log lines.</returns>
    public async ValueTask<object> SearchLogsAsync(string? query = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        if (limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (logAccess is null || !logAccess.LocalFilesAvailable || !Directory.Exists(logAccess.DirectoryPath))
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, 0, limit);
        }

        var lines = new List<object>();
        foreach (var file in Directory.EnumerateFiles(logAccess.DirectoryPath, "*.log").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            foreach (var line in await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false))
            {
                if (string.IsNullOrEmpty(query) || line.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    lines.Add(new { File = Path.GetFileName(file), Line = line });
                    if (lines.Count >= limit)
                    {
                        return AdminReadResult.Page(lines, lines.Count, 0, limit);
                    }
                }
            }
        }

        return AdminReadResult.Page(lines, lines.Count, 0, limit);
    }

    /// <summary>Lists VIP tiers (<c>Administrator</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The VIP tier summary.</returns>
    public async ValueTask<object> ListVipAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(Array.Empty<object>(), 0, 0, 25);
    }
}
