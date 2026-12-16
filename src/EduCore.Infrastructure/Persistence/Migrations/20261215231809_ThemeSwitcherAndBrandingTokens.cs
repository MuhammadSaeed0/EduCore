using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ThemeSwitcherAndBrandingTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccentColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllowedThemes",
                table: "CentreBrandings",
                type: "varchar(60)",
                unicode: false,
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BorderColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CardColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultTheme",
                table: "CentreBrandings",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Font",
                table: "CentreBrandings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FontSize",
                table: "CentreBrandings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LineHeight",
                table: "CentreBrandings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MutedTextColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PageColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrimaryHoverColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Radius",
                table: "CentreBrandings",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Shadow",
                table: "CentreBrandings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TextColor",
                table: "CentreBrandings",
                type: "char(7)",
                unicode: false,
                fixedLength: true,
                maxLength: 7,
                nullable: true);

            migrationBuilder.InsertData(
                table: "PlanFeatures",
                columns: new[] { "FeatureKey", "PlanId" },
                values: new object[,]
                {
                    { "theme_switcher", 1 },
                    { "theme_switcher", 2 }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "theme_switcher", 1 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "theme_switcher", 2 });

            migrationBuilder.DropColumn(
                name: "AccentColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "AllowedThemes",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "BorderColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "CardColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "DefaultTheme",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "Font",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "FontSize",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "LineHeight",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "MutedTextColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "PageColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "PrimaryHoverColor",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "Radius",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "Shadow",
                table: "CentreBrandings");

            migrationBuilder.DropColumn(
                name: "TextColor",
                table: "CentreBrandings");
        }
    }
}
