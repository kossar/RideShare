using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Category",
                table: "Reports",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.CreateIndex(
                name: "IX_Reports_IsDeleted_Status_Category_CreatedAt",
                table: "Reports",
                columns: new[] { "IsDeleted", "Status", "Category", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reports_IsDeleted_Status_Category_CreatedAt",
                table: "Reports");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Reports");
        }
    }
}
