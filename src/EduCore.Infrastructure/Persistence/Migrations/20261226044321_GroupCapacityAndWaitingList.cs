using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GroupCapacityAndWaitingList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Capacity",
                table: "Groups",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WaitingEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaitingEntries", x => x.Id);
                    table.UniqueConstraint("AK_WaitingEntries_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.ForeignKey(
                        name: "FK_WaitingEntries_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WaitingEntries_Groups_CentreId_GroupId",
                        columns: x => new { x.CentreId, x.GroupId },
                        principalTable: "Groups",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WaitingEntries_Students_CentreId_StudentId",
                        columns: x => new { x.CentreId, x.StudentId },
                        principalTable: "Students",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Groups_Capacity",
                table: "Groups",
                sql: "[Capacity] BETWEEN 1 AND 1000");

            migrationBuilder.CreateIndex(
                name: "IX_WaitingEntries_CentreId_GroupId_StudentId",
                table: "WaitingEntries",
                columns: new[] { "CentreId", "GroupId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WaitingEntries_CentreId_StudentId",
                table: "WaitingEntries",
                columns: new[] { "CentreId", "StudentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WaitingEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Groups_Capacity",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "Capacity",
                table: "Groups");
        }
    }
}
