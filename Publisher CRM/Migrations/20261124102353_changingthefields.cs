using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class changingthefields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Solution",
                table: "RaiseIssues");

            migrationBuilder.RenameColumn(
                name: "Remarks",
                table: "RaiseIssues",
                newName: "ResolutionRemark");

            migrationBuilder.AlterColumn<string>(
                name: "OrderId",
                table: "RaiseIssues",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "EnquiryId",
                table: "RaiseIssues",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ResolutionRemark",
                table: "RaiseIssues",
                newName: "Remarks");

            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "RaiseIssues",
                type: "int",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "EnquiryId",
                table: "RaiseIssues",
                type: "int",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Solution",
                table: "RaiseIssues",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }
    }
}
