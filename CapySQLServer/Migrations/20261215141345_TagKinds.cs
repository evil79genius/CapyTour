using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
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
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FreeAdd = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TagKinds", x => x.Id);
                });

            // Tipologie corrispondenti ai valori dell'enum TagKind (Offer = 1, Custom = 2), con gli stessi id:
            // i valori già presenti nella colonna rinominata restano validi. Eventuali valori diversi diventano "Altri".
            migrationBuilder.Sql("""
                SET IDENTITY_INSERT [TagKinds] ON;
                INSERT INTO [TagKinds] ([Id], [Description], [FreeAdd]) VALUES (1, N'Offre', 0), (2, N'Altri', 1);
                SET IDENTITY_INSERT [TagKinds] OFF;
                UPDATE [Tags] SET [TagKindId] = 2 WHERE [TagKindId] NOT IN (1, 2);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Tags_TagKindId",
                table: "Tags",
                column: "TagKindId");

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tags_TagKinds_TagKindId",
                table: "Tags");

            migrationBuilder.DropTable(
                name: "TagKinds");

            migrationBuilder.DropIndex(
                name: "IX_Tags_TagKindId",
                table: "Tags");

            migrationBuilder.RenameColumn(
                name: "TagKindId",
                table: "Tags",
                newName: "Kind");
        }
    }
}
