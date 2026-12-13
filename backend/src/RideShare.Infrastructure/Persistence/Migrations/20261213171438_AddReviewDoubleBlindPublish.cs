using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewDoubleBlindPublish : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reviews_RevieweeId_IsDeleted_CreatedAt",
                table: "Reviews");

            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                table: "Reviews",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "Reviews",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_IsDeleted_IsPublished_TransportId",
                table: "Reviews",
                columns: new[] { "IsDeleted", "IsPublished", "TransportId" });

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_RevieweeId_IsDeleted_IsPublished_CreatedAt",
                table: "Reviews",
                columns: new[] { "RevieweeId", "IsDeleted", "IsPublished", "CreatedAt" });

            migrationBuilder.Sql("""
                UPDATE "Reviews"
                SET "IsPublished" = TRUE,
                    "PublishedAt" = COALESCE("PublishedAt", "CreatedAt")
                WHERE "IsDeleted" = FALSE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reviews_IsDeleted_IsPublished_TransportId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_RevieweeId_IsDeleted_IsPublished_CreatedAt",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "IsPublished",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "Reviews");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_RevieweeId_IsDeleted_CreatedAt",
                table: "Reviews",
                columns: new[] { "RevieweeId", "IsDeleted", "CreatedAt" });
        }
    }
}
