using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class SupporterRegion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Regions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Regions", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Regions",
                columns: new[] { "Id", "Code", "Name" },
                values: new object[,]
                {
                    { 1, "IT-65", "Abruzzo" },
                    { 2, "IT-77", "Basilicata" },
                    { 3, "IT-78", "Calabria" },
                    { 4, "IT-72", "Campania" },
                    { 5, "IT-45", "Emilia-Romagna" },
                    { 6, "IT-36", "Friuli-Venezia Giulia" },
                    { 7, "IT-62", "Lazio" },
                    { 8, "IT-42", "Liguria" },
                    { 9, "IT-25", "Lombardia" },
                    { 10, "IT-57", "Marche" },
                    { 11, "IT-67", "Molise" },
                    { 12, "IT-21", "Piemonte" },
                    { 13, "IT-75", "Puglia" },
                    { 14, "IT-88", "Sardegna" },
                    { 15, "IT-82", "Sicilia" },
                    { 16, "IT-52", "Toscana" },
                    { 17, "IT-32", "Trentino-Alto Adige" },
                    { 18, "IT-55", "Umbria" },
                    { 19, "IT-23", "Valle d'Aosta" },
                    { 20, "IT-34", "Veneto" }
                });

            // La regione era un tag (Kind = 2) con il codice ISO della regione: si riporta nella nuova colonna,
            // prima nullable per poterla valorizzare, poi obbligatoria. Con più regioni vale la prima in ordine alfabetico.
            migrationBuilder.AddColumn<int>(
                name: "RegionId",
                table: "Supporters",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE s SET RegionId = (
                    SELECT TOP (1) r.Id
                    FROM SupporterTags st
                    JOIN Tags t ON t.Id = st.TagId
                    JOIN Regions r ON r.Code = t.Code
                    WHERE st.SupporterId = s.Id AND t.Kind = 2
                    ORDER BY r.Name)
                FROM Supporters s;
                """);

            // Le associazioni in SupporterTags vengono eliminate in cascata.
            migrationBuilder.Sql("DELETE FROM Tags WHERE Kind = 2;");

            migrationBuilder.AlterColumn<int>(
                name: "RegionId",
                table: "Supporters",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Supporters_RegionId",
                table: "Supporters",
                column: "RegionId");

            migrationBuilder.CreateIndex(
                name: "IX_Regions_Code",
                table: "Regions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Regions_Name",
                table: "Regions",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Supporters_Regions_RegionId",
                table: "Supporters",
                column: "RegionId",
                principalTable: "Regions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Supporters_Regions_RegionId",
                table: "Supporters");

            // Ricrea le regioni come tag e le associa di nuovo ai supporter.
            migrationBuilder.Sql("""
                INSERT INTO Tags (Name, Code, Kind)
                SELECT r.Name, r.Code, 2 FROM Regions r;

                INSERT INTO SupporterTags (SupporterId, TagId)
                SELECT s.Id, t.Id
                FROM Supporters s
                JOIN Regions r ON r.Id = s.RegionId
                JOIN Tags t ON t.Code = r.Code AND t.Kind = 2;
                """);

            migrationBuilder.DropTable(
                name: "Regions");

            migrationBuilder.DropIndex(
                name: "IX_Supporters_RegionId",
                table: "Supporters");

            migrationBuilder.DropColumn(
                name: "RegionId",
                table: "Supporters");
        }
    }
}
