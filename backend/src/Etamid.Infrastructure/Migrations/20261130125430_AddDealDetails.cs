using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Etamid.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDealDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DealDetails",
                table: "Deals",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DealDetails",
                table: "Deals");
        }
    }
}
