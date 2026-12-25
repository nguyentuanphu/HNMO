// <copyright file="GuildContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>The guilds, which have a schema of their own.</summary>
/// <param name="options">The options.</param>
public class GuildContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>Configures the tables of the guilds.</summary>
    /// <param name="modelBuilder">The builder.</param>
    internal static void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Guild>(guild =>
        {
            guild.Property(x => x.Name).HasMaxLength(8).IsRequired();
            guild.HasIndex(x => x.Name).IsUnique();
            guild.HasOne(x => x.RawHostility).WithMany().HasForeignKey(x => x.HostilityId);
            guild.HasOne(x => x.RawAllianceGuild).WithMany().HasForeignKey(x => x.AllianceGuildId);
            guild.HasMany(x => x.RawMembers).WithOne().HasForeignKey(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GuildMember>().Property(x => x.Id).ValueGeneratedNever();
    }

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.StoreLocalizedStrings();
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("guild");
        ConfigureModel(modelBuilder);
        modelBuilder.AddCharacterNames();
        modelBuilder.UseGuidV7Ids();
    }
}
