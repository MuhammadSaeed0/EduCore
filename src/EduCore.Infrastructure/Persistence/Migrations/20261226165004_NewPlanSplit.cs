using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NewPlanSplit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsEarlyCentre",
                table: "Centres",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Every centre here joined before this split: it keeps what it had. First of all, so no
            // centre is without its features in between. EXEC: the column is not known yet when a
            // script holding all of this is compiled.
            migrationBuilder.Sql("EXEC(N'UPDATE [Centres] SET [IsEarlyCentre] = 1')");

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "audit_log", 1 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "theme_switcher", 1 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "audit_log", 3 });

            migrationBuilder.InsertData(
                table: "PlanFeatures",
                columns: new[] { "FeatureKey", "PlanId" },
                values: new object[,]
                {
                    { "alerts", 2 },
                    { "centre_look", 2 },
                    { "report_link", 2 },
                    { "teacher_accounts", 2 },
                    { "trend", 2 },
                    { "waiting_list", 2 },
                    { "alerts", 3 },
                    { "centre_look", 3 },
                    { "report_link", 3 },
                    { "teacher_accounts", 3 },
                    { "trend", 3 },
                    { "waiting_list", 3 }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "alerts", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "centre_look", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "report_link", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "teacher_accounts", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "trend", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "waiting_list", 2 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "alerts", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "centre_look", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "report_link", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "teacher_accounts", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "trend", 3 });

            migrationBuilder.DeleteData(
                table: "PlanFeatures",
                keyColumns: new[] { "FeatureKey", "PlanId" },
                keyValues: new object[] { "waiting_list", 3 });

            migrationBuilder.DropColumn(
                name: "IsEarlyCentre",
                table: "Centres");

            migrationBuilder.InsertData(
                table: "PlanFeatures",
                columns: new[] { "FeatureKey", "PlanId" },
                values: new object[,]
                {
                    { "audit_log", 1 },
                    { "theme_switcher", 1 },
                    { "audit_log", 3 }
                });
        }
    }
}
