using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations.AdminPanel
{
    /// <summary>
    /// API keys can have an end. Keys which exist already get none, so they go on working.
    /// </summary>
    /// <remarks>
    /// The role tables are in the model since they were added, but <c>AdminRbacMigration</c> makes them. They are in
    /// the snapshot from here on, and this migration leaves them alone.
    /// </remarks>
    public partial class AddApiKeyExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                schema: "admin",
                table: "ApiKey",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                schema: "admin",
                table: "ApiKey");
        }
    }
}
