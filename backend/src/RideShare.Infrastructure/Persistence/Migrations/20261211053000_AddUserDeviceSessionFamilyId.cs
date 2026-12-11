using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserDeviceSessionFamilyId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SessionFamilyId",
                table: "UserDevices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserDevices_User_SessionFamily_IsDeleted",
                table: "UserDevices",
                columns: new[] { "UserId", "SessionFamilyId", "IsDeleted" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserDevices_User_SessionFamily_IsDeleted",
                table: "UserDevices");

            migrationBuilder.DropColumn(
                name: "SessionFamilyId",
                table: "UserDevices");
        }
    }
}
