using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Publisher_CRM.Migrations
{
    /// <inheritdoc />
    public partial class EnquiryItem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesCallEnquiryItems_Salescall_SalesCallId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.AlterColumn<int>(
                name: "SalesCallId",
                table: "SalesCallEnquiryItems",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedTime",
                table: "SalesCallEnquiryItems",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<decimal>(
                name: "CustomPrice",
                table: "SalesCallEnquiryItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "CustomRemark",
                table: "SalesCallEnquiryItems",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EnquiryRecordId",
                table: "SalesCallEnquiryItems",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SeriesId",
                table: "SalesCallEnquiryItems",
                type: "int",
                nullable: true);

            // Safely add LeadViewModels columns only if they do not already exist
            migrationBuilder.Sql(@"
                IF COL_LENGTH('LeadViewModels', 'Deadline') IS NULL
                    ALTER TABLE [LeadViewModels] ADD [Deadline] datetime2 NULL;

                IF COL_LENGTH('LeadViewModels', 'EnquiryDate') IS NULL
                    ALTER TABLE [LeadViewModels] ADD [EnquiryDate] datetime2 NOT NULL DEFAULT GETDATE();

                IF COL_LENGTH('LeadViewModels', 'EventName') IS NULL
                    ALTER TABLE [LeadViewModels] ADD [EventName] nvarchar(max) NULL;

                IF COL_LENGTH('LeadViewModels', 'Source') IS NULL
                    ALTER TABLE [LeadViewModels] ADD [Source] nvarchar(max) NULL;
            ");

            migrationBuilder.CreateIndex(
                name: "IX_SalesCallEnquiryItems_EnquiryRecordId",
                table: "SalesCallEnquiryItems",
                column: "EnquiryRecordId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesCallEnquiryItems_LeadViewModels_EnquiryRecordId",
                table: "SalesCallEnquiryItems",
                column: "EnquiryRecordId",
                principalTable: "LeadViewModels",
                principalColumn: "RecordId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesCallEnquiryItems_Salescall_SalesCallId",
                table: "SalesCallEnquiryItems",
                column: "SalesCallId",
                principalTable: "Salescall",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesCallEnquiryItems_LeadViewModels_EnquiryRecordId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesCallEnquiryItems_Salescall_SalesCallId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropIndex(
                name: "IX_SalesCallEnquiryItems_EnquiryRecordId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "CreatedTime",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "CustomPrice",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "CustomRemark",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "EnquiryRecordId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "SeriesId",
                table: "SalesCallEnquiryItems");

            migrationBuilder.DropColumn(
                name: "EnquiryDate",
                table: "LeadViewModels");

            migrationBuilder.DropColumn(
                name: "EventName",
                table: "LeadViewModels");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "LeadViewModels");

            migrationBuilder.AlterColumn<int>(
                name: "SalesCallId",
                table: "SalesCallEnquiryItems",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesCallEnquiryItems_Salescall_SalesCallId",
                table: "SalesCallEnquiryItems",
                column: "SalesCallId",
                principalTable: "Salescall",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}