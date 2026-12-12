using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Trips.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTripsModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "trips");

            migrationBuilder.CreateSequence(
                name: "trip_number_seq",
                schema: "trips",
                startValue: 2300L);

            migrationBuilder.CreateTable(
                name: "Trips",
                schema: "trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Pickup_Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Pickup_City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Pickup_ContactName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Pickup_ContactPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Destination_Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Destination_City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Destination_ContactName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Destination_ContactPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    DeliverBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Cargo_Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Cargo_Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Cargo_WeightKg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Cargo_UnitsCount = table.Column<int>(type: "integer", nullable: false),
                    Cargo_UnitsDetail = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Cargo_Handling = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Cargo_Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DistanceKm = table.Column<int>(type: "integer", nullable: true),
                    RequiredVehicleType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PlannedStart = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PlannedEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: true),
                    DriverUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    MechanicUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CoordinatorNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartOdometerKm = table.Column<int>(type: "integer", nullable: true),
                    CargoPickedUpAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PickupHandedOverBy = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    PickupCargoCondition = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    PickupSealNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    DeliveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndOdometerKm = table.Column<int>(type: "integer", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trips", x => x.Id);
                    table.CheckConstraint("CK_Trips_EndOdometerAboveStart", "\"EndOdometerKm\" IS NULL OR \"EndOdometerKm\" > \"StartOdometerKm\"");
                    table.CheckConstraint("CK_Trips_PlannedWindow", "\"PlannedEnd\" > \"PlannedStart\"");
                });

            migrationBuilder.CreateTable(
                name: "TripAssignments",
                schema: "trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                    DriverUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MechanicUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripAssignments_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "trips",
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TripEvents",
                schema: "trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TripEvents_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "trips",
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripAssignments_TripId_AssignedAt",
                schema: "trips",
                table: "TripAssignments",
                columns: new[] { "TripId", "AssignedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TripEvents_TripId_OccurredAt",
                schema: "trips",
                table: "TripEvents",
                columns: new[] { "TripId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_DriverUserId_PlannedStart",
                schema: "trips",
                table: "Trips",
                columns: new[] { "DriverUserId", "PlannedStart" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_MechanicUserId_PlannedStart",
                schema: "trips",
                table: "Trips",
                columns: new[] { "MechanicUserId", "PlannedStart" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_OrderId_NotCancelled",
                schema: "trips",
                table: "Trips",
                column: "OrderId",
                unique: true,
                filter: "\"Status\" <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "IX_Trips_Status_PlannedStart",
                schema: "trips",
                table: "Trips",
                columns: new[] { "Status", "PlannedStart" });

            migrationBuilder.CreateIndex(
                name: "IX_Trips_TripNumber",
                schema: "trips",
                table: "Trips",
                column: "TripNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Trips_VehicleId_PlannedStart",
                schema: "trips",
                table: "Trips",
                columns: new[] { "VehicleId", "PlannedStart" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TripAssignments",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "TripEvents",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "Trips",
                schema: "trips");

            migrationBuilder.DropSequence(
                name: "trip_number_seq",
                schema: "trips");
        }
    }
}
