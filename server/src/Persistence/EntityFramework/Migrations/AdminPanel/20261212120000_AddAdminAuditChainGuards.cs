using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations.AdminPanel
{
    /// <summary>
    /// K3: two more guards for the admin audit hash chain.
    /// <list type="bullet">
    /// <item><c>ChainSequence</c> becomes unique among sealed rows (unsealed rows all keep 0), so two rows can never take
    /// the same place in the chain, even if a writer skips the chain lock.</item>
    /// <item>A statement trigger refuses <c>TRUNCATE</c> of the audit table. The row trigger of
    /// <c>AddAdminAuditHashChain</c> refuses <c>DELETE</c> of sealed rows, but <c>TRUNCATE</c> doesn't fire row
    /// triggers, and an emptied (or shortened from the end) chain still verifies: the chain alone can't see it.</item>
    /// </list>
    /// A database superuser can still switch these triggers off; keep an external copy of the newest chain entry to
    /// detect that.
    /// </summary>
    public partial class AddAdminAuditChainGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry",
                column: "ChainSequence",
                unique: true,
                filter: "\"ChainSequence\" > 0");

            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION admin."AdminAuditEntryNoTruncate"() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'admin audit entries are append-only: the audit table cannot be truncated' USING ERRCODE = 'insufficient_privilege';
                END;
                $$;

                CREATE TRIGGER "AdminAuditEntryNoTruncate"
                    BEFORE TRUNCATE ON admin."AdminAuditEntry"
                    FOR EACH STATEMENT EXECUTE FUNCTION admin."AdminAuditEntryNoTruncate"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS "AdminAuditEntryNoTruncate" ON admin."AdminAuditEntry";
                DROP FUNCTION IF EXISTS admin."AdminAuditEntryNoTruncate"();
                """);

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry");

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry",
                column: "ChainSequence");
        }
    }
}
