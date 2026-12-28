using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarPushChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChannelExpiresUtc",
                table: "ExternalCalendarSyncStates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChannelId",
                table: "ExternalCalendarSyncStates",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ChannelResourceId",
                table: "ExternalCalendarSyncStates",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ChannelTokenHash",
                table: "ExternalCalendarSyncStates",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalCalendarSyncStates_ChannelId",
                table: "ExternalCalendarSyncStates",
                column: "ChannelId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExternalCalendarSyncStates_ChannelId",
                table: "ExternalCalendarSyncStates");

            migrationBuilder.DropColumn(
                name: "ChannelExpiresUtc",
                table: "ExternalCalendarSyncStates");

            migrationBuilder.DropColumn(
                name: "ChannelId",
                table: "ExternalCalendarSyncStates");

            migrationBuilder.DropColumn(
                name: "ChannelResourceId",
                table: "ExternalCalendarSyncStates");

            migrationBuilder.DropColumn(
                name: "ChannelTokenHash",
                table: "ExternalCalendarSyncStates");
        }
    }
}
