using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTripShareActiveUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TripShares_Transport_User_Active",
                table: "TripShares");

            migrationBuilder.Sql(
                """
                WITH ranked AS (
                    SELECT "Id",
                           ROW_NUMBER() OVER (
                               PARTITION BY "TransportId", "CreatedByUserId"
                               ORDER BY "CreatedAt" DESC, "Id" DESC
                           ) AS rn
                    FROM "TripShares"
                    WHERE "IsDeleted" = false AND "RevokedAtUtc" IS NULL
                )
                UPDATE "TripShares" s
                SET "RevokedAtUtc" = NOW(), "ModifiedAt" = NOW()
                FROM ranked r
                WHERE s."Id" = r."Id" AND r.rn > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TripShares_Transport_User_Active",
                table: "TripShares",
                columns: new[] { "TransportId", "CreatedByUserId" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"RevokedAtUtc\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TripShares_Transport_User_Active",
                table: "TripShares");

            migrationBuilder.CreateIndex(
                name: "IX_TripShares_Transport_User_Active",
                table: "TripShares",
                columns: new[] { "TransportId", "CreatedByUserId", "IsDeleted", "RevokedAtUtc", "ExpiresAtUtc" });
        }
    }
}
