// <copyright file="FriendContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>The friends, which have a schema of their own.</summary>
/// <param name="options">The options.</param>
public class FriendContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>Configures the table of the friends.</summary>
    /// <param name="modelBuilder">The builder.</param>
    internal static void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.Entity<Friend>().HasAlternateKey(x => new { x.CharacterId, x.FriendId });

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("friend");
        ConfigureModel(modelBuilder);
        modelBuilder.AddCharacterNames();
        modelBuilder.UseGuidV7Ids();
    }
}
