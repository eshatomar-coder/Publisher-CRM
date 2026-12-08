using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class LinkItemsToOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BcLineNo",
                table: "SalesCallEnquiryItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BcSoNo",
                table: "SalesCallEnquiryItems",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrderRecordId",
                table: "SalesCallEnquiryItems",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalesCallEnquiryItems_OrderRecordId",
                table: "SalesCallEnquiryItems",
                column: "OrderRecordId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesCallEnquiryItems_orderManagementViewModels_OrderRecordId",
                table: "SalesCallEnquiryItems",
                column: "OrderRecordId",
                principalTable: "orderManagementViewModels",
                principalColumn: "RecordId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesCallEnquiryItems_orderManagementViewModels_OrderRecordId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropIndex(
                name: "IX_SalesCallEnquiryItems_OrderRecordId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "BcLineNo",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "BcSoNo",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "OrderRecordId",
                table: "SalesCallEnquiryItems");
        }
    }
}
