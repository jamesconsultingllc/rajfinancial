using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RajFinancial.Api.Data.Migrations
{
    /// <summary>Adds the index that pages of assets are read in order from.</summary>
    /// <remarks>Additive. Down removes only the index and loses no data.</remarks>
    public partial class AddAssetNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId_Name_Id",
                table: "Assets",
                columns: new[] { "UserId", "Name", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Assets_UserId_Name_Id",
                table: "Assets");
        }
    }
}
