using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransportOfferLiveLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "LiveHeading",
                table: "TransportOffer",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LiveLatitude",
                table: "TransportOffer",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LiveLocationExpiresAtUtc",
                table: "TransportOffer",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LiveLocationUpdatedAtUtc",
                table: "TransportOffer",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LiveLongitude",
                table: "TransportOffer",
                type: "double precision",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransportOffer_LiveLocationExpiresAtUtc",
                table: "TransportOffer",
                column: "LiveLocationExpiresAtUtc",
                filter: "\"LiveLocationExpiresAtUtc\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransportOffer_LiveLocationExpiresAtUtc",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LiveHeading",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LiveLatitude",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LiveLocationExpiresAtUtc",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LiveLocationUpdatedAtUtc",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LiveLongitude",
                table: "TransportOffer");
        }
    }
}
