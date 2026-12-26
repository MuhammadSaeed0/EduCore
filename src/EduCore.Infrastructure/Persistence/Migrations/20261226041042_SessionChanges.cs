using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SessionChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SessionChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StartTime = table.Column<TimeOnly>(type: "time(0)", nullable: true),
                    EndTime = table.Column<TimeOnly>(type: "time(0)", nullable: true),
                    ReplacesDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessionChanges", x => x.Id);
                    table.UniqueConstraint("AK_SessionChanges_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_SessionChanges_Kind", "[Kind] IN (1, 2)");
                    table.CheckConstraint("CK_SessionChanges_Times", "([Kind] = 1 AND [StartTime] IS NULL AND [EndTime] IS NULL AND [ReplacesDate] IS NULL AND [Reason] IS NOT NULL) OR ([Kind] = 2 AND [StartTime] IS NOT NULL AND [EndTime] IS NOT NULL AND [EndTime] > [StartTime])");
                    table.ForeignKey(
                        name: "FK_SessionChanges_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessionChanges_Groups_CentreId_GroupId",
                        columns: x => new { x.CentreId, x.GroupId },
                        principalTable: "Groups",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SessionChanges_CentreId_Date",
                table: "SessionChanges",
                columns: new[] { "CentreId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_SessionChanges_CentreId_GroupId_Date_Kind",
                table: "SessionChanges",
                columns: new[] { "CentreId", "GroupId", "Date", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SessionChanges");
        }
    }
}
