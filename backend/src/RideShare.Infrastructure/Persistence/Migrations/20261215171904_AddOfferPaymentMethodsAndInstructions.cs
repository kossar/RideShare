using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RideShare.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOfferPaymentMethodsAndInstructions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AcceptsBankTransfer",
                table: "TransportOffer",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AcceptsCash",
                table: "TransportOffer",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PaymentInstructions",
                table: "TransportOffer",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_AcceptsCash_AcceptsBankTransf~",
                table: "TransportOffer",
                columns: new[] { "IsDeleted", "IsAd", "AcceptsCash", "AcceptsBankTransfer", "StartAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransportOffer_IsDeleted_IsAd_AcceptsCash_AcceptsBankTransf~",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "AcceptsBankTransfer",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "AcceptsCash",
                table: "TransportOffer");

            migrationBuilder.DropColumn(
                name: "PaymentInstructions",
                table: "TransportOffer");
        }
    }
}
