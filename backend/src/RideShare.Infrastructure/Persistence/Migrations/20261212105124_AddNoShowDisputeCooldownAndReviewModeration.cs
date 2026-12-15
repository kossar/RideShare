using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNoShowDisputeCooldownAndReviewModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "NoShowCooldownUntilUtc",
                table: "User",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisputeReason",
                table: "Reports",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DisputedAt",
                table: "Reports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DisputedByUserId",
                table: "Reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TargetReviewId",
                table: "Reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TransportId",
                table: "Reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reports_TargetReviewId",
                table: "Reports",
                column: "TargetReviewId",
                filter: "\"TargetReviewId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reports_Transport_Category_Status",
                table: "Reports",
                columns: new[] { "TransportId", "IsDeleted", "Category", "Status" },
                filter: "\"TransportId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Reports_Reviews_TargetReviewId",
                table: "Reports",
                column: "TargetReviewId",
                principalTable: "Reviews",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Reports_Transports_TransportId",
                table: "Reports",
                column: "TransportId",
                principalTable: "Transports",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Reports_Reviews_TargetReviewId",
                table: "Reports");

            migrationBuilder.DropForeignKey(
                name: "FK_Reports_Transports_TransportId",
                table: "Reports");

            migrationBuilder.DropIndex(
                name: "IX_Reports_TargetReviewId",
                table: "Reports");

            migrationBuilder.DropIndex(
                name: "IX_Reports_Transport_Category_Status",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "NoShowCooldownUntilUtc",
                table: "User");

            migrationBuilder.DropColumn(
                name: "DisputeReason",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "DisputedAt",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "DisputedByUserId",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "TargetReviewId",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "TransportId",
                table: "Reports");
        }
    }
}
