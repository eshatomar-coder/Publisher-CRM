using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class newthingstooadd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Area_Code",
                table: "Account",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Balance_LCY",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Credit_Limit_LCY",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Critical_Due_Amount",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Due",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Location_Code",
                table: "Account",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Not_Due_Amount",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Past_Due_Amount",
                table: "Account",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Payment_Terms_Code",
                table: "Account",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Area_Code",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Balance_LCY",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Credit_Limit_LCY",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Critical_Due_Amount",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Due",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Location_Code",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Not_Due_Amount",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Past_Due_Amount",
                table: "Account");

            migrationBuilder.DropColumn(
                name: "Payment_Terms_Code",
                table: "Account");
        }
    }
}
