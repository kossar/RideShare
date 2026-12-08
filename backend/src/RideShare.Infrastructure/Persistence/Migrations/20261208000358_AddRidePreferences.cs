using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRidePreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FlexiblePickup",
                table: "TransportOffer",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LuggageSize",
                table: "TransportOffer",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PetsAllowed",
                table: "TransportOffer",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SmokingAllowed",
                table: "TransportOffer",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FlexiblePickup",
                table: "TransportNeed",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LuggageSize",
                table: "TransportNeed",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PetsAllowed",
                table: "TransportNeed",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SmokingAllowed",
                table: "TransportNeed",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_LuggageSize_PetsAllowed_Smoki~",
                table: "TransportOffer",
                columns: new[] { "IsDeleted", "IsAd", "LuggageSize", "PetsAllowed", "SmokingAllowed", "FlexiblePickup", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TransportNeed_IsDeleted_IsAd_LuggageSize_PetsAllowed_Smokin~",
                table: "TransportNeed",
                columns: new[] { "IsDeleted", "IsAd", "LuggageSize", "PetsAllowed", "SmokingAllowed", "FlexiblePickup", "StartAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_LuggageSize_PetsAllowed_Smoki~",
                table: "TransportOffer");

            migrationBuilder.DropIndex(
                name: "IX_TransportNeed_IsDeleted_IsAd_LuggageSize_PetsAllowed_Smokin~",
                table: "TransportNeed");

            migrationBuilder.DropColumn(
                name: "FlexiblePickup",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "LuggageSize",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "PetsAllowed",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "SmokingAllowed",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "FlexiblePickup",
                table: "TransportNeed");

            migrationBuilder.DropColumn(
                name: "LuggageSize",
                table: "TransportNeed");

            migrationBuilder.DropColumn(
                name: "PetsAllowed",
                table: "TransportNeed");

            migrationBuilder.DropColumn(
                name: "SmokingAllowed",
                table: "TransportNeed");
        }
    }
}
