using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSavedAlertRidePreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FlexiblePickup",
                table: "SavedAlerts",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LuggageSize",
                table: "SavedAlerts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PetsAllowed",
                table: "SavedAlerts",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SmokingAllowed",
                table: "SavedAlerts",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SavedAlerts_IsDeleted_IsActive_AdType_LuggageSize_PetsAllow~",
                table: "SavedAlerts",
                columns: new[] { "IsDeleted", "IsActive", "AdType", "LuggageSize", "PetsAllowed", "SmokingAllowed", "FlexiblePickup" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SavedAlerts_IsDeleted_IsActive_AdType_LuggageSize_PetsAllow~",
                table: "SavedAlerts");

            migrationBuilder.DropColumn(
                name: "FlexiblePickup",
                table: "SavedAlerts");

            migrationBuilder.DropColumn(
                name: "LuggageSize",
                table: "SavedAlerts");

            migrationBuilder.DropColumn(
                name: "PetsAllowed",
                table: "SavedAlerts");

            migrationBuilder.DropColumn(
                name: "SmokingAllowed",
                table: "SavedAlerts");
        }
    }
}
