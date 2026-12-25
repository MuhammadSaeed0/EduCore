using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GuardianReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GuardianReminders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Phone = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    AmountPiasters = table.Column<int>(type: "int", nullable: false),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: false),
                    RecordedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardianReminders", x => x.Id);
                    table.UniqueConstraint("AK_GuardianReminders_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_GuardianReminders_Amount", "[AmountPiasters] > 0");
                    table.CheckConstraint("CK_GuardianReminders_Month", "DATEPART(day, [Month]) = 1");
                    table.ForeignKey(
                        name: "FK_GuardianReminders_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GuardianReminders_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GuardianReminderStudents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    ReminderId = table.Column<int>(type: "int", nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardianReminderStudents", x => x.Id);
                    table.UniqueConstraint("AK_GuardianReminderStudents_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.ForeignKey(
                        name: "FK_GuardianReminderStudents_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GuardianReminderStudents_GuardianReminders_CentreId_ReminderId",
                        columns: x => new { x.CentreId, x.ReminderId },
                        principalTable: "GuardianReminders",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GuardianReminderStudents_Students_CentreId_StudentId",
                        columns: x => new { x.CentreId, x.StudentId },
                        principalTable: "Students",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardianReminders_CentreId_Month_Phone",
                table: "GuardianReminders",
                columns: new[] { "CentreId", "Month", "Phone" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardianReminders_RecordedByUserId",
                table: "GuardianReminders",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GuardianReminderStudents_CentreId_ReminderId_StudentId",
                table: "GuardianReminderStudents",
                columns: new[] { "CentreId", "ReminderId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GuardianReminderStudents_CentreId_StudentId",
                table: "GuardianReminderStudents",
                columns: new[] { "CentreId", "StudentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardianReminderStudents");

            migrationBuilder.DropTable(
                name: "GuardianReminders");
        }
    }
}
