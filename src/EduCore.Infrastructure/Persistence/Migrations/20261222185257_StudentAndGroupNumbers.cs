using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudentAndGroupNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Students_CentreId_CardCode",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "CardCode",
                table: "Students");

            migrationBuilder.AddColumn<int>(
                name: "Number",
                table: "Students",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Number",
                table: "Groups",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Existing rows are numbered from 1 in each centre, in the order they were added.
            migrationBuilder.Sql("""
                WITH numbered AS (SELECT Number, ROW_NUMBER() OVER (PARTITION BY CentreId ORDER BY Id) AS n FROM Students)
                UPDATE numbered SET Number = n;
                """);
            migrationBuilder.Sql("""
                WITH numbered AS (SELECT Number, ROW_NUMBER() OVER (PARTITION BY CentreId ORDER BY Id) AS n FROM Groups)
                UPDATE numbered SET Number = n;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Students_CentreId_Number",
                table: "Students",
                columns: new[] { "CentreId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Groups_CentreId_Number",
                table: "Groups",
                columns: new[] { "CentreId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Students_CentreId_Number",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Groups_CentreId_Number",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "Groups");

            migrationBuilder.AddColumn<string>(
                name: "CardCode",
                table: "Students",
                type: "varchar(12)",
                unicode: false,
                maxLength: 12,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Students_CentreId_CardCode",
                table: "Students",
                columns: new[] { "CentreId", "CardCode" },
                unique: true,
                filter: "[CardCode] IS NOT NULL");
        }
    }
}
