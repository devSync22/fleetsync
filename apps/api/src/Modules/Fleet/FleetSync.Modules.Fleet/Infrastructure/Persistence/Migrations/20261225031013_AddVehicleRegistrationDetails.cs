using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Fleet.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleRegistrationDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ChassisNumber",
                schema: "fleet",
                table: "Vehicles",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModelYear",
                schema: "fleet",
                table: "Vehicles",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Vehicles_ChassisNumber",
                schema: "fleet",
                table: "Vehicles",
                column: "ChassisNumber",
                unique: true,
                filter: "\"ChassisNumber\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Vehicles_ChassisNumber",
                schema: "fleet",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "ChassisNumber",
                schema: "fleet",
                table: "Vehicles");

            migrationBuilder.DropColumn(
                name: "ModelYear",
                schema: "fleet",
                table: "Vehicles");
        }
    }
}
