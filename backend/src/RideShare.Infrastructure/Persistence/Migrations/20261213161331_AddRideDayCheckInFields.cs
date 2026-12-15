using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRideDayCheckInFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DriverCheckInDelayMinutes",
                table: "Transports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DriverCheckInStatus",
                table: "Transports",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "DriverCheckInUpdatedAtUtc",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PassengerCheckInDelayMinutes",
                table: "Transports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PassengerCheckInStatus",
                table: "Transports",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PassengerCheckInUpdatedAtUtc",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DriverCheckInDelayMinutes",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "DriverCheckInStatus",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "DriverCheckInUpdatedAtUtc",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "PassengerCheckInDelayMinutes",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "PassengerCheckInStatus",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "PassengerCheckInUpdatedAtUtc",
                table: "Transports");
        }
    }
}
