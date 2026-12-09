using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace onix.api.Migrations
{
    /// <inheritdoc />
    public partial class PortalRealm_AllowlistBlacklist_GoogleAuth_001 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "allow_all_auth_users",
                table: "PortalRealms",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "username_claim_name",
                table: "PortalRealms",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PortalBlacklistUsers",
                columns: table => new
                {
                    blacklist_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<string>(type: "text", nullable: true),
                    realm_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_name = table.Column<string>(type: "text", nullable: true),
                    first_name = table.Column<string>(type: "text", nullable: true),
                    last_name = table.Column<string>(type: "text", nullable: true),
                    email = table.Column<string>(type: "text", nullable: true),
                    created_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PortalBlacklistUsers", x => x.blacklist_user_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PortalBlacklistUsers_org_id",
                table: "PortalBlacklistUsers",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_PortalBlacklistUsers_realm_id",
                table: "PortalBlacklistUsers",
                column: "realm_id");

            migrationBuilder.CreateIndex(
                name: "PortalBlacklistUser_Realm_UserName_Unique",
                table: "PortalBlacklistUsers",
                columns: new[] { "realm_id", "user_name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PortalBlacklistUsers");

            migrationBuilder.DropColumn(
                name: "allow_all_auth_users",
                table: "PortalRealms");

            migrationBuilder.DropColumn(
                name: "username_claim_name",
                table: "PortalRealms");
        }
    }
}
