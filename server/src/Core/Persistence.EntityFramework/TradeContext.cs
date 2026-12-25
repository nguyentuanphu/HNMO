// <copyright file="TradeContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Stores the items of a trade. It doesn't know their storages, only the identifiers of them.</summary>
/// <param name="options">The options.</param>
public class TradeContext(DbContextOptions options) : AccountContext(options)
{
    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Ignore<ItemStorage>();
    }
}
