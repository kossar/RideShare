using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLocationAndVehicleIsSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSnapshot",
                table: "Vehicle",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsSnapshot",
                table: "Location",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Vehicle_UserId_IsDeleted_IsSnapshot_CreatedAt",
                table: "Vehicle",
                columns: new[] { "UserId", "IsDeleted", "IsSnapshot", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Location_UserId_IsDeleted_IsSnapshot_CreatedAt",
                table: "Location",
                columns: new[] { "UserId", "IsDeleted", "IsSnapshot", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Vehicle_UserId_IsDeleted_IsSnapshot_CreatedAt",
                table: "Vehicle");

            migrationBuilder.DropIndex(
                name: "IX_Location_UserId_IsDeleted_IsSnapshot_CreatedAt",
                table: "Location");

            migrationBuilder.DropColumn(
                name: "IsSnapshot",
                table: "Vehicle");

            migrationBuilder.DropColumn(
                name: "IsSnapshot",
                table: "Location");
        }
    }
}
