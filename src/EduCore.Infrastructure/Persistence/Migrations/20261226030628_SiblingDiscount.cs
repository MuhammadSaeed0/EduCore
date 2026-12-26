using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SiblingDiscount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SiblingDiscountExcluded",
                table: "Students",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SiblingDiscountForAll",
                table: "Centres",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "SiblingDiscountKind",
                table: "Centres",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SiblingDiscountValue",
                table: "Centres",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Centres_SiblingDiscount",
                table: "Centres",
                sql: "([SiblingDiscountKind] IS NULL AND [SiblingDiscountValue] IS NULL) OR ([SiblingDiscountKind] = 1 AND [SiblingDiscountValue] BETWEEN 1 AND 10000) OR ([SiblingDiscountKind] = 2 AND [SiblingDiscountValue] > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Centres_SiblingDiscount",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "SiblingDiscountExcluded",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "SiblingDiscountForAll",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "SiblingDiscountKind",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "SiblingDiscountValue",
                table: "Centres");
        }
    }
}
