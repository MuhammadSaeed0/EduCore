using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertDismissalsAndSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AlertAbsencesInARow",
                table: "Centres",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AlertDueAfterDay",
                table: "Centres",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AlertDismissals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    Members = table.Column<string>(type: "varchar(max)", unicode: false, nullable: false),
                    DismissedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertDismissals", x => x.Id);
                    table.UniqueConstraint("AK_AlertDismissals_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.ForeignKey(
                        name: "FK_AlertDismissals_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AlertDismissals_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Centres_AlertAbsencesInARow",
                table: "Centres",
                sql: "[AlertAbsencesInARow] BETWEEN 2 AND 10");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Centres_AlertDueAfterDay",
                table: "Centres",
                sql: "[AlertDueAfterDay] BETWEEN 1 AND 28");

            migrationBuilder.CreateIndex(
                name: "IX_AlertDismissals_CentreId_UserId_Kind",
                table: "AlertDismissals",
                columns: new[] { "CentreId", "UserId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertDismissals_UserId",
                table: "AlertDismissals",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertDismissals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Centres_AlertAbsencesInARow",
                table: "Centres");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Centres_AlertDueAfterDay",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "AlertAbsencesInARow",
                table: "Centres");

            migrationBuilder.DropColumn(
                name: "AlertDueAfterDay",
                table: "Centres");
        }
    }
}
