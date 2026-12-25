using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
                values: new object[] { 6, "educore-role-6", "PlatformViewer", "PLATFORMVIEWER" });

            // The platform's first super admin (the earliest still active, if any is) becomes its owner,
            // unless it has one. Role 4 is PlatformSuperAdmin (seeded with a fixed id); ManagerLevel 2 is
            // Owner, and IX_Users_CentreId_Owner keeps it to one account with no centre.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM Users WHERE CentreId IS NULL AND ManagerLevel = 2)
                BEGIN
                    ;WITH firsts AS (
                        SELECT u.Id, ROW_NUMBER() OVER (ORDER BY u.IsActive DESC, u.CreatedAtUtc, u.Id) AS n
                        FROM Users u
                        JOIN UserRoles ur ON ur.UserId = u.Id
                        WHERE u.CentreId IS NULL AND ur.RoleId = 4
                    )
                    UPDATE Users SET ManagerLevel = 2 WHERE Id IN (SELECT Id FROM firsts WHERE n = 1);
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Platform accounts go back to an ordinary level (the column only marked owners of centres before).
            migrationBuilder.Sql("UPDATE Users SET ManagerLevel = 0 WHERE CentreId IS NULL;");

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Id",
                keyValue: 6);
        }
    }
}
