using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class VisitPublicEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Visits",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPublicEvent",
                table: "Visits",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "Visits",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Url",
                table: "Visits",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Visits_IsPublicEvent_Date",
                table: "Visits",
                columns: new[] { "IsPublicEvent", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Visits_IsPublicEvent_Date",
                table: "Visits");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Visits");

            migrationBuilder.DropColumn(
                name: "IsPublicEvent",
                table: "Visits");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "Visits");

            migrationBuilder.DropColumn(
                name: "Url",
                table: "Visits");
        }
    }
}
