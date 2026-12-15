using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CapyPostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class TagKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Kind",
                table: "Tags",
                newName: "TagKindId");

            migrationBuilder.CreateTable(
                name: "TagKinds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FreeAdd = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TagKinds", x => x.Id);
                });

            // Tipologie corrispondenti ai valori dell'enum TagKind (Offer = 1, Custom = 2), con gli stessi id:
            // i valori già presenti nella colonna rinominata restano validi. Eventuali valori diversi diventano "Altri".
            migrationBuilder.Sql("""
                INSERT INTO "TagKinds" ("Id", "Description", "FreeAdd") OVERRIDING SYSTEM VALUE
                VALUES (1, 'Offre', FALSE), (2, 'Altri', TRUE);
                SELECT setval(pg_get_serial_sequence('"TagKinds"', 'Id'), (SELECT MAX("Id") FROM "TagKinds"));
                UPDATE "Tags" SET "TagKindId" = 2 WHERE "TagKindId" NOT IN (1, 2);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TagKinds_Description",
                table: "TagKinds",
                column: "Description",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Tags_TagKinds_TagKindId",
                table: "Tags",
                column: "TagKindId",
                principalTable: "TagKinds",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropIndex(
                name: "IX_Tags_Code",
                table: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_Tags_Name",
                table: "Tags");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Tags");

            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "TagKinds",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Ordine iniziale delle tipologie: coincide con l'id.
            migrationBuilder.Sql("""UPDATE "TagKinds" SET "Order" = "Id";""");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_TagKindId_Name",
                table: "Tags",
                columns: new[] { "TagKindId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TagKinds_Order",
                table: "TagKinds",
                column: "Order");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tags_TagKindId_Name",
                table: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_TagKinds_Order",
                table: "TagKinds");

            migrationBuilder.DropColumn(
                name: "Order",
                table: "TagKinds");

            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "Tags",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // Codici dei tag prestabiliti di vitto e alloggio (Tag.FoodId, Tag.LodgingId).
            migrationBuilder.Sql("""UPDATE "Tags" SET "Code" = 'food' WHERE "Id" = 1; UPDATE "Tags" SET "Code" = 'lodging' WHERE "Id" = 2;""");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Code",
                table: "Tags",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Name",
                table: "Tags",
                column: "Name",
                unique: true);

            migrationBuilder.DropForeignKey(
                name: "FK_Tags_TagKinds_TagKindId",
                table: "Tags");

            migrationBuilder.DropTable(
                name: "TagKinds");

            migrationBuilder.RenameColumn(
                name: "TagKindId",
                table: "Tags",
                newName: "Kind");
        }
    }
}
