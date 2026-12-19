using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferWaitlistSegmentStops : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DropoffStopId",
                table: "OfferWaitlistEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PickupStopId",
                table: "OfferWaitlistEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfferWaitlistEntries_DropoffStopId",
                table: "OfferWaitlistEntries",
                column: "DropoffStopId",
                filter: "\"DropoffStopId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OfferWaitlistEntries_PickupStopId",
                table: "OfferWaitlistEntries",
                column: "PickupStopId",
                filter: "\"PickupStopId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_OfferWaitlistEntries_TransportOfferStops_DropoffStopId",
                table: "OfferWaitlistEntries",
                column: "DropoffStopId",
                principalTable: "TransportOfferStops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OfferWaitlistEntries_TransportOfferStops_PickupStopId",
                table: "OfferWaitlistEntries",
                column: "PickupStopId",
                principalTable: "TransportOfferStops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OfferWaitlistEntries_TransportOfferStops_DropoffStopId",
                table: "OfferWaitlistEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_OfferWaitlistEntries_TransportOfferStops_PickupStopId",
                table: "OfferWaitlistEntries");

            migrationBuilder.DropIndex(
                name: "IX_OfferWaitlistEntries_DropoffStopId",
                table: "OfferWaitlistEntries");

            migrationBuilder.DropIndex(
                name: "IX_OfferWaitlistEntries_PickupStopId",
                table: "OfferWaitlistEntries");

            migrationBuilder.DropColumn(
                name: "DropoffStopId",
                table: "OfferWaitlistEntries");

            migrationBuilder.DropColumn(
                name: "PickupStopId",
                table: "OfferWaitlistEntries");
        }
    }
}
