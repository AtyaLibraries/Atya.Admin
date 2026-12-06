using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atya.Admin.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleDescription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "identity",
                table: "AspNetRoles",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                schema: "identity",
                table: "AspNetRoles");
        }
    }
}
