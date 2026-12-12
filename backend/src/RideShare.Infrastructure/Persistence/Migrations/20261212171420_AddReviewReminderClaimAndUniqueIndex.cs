using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewReminderClaimAndUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewRemindersClaimedUntilUtc",
                table: "Transports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports",
                columns: new[] { "IsDeleted", "Status", "ReviewRemindersProcessedAt", "ReviewRemindersClaimedUntilUtc" },
                filter: "\"IsDeleted\" = false AND \"Status\" = 40 AND \"ReviewRemindersProcessedAt\" IS NULL");

            migrationBuilder.Sql(
                """
                WITH ranked AS (
                    SELECT "Id",
                           ROW_NUMBER() OVER (
                               PARTITION BY "UserId", "RelatedTransportId", "Type"
                               ORDER BY "CreatedAt" ASC, "Id" ASC
                           ) AS rn
                    FROM "Notifications"
                    WHERE "IsDeleted" = false AND "RelatedTransportId" IS NOT NULL AND "Type" = 7
                )
                UPDATE "Notifications" n
                SET "IsDeleted" = true, "DeletedAt" = NOW()
                FROM ranked r
                WHERE n."Id" = r."Id" AND r.rn > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_Unique_ReviewReminder",
                table: "Notifications",
                columns: new[] { "UserId", "RelatedTransportId", "Type" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"RelatedTransportId\" IS NOT NULL AND \"Type\" = 7");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_Unique_ReviewReminder",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "ReviewRemindersClaimedUntilUtc",
                table: "Transports");

            migrationBuilder.CreateIndex(
                name: "IX_Transports_PendingReviewReminders",
                table: "Transports",
                columns: new[] { "IsDeleted", "Status", "ReviewRemindersProcessedAt" },
                filter: "\"IsDeleted\" = false AND \"Status\" = 40 AND \"ReviewRemindersProcessedAt\" IS NULL");
        }
    }
}
