using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class orderpage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "HoExpectedDate",
                table: "orderManagementViewModels",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NoOfTitles",
                table: "orderManagementViewModels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrderCreatedBy",
                table: "orderManagementViewModels",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderDateTime",
                table: "orderManagementViewModels",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderPromiseDate",
                table: "orderManagementViewModels",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TotalQuantity",
                table: "orderManagementViewModels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalValue",
                table: "orderManagementViewModels",
                type: "decimal(18,2)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HoExpectedDate",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "NoOfTitles",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "OrderCreatedBy",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "OrderDateTime",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "OrderPromiseDate",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "TotalQuantity",
                table: "orderManagementViewModels");

            migrationBuilder.DropColumn(
                name: "TotalValue",
                table: "orderManagementViewModels");
        }
    }
}
