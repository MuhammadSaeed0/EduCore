using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Exams",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    HeldOn = table.Column<DateOnly>(type: "date", nullable: false),
                    MaxScore = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Exams", x => x.Id);
                    table.UniqueConstraint("AK_Exams_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_Exams_MaxScore", "[MaxScore] > 0 AND [MaxScore] <= 1000");
                    table.ForeignKey(
                        name: "FK_Exams_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Exams_Groups_CentreId_GroupId",
                        columns: x => new { x.CentreId, x.GroupId },
                        principalTable: "Groups",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExamResults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    ExamId = table.Column<int>(type: "int", nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    IsAbsent = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamResults", x => x.Id);
                    table.UniqueConstraint("AK_ExamResults_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_ExamResults_Score", "([IsAbsent] = 1 AND [Score] IS NULL) OR ([IsAbsent] = 0 AND [Score] IS NOT NULL AND [Score] >= 0)");
                    table.ForeignKey(
                        name: "FK_ExamResults_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamResults_Exams_CentreId_ExamId",
                        columns: x => new { x.CentreId, x.ExamId },
                        principalTable: "Exams",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamResults_Students_CentreId_StudentId",
                        columns: x => new { x.CentreId, x.StudentId },
                        principalTable: "Students",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamResults_CentreId_ExamId_StudentId",
                table: "ExamResults",
                columns: new[] { "CentreId", "ExamId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamResults_CentreId_StudentId",
                table: "ExamResults",
                columns: new[] { "CentreId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CentreId_GroupId_HeldOn",
                table: "Exams",
                columns: new[] { "CentreId", "GroupId", "HeldOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CentreId_HeldOn",
                table: "Exams",
                columns: new[] { "CentreId", "HeldOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamResults");

            migrationBuilder.DropTable(
                name: "Exams");
        }
    }
}
