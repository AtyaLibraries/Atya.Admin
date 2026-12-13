using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atya.Admin.Email.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "heartbeat_at",
                schema: "email",
                table: "deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "owner",
                schema: "email",
                table: "deliveries",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_deliveries_queued",
                schema: "email",
                table: "deliveries",
                column: "owner",
                filter: "status = 'queued'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_deliveries_queued",
                schema: "email",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "heartbeat_at",
                schema: "email",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "owner",
                schema: "email",
                table: "deliveries");
        }
    }
}
