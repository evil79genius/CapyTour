using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class SupporterRegionOptional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "RegionId",
                table: "Supporters",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            // La regione si ricava solo dalla posizione: chi non ne ha una non ha nemmeno la regione.
            migrationBuilder.Sql("UPDATE Supporters SET RegionId = NULL WHERE Latitude IS NULL OR Longitude IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "RegionId",
                table: "Supporters",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
