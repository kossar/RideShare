using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferWaitlistEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OfferWaitlistEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransportOfferId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedSeats = table.Column<int>(type: "integer", nullable: false),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferWaitlistEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfferWaitlistEntries_TransportOffer_TransportOfferId",
                        column: x => x.TransportOfferId,
                        principalTable: "TransportOffer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OfferWaitlistEntries_User_UserId",
                        column: x => x.UserId,
                        principalTable: "User",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfferWaitlistEntries_Active_Offer_User",
                table: "OfferWaitlistEntries",
                columns: new[] { "TransportOfferId", "UserId" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"NotifiedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OfferWaitlistEntries_Offer_Active_Seats",
                table: "OfferWaitlistEntries",
                columns: new[] { "TransportOfferId", "IsDeleted", "NotifiedAt", "RequestedSeats" });

            migrationBuilder.CreateIndex(
                name: "IX_OfferWaitlistEntries_User_Active",
                table: "OfferWaitlistEntries",
                columns: new[] { "UserId", "IsDeleted", "NotifiedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfferWaitlistEntries");
        }
    }
}
