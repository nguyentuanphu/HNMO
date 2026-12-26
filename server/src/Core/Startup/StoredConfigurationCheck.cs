// <copyright file="StoredConfigurationCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Tables;
using Microsoft.Extensions.Logging;

/// <summary>Says at the start what the stored configuration doesn't have. The program goes on with the rest.</summary>
/// <param name="dataSource">Has the stored configuration.</param>
/// <param name="logger">The logger.</param>
public sealed class StoredConfigurationCheck(IDataSource<GameConfiguration> dataSource, ILogger<StoredConfigurationCheck> logger)
{
    /// <summary>The number of rows which the warning names. All of them are in the log at debug level.</summary>
    public const int NumberOfNames = 40;

    /// <summary>Checks the configuration.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var gaps = GameConfigurationCheck.FindGaps(await dataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false));
        if (gaps.Where(x => x.Rows.Count == 0).Select(x => x.Column is null ? x.Table : $"{x.Table}.{x.Column}").ToList() is { Count: > 0 } empty)
        {
            logger.LogWarning("The stored configuration has nothing in: {Tables}. The game runs without it.", string.Join(", ", empty));
        }

        foreach (var gap in gaps.Where(x => x.Rows.Count > 0))
        {
            logger.LogWarning(
                "{Count} stored rows of {Table} have no valid {Column}. The game runs without it: {Rows}{More}",
                gap.Rows.Count,
                gap.Table,
                gap.Column,
                string.Join("; ", gap.Rows.Take(NumberOfNames)),
                gap.Rows.Count > NumberOfNames ? "; …" : ".");
            foreach (var row in gap.Rows)
            {
                logger.LogDebug("No valid {Column}: {Row}", gap.Column, row);
            }
        }
    }
}
