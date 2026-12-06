using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedScheduleShadowFks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Schedule_TransportOffer_TransportOfferId",
                table: "Schedule");

            migrationBuilder.DropForeignKey(
                name: "FK_Schedule_Transports_TransportId",
                table: "Schedule");

            migrationBuilder.DropForeignKey(
                name: "FK_TransportOffer_Schedule_ScheduleId",
                table: "TransportOffer");

            migrationBuilder.DropIndex(
                name: "IX_Schedule_TransportId",
                table: "Schedule");

            migrationBuilder.DropIndex(
                name: "IX_Schedule_TransportOfferId",
                table: "Schedule");

            migrationBuilder.DropColumn(
                name: "TransportId",
                table: "Schedule");

            migrationBuilder.DropColumn(
                name: "TransportOfferId",
                table: "Schedule");

            migrationBuilder.AddForeignKey(
                name: "FK_TransportOffer_Schedule_ScheduleId",
                table: "TransportOffer",
                column: "ScheduleId",
                principalTable: "Schedule",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TransportOffer_Schedule_ScheduleId",
                table: "TransportOffer");

            migrationBuilder.AddColumn<Guid>(
                name: "TransportId",
                table: "Schedule",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TransportOfferId",
                table: "Schedule",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Schedule_TransportId",
                table: "Schedule",
                column: "TransportId");

            migrationBuilder.CreateIndex(
                name: "IX_Schedule_TransportOfferId",
                table: "Schedule",
                column: "TransportOfferId");

            migrationBuilder.AddForeignKey(
                name: "FK_Schedule_TransportOffer_TransportOfferId",
                table: "Schedule",
                column: "TransportOfferId",
                principalTable: "TransportOffer",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Schedule_Transports_TransportId",
                table: "Schedule",
                column: "TransportId",
                principalTable: "Transports",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TransportOffer_Schedule_ScheduleId",
                table: "TransportOffer",
                column: "ScheduleId",
                principalTable: "Schedule",
                principalColumn: "Id");
        }
    }
}
