using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Trips.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProofOfDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProofsOfDelivery",
                schema: "trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CargoCondition = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Signature = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProofsOfDelivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProofsOfDelivery_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "trips",
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProofOfDeliveryPhotos",
                schema: "trips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProofOfDeliveryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProofOfDeliveryPhotos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProofOfDeliveryPhotos_ProofsOfDelivery_ProofOfDeliveryId",
                        column: x => x.ProofOfDeliveryId,
                        principalSchema: "trips",
                        principalTable: "ProofsOfDelivery",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProofOfDeliveryPhotos_ProofOfDeliveryId_Position",
                schema: "trips",
                table: "ProofOfDeliveryPhotos",
                columns: new[] { "ProofOfDeliveryId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProofsOfDelivery_TripId",
                schema: "trips",
                table: "ProofsOfDelivery",
                column: "TripId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProofOfDeliveryPhotos",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "ProofsOfDelivery",
                schema: "trips");
        }
    }
}
