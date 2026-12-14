using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherPayroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GroupPayRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    PercentBasisPoints = table.Column<int>(type: "int", nullable: true),
                    AmountPiasters = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupPayRules", x => x.Id);
                    table.UniqueConstraint("AK_GroupPayRules_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_GroupPayRules_Value", "([Kind] = 1 AND [PercentBasisPoints] BETWEEN 0 AND 10000 AND [AmountPiasters] IS NULL) OR ([Kind] IN (2, 3) AND [AmountPiasters] BETWEEN 0 AND 100000000 AND [PercentBasisPoints] IS NULL)");
                    table.ForeignKey(
                        name: "FK_GroupPayRules_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupPayRules_Groups_CentreId_GroupId",
                        columns: x => new { x.CentreId, x.GroupId },
                        principalTable: "Groups",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherPayouts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    TeacherId = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountPiasters = table.Column<int>(type: "int", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: false),
                    RecordedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    VoidedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    VoidedByUserId = table.Column<int>(type: "int", nullable: true),
                    VoidedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    VoidReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherPayouts", x => x.Id);
                    table.UniqueConstraint("AK_TeacherPayouts_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_TeacherPayouts_Amount", "[AmountPiasters] > 0 AND [AmountPiasters] <= 100000000");
                    table.CheckConstraint("CK_TeacherPayouts_Month", "DATEPART(day, [Month]) = 1");
                    table.CheckConstraint("CK_TeacherPayouts_Number", "[Number] > 0");
                    table.CheckConstraint("CK_TeacherPayouts_Void", "([VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR ([VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND [VoidReason] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_TeacherPayouts_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherPayouts_Teachers_CentreId_TeacherId",
                        columns: x => new { x.CentreId, x.TeacherId },
                        principalTable: "Teachers",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherPayouts_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherPayouts_Users_VoidedByUserId",
                        column: x => x.VoidedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayRules_CentreId_GroupId",
                table: "GroupPayRules",
                columns: new[] { "CentreId", "GroupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_CentreId_Month_TeacherId",
                table: "TeacherPayouts",
                columns: new[] { "CentreId", "Month", "TeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_CentreId_Number",
                table: "TeacherPayouts",
                columns: new[] { "CentreId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_CentreId_PaidOn",
                table: "TeacherPayouts",
                columns: new[] { "CentreId", "PaidOn" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_CentreId_TeacherId",
                table: "TeacherPayouts",
                columns: new[] { "CentreId", "TeacherId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_RecordedByUserId",
                table: "TeacherPayouts",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayouts_VoidedByUserId",
                table: "TeacherPayouts",
                column: "VoidedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GroupPayRules");

            migrationBuilder.DropTable(
                name: "TeacherPayouts");
        }
    }
}
