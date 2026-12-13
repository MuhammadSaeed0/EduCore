using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EduCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FixHostNameLowercaseCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CentreDomains_HostName_Lowercase",
                table: "CentreDomains");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CentreDomains_HostName_Lowercase",
                table: "CentreDomains",
                sql: "[HostName] = LOWER([HostName]) COLLATE Latin1_General_BIN2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CentreDomains_HostName_Lowercase",
                table: "CentreDomains");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CentreDomains_HostName_Lowercase",
                table: "CentreDomains",
                sql: "[HostName] = LOWER([HostName])");
        }
    }
}
