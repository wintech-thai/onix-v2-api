using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace onix.api.Migrations
{
    /// <inheritdoc />
    public partial class PortalRealmUser_LoginTimePolicy_001 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allowed_time_enabled",
                table: "PortalRealmUsers",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "allowed_time_from",
                table: "PortalRealmUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "allowed_time_to",
                table: "PortalRealmUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "blocked_time_enabled",
                table: "PortalRealmUsers",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "blocked_time_from",
                table: "PortalRealmUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "blocked_time_to",
                table: "PortalRealmUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "login_time_zone",
                table: "PortalRealmUsers",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "allowed_time_enabled",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "allowed_time_from",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "allowed_time_to",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "blocked_time_enabled",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "blocked_time_from",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "blocked_time_to",
                table: "PortalRealmUsers");

            migrationBuilder.DropColumn(
                name: "login_time_zone",
                table: "PortalRealmUsers");
        }
    }
}
