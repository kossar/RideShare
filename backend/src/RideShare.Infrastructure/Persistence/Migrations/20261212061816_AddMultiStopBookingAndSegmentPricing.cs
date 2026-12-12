using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiStopBookingAndSegmentPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DropoffStopId",
                table: "Transports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EstimatedPickupAt",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PickupStopId",
                table: "Transports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PriceFromStart",
                table: "TransportOfferStops",
                type: "numeric(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transports_DropoffStopId",
                table: "Transports",
                column: "DropoffStopId",
                filter: "\"DropoffStopId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Transports_PickupStopId",
                table: "Transports",
                column: "PickupStopId",
                filter: "\"PickupStopId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Transports_TransportOfferStops_DropoffStopId",
                table: "Transports",
                column: "DropoffStopId",
                principalTable: "TransportOfferStops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Transports_TransportOfferStops_PickupStopId",
                table: "Transports",
                column: "PickupStopId",
                principalTable: "TransportOfferStops",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transports_TransportOfferStops_DropoffStopId",
                table: "Transports");

            migrationBuilder.DropForeignKey(
                name: "FK_Transports_TransportOfferStops_PickupStopId",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_Transports_DropoffStopId",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_Transports_PickupStopId",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "DropoffStopId",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "EstimatedPickupAt",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "PickupStopId",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "PriceFromStart",
                table: "TransportOfferStops");
        }
    }
}
