using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations
{
    /// <summary>
    /// One-time 1.1.0 data migration: upgrades saved MU Helper blobs whose hunting range
    /// (low nibble of byte 2) is strictly <c>0</c> to <c>6</c>. Leaves <c>1..6</c>, the pickup
    /// range (high nibble of byte 2), every other byte, and null/short blobs untouched.
    /// Recorded in EF Core's migration history table in the same transaction.
    /// </summary>
    public partial class UpgradeMuHelperHuntingRangeZeroToSix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE data."Character"
                SET "MuHelperConfiguration" = set_byte("MuHelperConfiguration", 2, (get_byte("MuHelperConfiguration", 2) & 240) | 6)
                WHERE "MuHelperConfiguration" IS NOT NULL
                  AND octet_length("MuHelperConfiguration") >= 257
                  AND (get_byte("MuHelperConfiguration", 2) & 15) = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // One-way data migration: we cannot distinguish a character upgraded from 0 from one that already chose 6.
        }
    }
}
