using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atya.Admin.Email.Migrations
{
    /// <inheritdoc />
    public partial class AddTemplatePreviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "template_previews",
                schema: "email",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    html = table.Column<string>(type: "text", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_template_previews", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_template_previews_user_id",
                schema: "email",
                table: "template_previews",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "template_previews",
                schema: "email");
        }
    }
}
