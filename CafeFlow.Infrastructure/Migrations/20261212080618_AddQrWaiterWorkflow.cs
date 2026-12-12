using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CafeFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddQrWaiterWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GuestName",
                table: "Orders",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPaid",
                table: "Orders",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SentToKitchenUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ServedUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SettlementGroupId",
                table: "Orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "Orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "WaiterConfirmedUtc",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WaiterId",
                table: "Orders",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WaiterName",
                table: "Orders",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreparingUtc",
                table: "OrderItems",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadyUtc",
                table: "OrderItems",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ServedUtc",
                table: "OrderItems",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "OrderItems",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "QrToken",
                table: "CafeTables",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("UPDATE [CafeTables] SET [QrToken] = LOWER(SUBSTRING(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', ''), 1, 16)) WHERE [QrToken] = N''");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_IsPaid",
                table: "Orders",
                column: "IsPaid");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_SettlementGroupId",
                table: "Orders",
                column: "SettlementGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_CafeTables_QrToken",
                table: "CafeTables",
                column: "QrToken",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_IsPaid",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_SettlementGroupId",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_CafeTables_QrToken",
                table: "CafeTables");

            migrationBuilder.DropColumn(
                name: "GuestName",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "IsPaid",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PaidUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "SentToKitchenUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ServedUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "SettlementGroupId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "WaiterConfirmedUtc",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "WaiterId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "WaiterName",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PreparingUtc",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "ReadyUtc",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "ServedUtc",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "QrToken",
                table: "CafeTables");
        }
    }
}
