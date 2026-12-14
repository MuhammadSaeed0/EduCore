using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DatedPayRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GroupPayRules_CentreId_GroupId",
                table: "GroupPayRules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GroupPayRules_Value",
                table: "GroupPayRules");

            migrationBuilder.AlterColumn<byte>(
                name: "Kind",
                table: "GroupPayRules",
                type: "tinyint",
                nullable: true,
                oldClrType: typeof(byte),
                oldType: "tinyint");

            migrationBuilder.AddColumn<DateOnly>(
                name: "EffectiveFrom",
                table: "GroupPayRules",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(2020, 1, 1)); // Undated rules applied to every month: start them at the earliest one.

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayRules_CentreId_GroupId_EffectiveFrom",
                table: "GroupPayRules",
                columns: new[] { "CentreId", "GroupId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_GroupPayRules_From",
                table: "GroupPayRules",
                sql: "DATEPART(day, [EffectiveFrom]) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_GroupPayRules_Value",
                table: "GroupPayRules",
                sql: "([Kind] = 1 AND [PercentBasisPoints] BETWEEN 0 AND 10000 AND [AmountPiasters] IS NULL) OR ([Kind] IN (2, 3) AND [AmountPiasters] BETWEEN 0 AND 100000000 AND [PercentBasisPoints] IS NULL) OR ([Kind] IS NULL AND [AmountPiasters] IS NULL AND [PercentBasisPoints] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GroupPayRules_CentreId_GroupId_EffectiveFrom",
                table: "GroupPayRules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GroupPayRules_From",
                table: "GroupPayRules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_GroupPayRules_Value",
                table: "GroupPayRules");

            migrationBuilder.DropColumn(
                name: "EffectiveFrom",
                table: "GroupPayRules");

            migrationBuilder.AlterColumn<byte>(
                name: "Kind",
                table: "GroupPayRules",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0,
                oldClrType: typeof(byte),
                oldType: "tinyint",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayRules_CentreId_GroupId",
                table: "GroupPayRules",
                columns: new[] { "CentreId", "GroupId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_GroupPayRules_Value",
                table: "GroupPayRules",
                sql: "([Kind] = 1 AND [PercentBasisPoints] BETWEEN 0 AND 10000 AND [AmountPiasters] IS NULL) OR ([Kind] IN (2, 3) AND [AmountPiasters] BETWEEN 0 AND 100000000 AND [PercentBasisPoints] IS NULL)");
        }
    }
}
