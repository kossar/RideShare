using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransportStatusIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Transports_IsDeleted_Status",
                table: "Transports",
                columns: new[] { "IsDeleted", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transports_IsDeleted_Status",
                table: "Transports");
        }
    }
}
