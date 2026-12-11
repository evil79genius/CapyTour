using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class SupporterPlannedVisit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedVisitOn",
                table: "Supporters",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Supporters_PlannedVisitOn",
                table: "Supporters",
                column: "PlannedVisitOn");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Supporters_PlannedVisitOn",
                table: "Supporters");

            migrationBuilder.DropColumn(
                name: "PlannedVisitOn",
                table: "Supporters");
        }
    }
}
