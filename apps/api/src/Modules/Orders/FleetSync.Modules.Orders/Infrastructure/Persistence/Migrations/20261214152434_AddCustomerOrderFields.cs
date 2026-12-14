using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Orders.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerOrderFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Cargo_Description",
                schema: "orders",
                table: "TransportOrders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AddColumn<string>(
                name: "Cargo_HandlingFlags",
                schema: "orders",
                table: "TransportOrders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Cargo_Name",
                schema: "orders",
                table: "TransportOrders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransportOrders_CustomerCompanyId_CreatedAt",
                schema: "orders",
                table: "TransportOrders",
                columns: new[] { "CustomerCompanyId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransportOrders_CustomerCompanyId_CreatedAt",
                schema: "orders",
                table: "TransportOrders");

            migrationBuilder.DropColumn(
                name: "Cargo_HandlingFlags",
                schema: "orders",
                table: "TransportOrders");

            migrationBuilder.DropColumn(
                name: "Cargo_Name",
                schema: "orders",
                table: "TransportOrders");

            migrationBuilder.AlterColumn<string>(
                name: "Cargo_Description",
                schema: "orders",
                table: "TransportOrders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);
        }
    }
}
