using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReportLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReportLinks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportLinks", x => x.Id);
                    table.UniqueConstraint("AK_ReportLinks_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_ReportLinks_Expires", "[ExpiresAtUtc] > [CreatedAtUtc]");
                    table.CheckConstraint("CK_ReportLinks_Month", "DATEPART(day, [Month]) = 1");
                    table.ForeignKey(
                        name: "FK_ReportLinks_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReportLinks_Students_CentreId_StudentId",
                        columns: x => new { x.CentreId, x.StudentId },
                        principalTable: "Students",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReportLinks_CentreId_StudentId",
                table: "ReportLinks",
                columns: new[] { "CentreId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReportLinks_CentreId_TokenHash",
                table: "ReportLinks",
                columns: new[] { "CentreId", "TokenHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportLinks");
        }
    }
}
