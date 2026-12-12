using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations.AdminPanel
{
    /// <summary>
    /// K3: the admin audit becomes an append-only hash chain. Each final entry gets its place in the chain
    /// (<c>ChainSequence</c>), the hash of the entry before it (<c>PrevHash</c>) and its own hash (<c>EntryHash</c>).
    /// A trigger refuses to change or delete a sealed entry, so the chained history can only grow. Unsealed rows (from
    /// before this migration, or still pending) can still be completed, and the log retention may archive and delete them.
    /// </summary>
    public partial class AddAdminAuditHashChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrevHash",
                schema: "admin",
                table: "AdminAuditEntry",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EntryHash",
                schema: "admin",
                table: "AdminAuditEntry",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry",
                column: "ChainSequence");

            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION admin."AdminAuditEntryAppendOnly"() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD."EntryHash" <> '' OR OLD."ChainSequence" <> 0 THEN
                        RAISE EXCEPTION 'admin audit entries are append-only: a sealed entry cannot change or be deleted' USING ERRCODE = 'insufficient_privilege';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER "AdminAuditEntryAppendOnly"
                    BEFORE UPDATE OR DELETE ON admin."AdminAuditEntry"
                    FOR EACH ROW EXECUTE FUNCTION admin."AdminAuditEntryAppendOnly"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS "AdminAuditEntryAppendOnly" ON admin."AdminAuditEntry";
                DROP FUNCTION IF EXISTS admin."AdminAuditEntryAppendOnly"();
                """);

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditEntry_ChainSequence",
                schema: "admin",
                table: "AdminAuditEntry");

            migrationBuilder.DropColumn(name: "ChainSequence", schema: "admin", table: "AdminAuditEntry");
            migrationBuilder.DropColumn(name: "EntryHash", schema: "admin", table: "AdminAuditEntry");
            migrationBuilder.DropColumn(name: "PrevHash", schema: "admin", table: "AdminAuditEntry");
        }
    }
}
