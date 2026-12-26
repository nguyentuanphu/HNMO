using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HNMO.Persistence.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class WeightedValueTablesAndCraftingFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ResultItemExcellentOptionCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResultItemLevelTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResultItemSocketCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SocketCountTableId",
                schema: "config",
                table: "ItemDefinition",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "ExcellentOptionChance",
                schema: "config",
                table: "ItemCraftingResultItem",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "LevelAfterFail",
                schema: "config",
                table: "ItemCraftingRequiredItem",
                type: "smallint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<int>(
                name: "IntroducedIn",
                schema: "config",
                table: "ItemCrafting",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SocketCountTableId",
                schema: "config",
                table: "DropItemGroup",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LordsMixCount",
                schema: "data",
                table: "CastleSiegeData",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LordsMixCountDate",
                schema: "data",
                table: "CastleSiegeData",
                type: "timestamp with time zone",
                nullable: true);

            // On for every existing server: a host who doesn't want the mix switches it off.
            migrationBuilder.AddColumn<bool>(
                name: "LordsMixEnabled",
                schema: "config",
                table: "CastleSiegeConfiguration",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "LordsMixLimit",
                schema: "config",
                table: "CastleSiegeConfiguration",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "LordsMixLimitPeriod",
                schema: "config",
                table: "CastleSiegeConfiguration",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "WeightedValueTable",
                schema: "config",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GameConfigurationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeightedValueTable", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WeightedValueTable_GameConfiguration_GameConfigurationId",
                        column: x => x.GameConfigurationId,
                        principalSchema: "config",
                        principalTable: "GameConfiguration",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WeightedValue",
                schema: "config",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WeightedValueTableId = table.Column<Guid>(type: "uuid", nullable: true),
                    Value = table.Column<int>(type: "integer", nullable: false),
                    Weight = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeightedValue", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WeightedValue_WeightedValueTable_WeightedValueTableId",
                        column: x => x.WeightedValueTableId,
                        principalSchema: "config",
                        principalTable: "WeightedValueTable",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SimpleCraftingSettings_ResultItemExcellentOptionCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemExcellentOptionCountTableId");

            migrationBuilder.CreateIndex(
                name: "IX_SimpleCraftingSettings_ResultItemLevelTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemLevelTableId");

            migrationBuilder.CreateIndex(
                name: "IX_SimpleCraftingSettings_ResultItemSocketCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemSocketCountTableId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemDropItemGroup_SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup",
                column: "SocketCountTableId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemDefinition_SocketCountTableId",
                schema: "config",
                table: "ItemDefinition",
                column: "SocketCountTableId");

            migrationBuilder.CreateIndex(
                name: "IX_DropItemGroup_SocketCountTableId",
                schema: "config",
                table: "DropItemGroup",
                column: "SocketCountTableId");

            migrationBuilder.CreateIndex(
                name: "IX_WeightedValue_WeightedValueTableId",
                schema: "config",
                table: "WeightedValue",
                column: "WeightedValueTableId");

            migrationBuilder.CreateIndex(
                name: "IX_WeightedValueTable_GameConfigurationId",
                schema: "config",
                table: "WeightedValueTable",
                column: "GameConfigurationId");

            migrationBuilder.AddForeignKey(
                name: "FK_DropItemGroup_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "DropItemGroup",
                column: "SocketCountTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ItemDefinition_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "ItemDefinition",
                column: "SocketCountTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ItemDropItemGroup_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup",
                column: "SocketCountTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemExcelle~",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemExcellentOptionCountTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemLevelTa~",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemLevelTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemSocketC~",
                schema: "config",
                table: "SimpleCraftingSettings",
                column: "ResultItemSocketCountTableId",
                principalSchema: "config",
                principalTable: "WeightedValueTable",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DropItemGroup_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "DropItemGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemDefinition_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "ItemDefinition");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemDropItemGroup_WeightedValueTable_SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemExcelle~",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemLevelTa~",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_SimpleCraftingSettings_WeightedValueTable_ResultItemSocketC~",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropTable(
                name: "WeightedValue",
                schema: "config");

            migrationBuilder.DropTable(
                name: "WeightedValueTable",
                schema: "config");

            migrationBuilder.DropIndex(
                name: "IX_SimpleCraftingSettings_ResultItemExcellentOptionCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropIndex(
                name: "IX_SimpleCraftingSettings_ResultItemLevelTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropIndex(
                name: "IX_SimpleCraftingSettings_ResultItemSocketCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropIndex(
                name: "IX_ItemDropItemGroup_SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup");

            migrationBuilder.DropIndex(
                name: "IX_ItemDefinition_SocketCountTableId",
                schema: "config",
                table: "ItemDefinition");

            migrationBuilder.DropIndex(
                name: "IX_DropItemGroup_SocketCountTableId",
                schema: "config",
                table: "DropItemGroup");

            migrationBuilder.DropColumn(
                name: "ResultItemExcellentOptionCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropColumn(
                name: "ResultItemLevelTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropColumn(
                name: "ResultItemSocketCountTableId",
                schema: "config",
                table: "SimpleCraftingSettings");

            migrationBuilder.DropColumn(
                name: "SocketCountTableId",
                schema: "config",
                table: "ItemDropItemGroup");

            migrationBuilder.DropColumn(
                name: "SocketCountTableId",
                schema: "config",
                table: "ItemDefinition");

            migrationBuilder.DropColumn(
                name: "ExcellentOptionChance",
                schema: "config",
                table: "ItemCraftingResultItem");

            migrationBuilder.DropColumn(
                name: "LevelAfterFail",
                schema: "config",
                table: "ItemCraftingRequiredItem");

            migrationBuilder.DropColumn(
                name: "IntroducedIn",
                schema: "config",
                table: "ItemCrafting");

            migrationBuilder.DropColumn(
                name: "SocketCountTableId",
                schema: "config",
                table: "DropItemGroup");

            migrationBuilder.DropColumn(
                name: "LordsMixCount",
                schema: "data",
                table: "CastleSiegeData");

            migrationBuilder.DropColumn(
                name: "LordsMixCountDate",
                schema: "data",
                table: "CastleSiegeData");

            migrationBuilder.DropColumn(
                name: "LordsMixEnabled",
                schema: "config",
                table: "CastleSiegeConfiguration");

            migrationBuilder.DropColumn(
                name: "LordsMixLimit",
                schema: "config",
                table: "CastleSiegeConfiguration");

            migrationBuilder.DropColumn(
                name: "LordsMixLimitPeriod",
                schema: "config",
                table: "CastleSiegeConfiguration");
        }
    }
}
