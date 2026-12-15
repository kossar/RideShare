using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransportReviewRemindersProcessedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewRemindersProcessedAt",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Transports"
                SET "ReviewRemindersProcessedAt" = COALESCE("ModifiedAt", "CreatedAt")
                WHERE "Status" = 40 AND "ReviewRemindersProcessedAt" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports",
                columns: new[] { "IsDeleted", "Status", "ReviewRemindersProcessedAt" },
                filter: "\"IsDeleted\" = false AND \"Status\" = 40 AND \"ReviewRemindersProcessedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports");

            migrationBuilder.DropColumn(
                name: "ReviewRemindersProcessedAt",
                table: "Transports");
        }
    }
}
