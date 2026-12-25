// <copyright file="ConfigurationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using Microsoft.EntityFrameworkCore;

/// <summary>Reads the configuration. What it loads isn't tracked.</summary>
/// <param name="options">The options.</param>
public class ConfigurationContext(DbContextOptions options) : EntityDataContext(options)
{
    /// <inheritdoc />
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.UseModel(CompleteModel).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
    }
}
