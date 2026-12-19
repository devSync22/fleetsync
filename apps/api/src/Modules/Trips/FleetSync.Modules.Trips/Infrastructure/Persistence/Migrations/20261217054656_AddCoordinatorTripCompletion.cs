using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Trips.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCoordinatorTripCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CompletedByUserId",
                schema: "trips",
                table: "Trips",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletionReason",
                schema: "trips",
                table: "Trips",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // Every trip completed so far was completed by its driver.
            migrationBuilder.Sql(
                "UPDATE trips.\"Trips\" SET \"CompletedByUserId\" = \"DriverUserId\" WHERE \"Status\" = 'Completed';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletedByUserId",
                schema: "trips",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "CompletionReason",
                schema: "trips",
                table: "Trips");
        }
    }
}
