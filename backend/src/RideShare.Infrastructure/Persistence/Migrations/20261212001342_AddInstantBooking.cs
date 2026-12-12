using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInstantBooking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "InstantBookEnabled",
                table: "TransportOffer",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "InstantBookMinRating",
                table: "TransportOffer",
                type: "numeric(3,2)",
                precision: 3,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InstantBookVerifiedOnly",
                table: "TransportOffer",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_InstantBookEnabled_StartAt_Cr~",
                table: "TransportOffer",
                columns: new[] { "IsDeleted", "IsAd", "InstantBookEnabled", "StartAt", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_InstantBookEnabled_StartAt_Cr~",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "InstantBookEnabled",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "InstantBookMinRating",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "InstantBookVerifiedOnly",
                table: "TransportOffer");
        }
    }
}
