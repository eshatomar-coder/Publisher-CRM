using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class CountsThatDeletedLater : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FollowUpCount",
                table: "Salescall",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IssueCount",
                table: "Salescall",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RemarkCount",
                table: "Salescall",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FollowUpCount",
                table: "Salescall");

            migrationBuilder.DropColumn(
                name: "IssueCount",
                table: "Salescall");

            migrationBuilder.DropColumn(
                name: "RemarkCount",
                table: "Salescall");
        }
    }
}
