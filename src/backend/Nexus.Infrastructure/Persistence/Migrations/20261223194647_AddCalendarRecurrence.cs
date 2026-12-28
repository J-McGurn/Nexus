using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarRecurrence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OriginalStartLocal",
                table: "CalendarEvents",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalStartTimeZoneId",
                table: "CalendarEvents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecurrenceRule",
                table: "CalendarEvents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RecurrenceUntilUtc",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecurringEventId",
                table: "CalendarEvents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "CalendarEvents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Confirmed");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_CalendarEvents_OwnerId_CalendarId_Id",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "CalendarId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_OwnerId_CalendarId_RecurringEventId",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "CalendarId", "RecurringEventId" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_OwnerId_RecurrenceUntilUtc",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "RecurrenceUntilUtc" },
                filter: "\"RecurrenceRule\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_RecurringEventId_OriginalStartLocal_Original~",
                table: "CalendarEvents",
                columns: new[] { "RecurringEventId", "OriginalStartLocal", "OriginalStartTimeZoneId" },
                unique: true,
                filter: "\"RecurringEventId\" IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CalendarEvents_Series",
                table: "CalendarEvents",
                sql: "(\"RecurringEventId\" IS NULL) = (\"OriginalStartLocal\" IS NULL) AND (\"RecurrenceRule\" IS NULL OR \"RecurringEventId\" IS NULL) AND (\"RecurrenceUntilUtc\" IS NULL OR \"RecurrenceRule\" IS NOT NULL) AND (\"OriginalStartTimeZoneId\" IS NULL OR \"RecurringEventId\" IS NOT NULL) AND (\"Status\" = 'Confirmed' OR \"RecurringEventId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CalendarEvents_Status",
                table: "CalendarEvents",
                sql: "\"Status\" IN ('Confirmed', 'Cancelled')");

            migrationBuilder.AddForeignKey(
                name: "FK_CalendarEvents_CalendarEvents_OwnerId_CalendarId_RecurringE~",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "CalendarId", "RecurringEventId" },
                principalTable: "CalendarEvents",
                principalColumns: new[] { "OwnerId", "CalendarId", "Id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CalendarEvents_CalendarEvents_OwnerId_CalendarId_RecurringE~",
                table: "CalendarEvents");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_CalendarEvents_OwnerId_CalendarId_Id",
                table: "CalendarEvents");

            migrationBuilder.DropIndex(
                name: "IX_CalendarEvents_OwnerId_CalendarId_RecurringEventId",
                table: "CalendarEvents");

            migrationBuilder.DropIndex(
                name: "IX_CalendarEvents_OwnerId_RecurrenceUntilUtc",
                table: "CalendarEvents");

            migrationBuilder.DropIndex(
                name: "IX_CalendarEvents_RecurringEventId_OriginalStartLocal_Original~",
                table: "CalendarEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CalendarEvents_Series",
                table: "CalendarEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CalendarEvents_Status",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "OriginalStartLocal",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "OriginalStartTimeZoneId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RecurrenceRule",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RecurrenceUntilUtc",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RecurringEventId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "CalendarEvents");
        }
    }
}
