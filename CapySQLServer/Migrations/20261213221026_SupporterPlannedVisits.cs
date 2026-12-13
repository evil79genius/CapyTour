using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class SupporterPlannedVisits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Visits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupporterId = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Time = table.Column<TimeOnly>(type: "time", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Visits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Visits_Supporters_SupporterId",
                        column: x => x.SupporterId,
                        principalTable: "Supporters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Visits_Date",
                table: "Visits",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_Visits_SupporterId_Date",
                table: "Visits",
                columns: new[] { "SupporterId", "Date" },
                unique: true);

            // Le visite già programmate passano nella nuova tabella, senza ora.
            migrationBuilder.Sql(
                """
                INSERT INTO Visits (SupporterId, Date, Time)
                SELECT Id, PlannedVisitOn, NULL FROM Supporters WHERE PlannedVisitOn IS NOT NULL;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Supporters_PlannedVisitOn",
                table: "Supporters");

            migrationBuilder.DropColumn(
                name: "PlannedVisitOn",
                table: "Supporters");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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

            // Resta solo una data per supporter: la prima visita da oggi in poi o, in mancanza, l'ultima passata.
            migrationBuilder.Sql(
                """
                UPDATE s SET PlannedVisitOn = COALESCE(
                    (SELECT MIN(v.Date) FROM Visits v WHERE v.SupporterId = s.Id AND v.Date >= CAST(GETDATE() AS date)),
                    (SELECT MAX(v.Date) FROM Visits v WHERE v.SupporterId = s.Id))
                FROM Supporters s;
                """);

            migrationBuilder.DropTable(
                name: "Visits");
        }
    }
}
