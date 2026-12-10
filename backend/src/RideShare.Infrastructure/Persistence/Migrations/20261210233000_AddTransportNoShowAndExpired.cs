using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransportNoShowAndExpired : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NoShowReason",
                table: "Transports",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NoShowReportedAt",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "NoShowReportedByUserId",
                table: "Transports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transports_NoShowReportedByUserId",
                table: "Transports",
                column: "NoShowReportedByUserId",
                filter: "\"IsDeleted\" = false AND \"Status\" = 60");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_NoShowReportedByUserId",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "NoShowReason",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "NoShowReportedAt",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "NoShowReportedByUserId",
                table: "Transports");
        }
    }
}
