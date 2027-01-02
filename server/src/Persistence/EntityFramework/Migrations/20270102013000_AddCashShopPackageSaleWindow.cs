using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class AddCashShopPackageSaleWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SaleEndUtc",
                schema: "config",
                table: "CashShopPackage",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SaleStartUtc",
                schema: "config",
                table: "CashShopPackage",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SaleEndUtc",
                schema: "config",
                table: "CashShopPackage");

            migrationBuilder.DropColumn(
                name: "SaleStartUtc",
                schema: "config",
                table: "CashShopPackage");
        }
    }
}
