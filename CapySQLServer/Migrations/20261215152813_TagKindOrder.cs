using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapySQLServer.Migrations
{
    /// <inheritdoc />
    public partial class TagKindOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tags_Code",
                table: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_Tags_Name",
                table: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_Tags_TagKindId",
                table: "Tags");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "Tags");

            migrationBuilder.AddColumn<int>(
                name: "Order",
                table: "TagKinds",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Ordine iniziale delle tipologie: coincide con l'id.
            migrationBuilder.Sql("UPDATE [TagKinds] SET [Order] = [Id];");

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
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // Codici dei tag prestabiliti di vitto e alloggio (Tag.FoodId, Tag.LodgingId).
            migrationBuilder.Sql("UPDATE [Tags] SET [Code] = 'food' WHERE [Id] = 1; UPDATE [Tags] SET [Code] = 'lodging' WHERE [Id] = 2;");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Code",
                table: "Tags",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Name",
                table: "Tags",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tags_TagKindId",
                table: "Tags",
                column: "TagKindId");
        }
    }
}
