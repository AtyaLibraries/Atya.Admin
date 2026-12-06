using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atya.Admin.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddLastSignInAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSignInAt",
                schema: "identity",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastSignInAt",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
