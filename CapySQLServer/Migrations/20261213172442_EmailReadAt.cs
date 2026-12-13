using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class EmailReadAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Emails_SupporterId",
                table: "Emails");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReadAt",
                table: "Emails",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Emails_SupporterId_Date",
                table: "Emails",
                columns: new[] { "SupporterId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Emails_SupporterId_Date",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "ReadAt",
                table: "Emails");

            migrationBuilder.CreateIndex(
                name: "IX_Emails_SupporterId",
                table: "Emails",
                column: "SupporterId");
        }
    }
}
