using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CentrePayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    AmountPiasters = table.Column<int>(type: "int", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: true),
                    RecordedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CentrePayments", x => x.Id);
                    table.CheckConstraint("CK_CentrePayments_Amount", "[AmountPiasters] > 0");
                    table.CheckConstraint("CK_CentrePayments_Method", "[Method] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_CentrePayments_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CentreSubscriptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    PlanId = table.Column<int>(type: "int", nullable: false),
                    PricePiasters = table.Column<int>(type: "int", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CentreSubscriptions", x => x.Id);
                    table.CheckConstraint("CK_CentreSubscriptions_Period", "[EndsOn] >= [StartsOn]");
                    table.CheckConstraint("CK_CentreSubscriptions_Price", "[PricePiasters] >= 0 AND [PricePiasters] <= 100000000");
                    table.ForeignKey(
                        name: "FK_CentreSubscriptions_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CentreSubscriptions_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CentrePayments_CentreId_PaidOn",
                table: "CentrePayments",
                columns: new[] { "CentreId", "PaidOn" });

            migrationBuilder.CreateIndex(
                name: "IX_CentrePayments_PaidOn",
                table: "CentrePayments",
                column: "PaidOn");

            migrationBuilder.CreateIndex(
                name: "IX_CentreSubscriptions_CentreId_StartsOn",
                table: "CentreSubscriptions",
                columns: new[] { "CentreId", "StartsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_CentreSubscriptions_EndsOn",
                table: "CentreSubscriptions",
                column: "EndsOn");

            migrationBuilder.CreateIndex(
                name: "IX_CentreSubscriptions_PlanId",
                table: "CentreSubscriptions",
                column: "PlanId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CentrePayments");

            migrationBuilder.DropTable(
                name: "CentreSubscriptions");
        }
    }
}
