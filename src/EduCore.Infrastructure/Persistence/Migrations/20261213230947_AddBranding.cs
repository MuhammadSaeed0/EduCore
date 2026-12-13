using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CentreBrandings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    PrimaryColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    Layout = table.Column<byte>(type: "tinyint", nullable: false),
                    Density = table.Column<byte>(type: "tinyint", nullable: false),
                    LoginStyle = table.Column<byte>(type: "tinyint", nullable: false),
                    ReceiptFooter = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    LogoVersion = table.Column<int>(type: "int", nullable: true),
                    LoginImageVersion = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CentreBrandings", x => x.Id);
                    table.UniqueConstraint("AK_CentreBrandings_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_CentreBrandings_PrimaryColor", "[PrimaryColor] IS NULL OR [PrimaryColor] LIKE '#[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]'");
                    table.ForeignKey(
                        name: "FK_CentreBrandings_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CentreImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CentreId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Data = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CentreImages", x => x.Id);
                    table.UniqueConstraint("AK_CentreImages_CentreId_Id", x => new { x.CentreId, x.Id });
                    table.CheckConstraint("CK_CentreImages_Size", "DATALENGTH([Data]) <= 1048576");
                    table.ForeignKey(
                        name: "FK_CentreImages_Centres_CentreId",
                        column: x => x.CentreId,
                        principalTable: "Centres",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "PlanFeatures",
                columns: new[] { "FeatureKey", "PlanId" },
                values: new object[] { "advanced_branding", 2 });

            migrationBuilder.CreateIndex(
                name: "IX_CentreBrandings_CentreId",
                table: "CentreBrandings",
                column: "CentreId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CentreImages_CentreId_Kind",
                table: "CentreImages",
                columns: new[] { "CentreId", "Kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CentreBrandings");

            migrationBuilder.DropTable(
                name: "CentreImages");

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "advanced_branding", 2 });
        }
    }
}
