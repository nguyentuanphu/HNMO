using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations.AdminPanel
{
    /// <summary>
    /// Adds <c>admin."AdminUserExternalLogin"</c> for explicit verified Google bindings and pending admin invitations.
    /// </summary>
    public partial class AddAdminUserExternalLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalLoginNotice",
                schema: "admin",
                table: "AdminUser",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AdminUserExternalLogin",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AdminUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ProviderSubject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    VerifiedEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    InvitePending = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LinkedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LinkedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastLoginAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ExpiresUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConsumedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminUserExternalLogin", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminUserExternalLogin_AdminUser_AdminUserId",
                        column: x => x.AdminUserId,
                        principalSchema: "admin",
                        principalTable: "AdminUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserExternalLogin_AdminUserId_Provider",
                schema: "admin",
                table: "AdminUserExternalLogin",
                columns: new[] { "AdminUserId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserExternalLogin_Provider_NormalizedEmail",
                schema: "admin",
                table: "AdminUserExternalLogin",
                columns: new[] { "Provider", "NormalizedEmail" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdminUserExternalLogin_Provider_ProviderSubject",
                schema: "admin",
                table: "AdminUserExternalLogin",
                columns: new[] { "Provider", "ProviderSubject" },
                unique: true,
                filter: "\"ProviderSubject\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminUserExternalLogin",
                schema: "admin");

            migrationBuilder.DropColumn(
                name: "ExternalLoginNotice",
                schema: "admin",
                table: "AdminUser");
        }
    }
}
