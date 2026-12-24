using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MasterManagersAndTitles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ManagerLevel",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TitleId",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StaffTitles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Permissions = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffTitles", x => x.Id);
                    table.UniqueConstraint("AK_StaffTitles_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.ForeignKey(
                        name: "FK_StaffTitles_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Each centre's first manager (the earliest still active, if any is) becomes its owner.
            // Role 2 is Manager (seeded with a fixed id).
            migrationBuilder.Sql("""
                WITH firsts AS (
                    SELECT u.Id, ROW_NUMBER() OVER (PARTITION BY u.CentreId ORDER BY u.IsActive DESC, u.CreatedAtUtc, u.Id) AS n
                    FROM Users u
                    JOIN UserRoles ur ON ur.UserId = u.Id
                    WHERE u.CentreId IS NOT NULL AND ur.RoleId = 2
                )
                UPDATE Users SET ManagerLevel = 2 WHERE Id IN (SELECT Id FROM firsts WHERE n = 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Users_CentreId_Owner",
                table: "Users",
                column: "CentreId",
                unique: true,
                filter: "[ManagerLevel] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_Users_CentreId_TitleId",
                table: "Users",
                columns: new[] { "CentreId", "TitleId" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffTitles_CentreId_Name",
                table: "StaffTitles",
                columns: new[] { "CentreId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_StaffTitles_CentreId_TitleId",
                table: "Users",
                columns: new[] { "CentreId", "TitleId" },
                principalTable: "StaffTitles",
                principalColumns: new[] { "CentreId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_StaffTitles_CentreId_TitleId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "StaffTitles");

            migrationBuilder.DropIndex(
                name: "IX_Users_CentreId_Owner",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_CentreId_TitleId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ManagerLevel",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "TitleId",
                table: "Users");
        }
    }
}
