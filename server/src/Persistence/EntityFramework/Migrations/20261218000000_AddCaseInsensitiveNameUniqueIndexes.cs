// <copyright file="20261218000000_AddCaseInsensitiveNameUniqueIndexes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations
{
    /// <summary>
    /// Tracks the rollout of case-insensitive PostgreSQL unique indexes on player <c>Account.LoginName</c>
    /// (<c>ix_account_login_name_lower</c>), <c>Character.Name</c> (<c>ix_character_name_lower</c>), and
    /// <c>Guild.Name</c> (<c>ix_guild_name_lower</c>). Creation runs non-transactionally with <c>CONCURRENTLY</c>,
    /// <c>INVALID</c> recovery, and duplicate scanning inside <see cref="PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync"/>.
    /// </summary>
    public partial class AddCaseInsensitiveNameUniqueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "SELECT 1; -- Case-insensitive unique indexes applied CONCURRENTLY outside transactions by PostgresBootstrap.",
                suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                $"DROP INDEX CONCURRENTLY IF EXISTS guild.{PostgresBootstrap.GuildNameLowerIndexName};",
                suppressTransaction: true);
            migrationBuilder.Sql(
                $"DROP INDEX CONCURRENTLY IF EXISTS data.{PostgresBootstrap.CharacterNameLowerIndexName};",
                suppressTransaction: true);
            migrationBuilder.Sql(
                $"DROP INDEX CONCURRENTLY IF EXISTS data.{PostgresBootstrap.AccountLoginLowerIndexName};",
                suppressTransaction: true);
        }
    }
}
