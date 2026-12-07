using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedUserRoleAuditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "UserRole"
                    DROP COLUMN IF EXISTS "IsDeleted",
                    DROP COLUMN IF EXISTS "CreatedAt",
                    DROP COLUMN IF EXISTS "ModifiedAt",
                    DROP COLUMN IF EXISTS "DeletedAt";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "UserRole"
                    ADD COLUMN IF NOT EXISTS "IsDeleted" boolean NOT NULL DEFAULT false,
                    ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    ADD COLUMN IF NOT EXISTS "ModifiedAt" timestamp with time zone NULL,
                    ADD COLUMN IF NOT EXISTS "DeletedAt" timestamp with time zone NULL;
                """);
        }
    }
}
