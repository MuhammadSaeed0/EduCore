using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StandardPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Plans",
                columns: new[] { "Id", "Code", "Name" },
                values: new object[] { 3, "standard", "Standard" });

            migrationBuilder.InsertData(
                table: "PlanFeatures",
                columns: new[] { "FeatureKey", "PlanId" },
                values: new object[,]
                {
                    { "attendance", 3 },
                    { "audit_log", 3 },
                    { "billing", 3 },
                    { "exams", 3 },
                    { "expenses", 3 },
                    { "monthly_report", 3 },
                    { "theme_switcher", 3 }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "attendance", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "audit_log", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "billing", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "exams", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "expenses", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "monthly_report", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "theme_switcher", 3 });

            migrationBuilder.DeleteData(
                table: "Plans",
                keyColumn: "Id",
                keyValue: 3);
        }
    }
}
