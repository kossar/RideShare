using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Transports_Need_IsDeleted_Status",
                table: "Transports",
                columns: new[] { "TransportNeedId", "IsDeleted", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Transports_Offer_IsDeleted_Status",
                table: "Transports",
                columns: new[] { "TransportOfferId", "IsDeleted", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_QuestionAnswer_IsDeleted_CreatedAt",
                table: "QuestionAnswer",
                columns: new[] { "IsDeleted", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Location_Coordinates",
                table: "Location",
                columns: new[] { "Latitude", "Longitude" },
                filter: "\"Latitude\" IS NOT NULL AND \"Longitude\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_Need_IsDeleted_Status",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_Transports_Offer_IsDeleted_Status",
                table: "Transports");

            migrationBuilder.DropIndex(
                name: "IX_QuestionAnswer_IsDeleted_CreatedAt",
                table: "QuestionAnswer");

            migrationBuilder.DropIndex(
                name: "IX_Location_Coordinates",
                table: "Location");
        }
    }
}
