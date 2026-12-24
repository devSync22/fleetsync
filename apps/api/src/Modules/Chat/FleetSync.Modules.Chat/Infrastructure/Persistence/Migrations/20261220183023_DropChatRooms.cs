using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FleetSync.Modules.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropChatRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatRooms",
                schema: "chat");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatRooms",
                schema: "chat",
                columns: table => new
                {
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    CoordinatorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CustomerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DriverUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    MechanicUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    OrderStatus = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TripId = table.Column<Guid>(type: "uuid", nullable: false),
                    TripNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TripStatus = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatRooms", x => x.OrderId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_CoordinatorUserId",
                schema: "chat",
                table: "ChatRooms",
                column: "CoordinatorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_CustomerUserId",
                schema: "chat",
                table: "ChatRooms",
                column: "CustomerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_DriverUserId",
                schema: "chat",
                table: "ChatRooms",
                column: "DriverUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_MechanicUserId",
                schema: "chat",
                table: "ChatRooms",
                column: "MechanicUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatRooms_OrderNumber",
                schema: "chat",
                table: "ChatRooms",
                column: "OrderNumber",
                unique: true);
        }
    }
}
