using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformBrandingAndSuperAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformBrandings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    PrimaryColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    Layout = table.Column<byte>(type: "tinyint", nullable: false),
                    Density = table.Column<byte>(type: "tinyint", nullable: false),
                    LoginStyle = table.Column<byte>(type: "tinyint", nullable: false),
                    ReceiptFooter = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    LogoVersion = table.Column<int>(type: "int", nullable: true),
                    LoginImageVersion = table.Column<int>(type: "int", nullable: true),
                    PrimaryHoverColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    AccentColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    TextColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    MutedTextColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    PageColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    CardColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    BorderColor = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: true),
                    Font = table.Column<byte>(type: "tinyint", nullable: true),
                    FontSize = table.Column<int>(type: "int", nullable: true),
                    LineHeight = table.Column<int>(type: "int", nullable: true),
                    Radius = table.Column<int>(type: "int", nullable: true),
                    Shadow = table.Column<byte>(type: "tinyint", nullable: true),
                    AllowedThemes = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: true),
                    DefaultTheme = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(0)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformBrandings", x => x.Id);
                    table.CheckConstraint("CK_PlatformBrandings_PrimaryColor", "[PrimaryColor] IS NULL OR [PrimaryColor] LIKE '#[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]'");
                    table.CheckConstraint("CK_PlatformBrandings_Single", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "PlatformImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Data = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformImages", x => x.Id);
                    table.CheckConstraint("CK_PlatformImages_Size", "DATALENGTH([Data]) <= 1048576");
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[] { 4, "educore-role-4", "PlatformSuperAdmin", "PLATFORMSUPERADMIN" });

            // Every platform admin there is today (the account that runs the platform) owns the
            // platform's settings; admins added later are operators unless given the permission.
            migrationBuilder.Sql(
                "INSERT INTO [UserRoles] ([UserId], [RoleId]) " +
                "SELECT ur.[UserId], 4 FROM [UserRoles] ur WHERE ur.[RoleId] = 1 " +
                "AND NOT EXISTS (SELECT 1 FROM [UserRoles] x WHERE x.[UserId] = ur.[UserId] AND x.[RoleId] = 4);");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformImages_Kind",
                table: "PlatformImages",
                column: "Kind",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformBrandings");

            migrationBuilder.DropTable(
                name: "PlatformImages");

            migrationBuilder.Sql("DELETE FROM [UserRoles] WHERE [RoleId] = 4;");

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: 4);
        }
    }
}
