using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopeActiveOfferUserIndexToNeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_Active_Offer_User",
                table: "Transports");

            migrationBuilder.CreateIndex(
                name: "IX_Transports_Active_Offer_User",
                table: "Transports",
                columns: new[] { "TransportOfferId", "TransportNeedId", "UserId" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"Status\" IN (10, 20)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_Active_Offer_User",
                table: "Transports");

            migrationBuilder.CreateIndex(
                name: "IX_Transports_Active_Offer_User",
                table: "Transports",
                columns: new[] { "TransportOfferId", "UserId" },
                unique: true,
                filter: "\"IsDeleted\" = false AND \"Status\" IN (10, 20)");
        }
    }
}
