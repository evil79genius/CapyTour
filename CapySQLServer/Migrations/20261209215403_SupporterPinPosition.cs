using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class SupporterPinPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "GeocodedLatitude",
                table: "Supporters",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "GeocodedLongitude",
                table: "Supporters",
                type: "float",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GeocodedLatitude",
                table: "Supporters");

            migrationBuilder.DropColumn(
                name: "GeocodedLongitude",
                table: "Supporters");
        }
    }
}
