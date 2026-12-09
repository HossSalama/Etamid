using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Etamid.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDealShippingCoordinates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ShippingLatitude",
                table: "Deals",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ShippingLongitude",
                table: "Deals",
                type: "decimal(9,6)",
                precision: 9,
                scale: 6,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShippingLatitude",
                table: "Deals");

            migrationBuilder.DropColumn(
                name: "ShippingLongitude",
                table: "Deals");
        }
    }
}
