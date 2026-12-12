using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransportReliabilityTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAt",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelledByUserId",
                table: "Transports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLateCancellation",
                table: "Transports",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "RespondedAt",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WasAccepted",
                table: "Transports",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Transports_CancelledByUserId_Status_CancelledAt",
                table: "Transports",
                columns: new[] { "CancelledByUserId", "IsDeleted", "Status", "CancelledAt" },
                filter: "\"IsDeleted\" = false AND \"Status\" = 50 AND \"CancelledByUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Transports_IsDeleted_RespondedAt",
                table: "Transports",
                columns: new[] { "IsDeleted", "RespondedAt" },
                filter: "\"IsDeleted\" = false AND \"RespondedAt\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_CancelledByUserId_Status_CancelledAt",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_Transports_IsDeleted_RespondedAt",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "CancelledByUserId",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "IsLateCancellation",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "RespondedAt",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "WasAccepted",
                table: "Transports");
        }
    }
}
