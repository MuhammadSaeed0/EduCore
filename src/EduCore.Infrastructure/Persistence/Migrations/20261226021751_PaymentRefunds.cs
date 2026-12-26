using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Refunds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    PaymentId = table.Column<int>(type: "int", nullable: false),
                    ChargeId = table.Column<int>(type: "int", nullable: false),
                    AmountPiasters = table.Column<int>(type: "int", nullable: false),
                    RefundedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: false),
                    RecordedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Refunds", x => x.Id);
                    table.UniqueConstraint("AK_Refunds_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_Refunds_Amount", "[AmountPiasters] > 0");
                    table.CheckConstraint("CK_Refunds_Method", "[Method] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_Refunds_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Refunds_MonthlyCharges_CentreId_ChargeId",
                        columns: x => new { x.CentreId, x.ChargeId },
                        principalTable: "MonthlyCharges",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Refunds_Payments_CentreId_PaymentId",
                        columns: x => new { x.CentreId, x.PaymentId },
                        principalTable: "Payments",
                        principalColumns: new[] { "CentreId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Refunds_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_CentreId_ChargeId",
                table: "Refunds",
                columns: new[] { "CentreId", "ChargeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_CentreId_PaymentId",
                table: "Refunds",
                columns: new[] { "CentreId", "PaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_CentreId_RefundedOn",
                table: "Refunds",
                columns: new[] { "CentreId", "RefundedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_RecordedByUserId",
                table: "Refunds",
                column: "RecordedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Refunds");
        }
    }
}
