using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfflineCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfflineCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LicenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DeviceId = table.Column<string>(type: "char(16)", unicode: false, fixedLength: true, maxLength: 16, nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Code = table.Column<string>(type: "varchar(2000)", unicode: false, maxLength: 2000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflineCodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OfflinePackages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Data = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UploadedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflinePackages", x => x.Id);
                    table.CheckConstraint("CK_OfflinePackages_Single", "[Id] = 1");
                    table.CheckConstraint("CK_OfflinePackages_Size", "DATALENGTH([Data]) <= 10485760");
                });

            migrationBuilder.CreateTable(
                name: "OfflineSigningKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Iterations = table.Column<int>(type: "int", nullable: false),
                    Salt = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                    Iv = table.Column<byte[]>(type: "varbinary(12)", maxLength: 12, nullable: false),
                    Cipher = table.Column<byte[]>(type: "varbinary(1024)", maxLength: 1024, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflineSigningKeys", x => x.Id);
                    table.CheckConstraint("CK_OfflineSigningKeys_Single", "[Id] = 1");
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCodes_CreatedAtUtc",
                table: "OfflineCodes",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCodes_LicenceId",
                table: "OfflineCodes",
                column: "LicenceId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfflineCodes");

            migrationBuilder.DropTable(
                name: "OfflinePackages");

            migrationBuilder.DropTable(
                name: "OfflineSigningKeys");
        }
    }
}
