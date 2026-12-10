using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class CapybaraRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RegisteredAt",
                table: "Capybaras",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RegisteredFromIp",
                table: "Capybaras",
                type: "nvarchar(45)",
                maxLength: 45,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RegisteredAt",
                table: "Capybaras");

            migrationBuilder.DropColumn(
                name: "RegisteredFromIp",
                table: "Capybaras");
        }
    }
}
