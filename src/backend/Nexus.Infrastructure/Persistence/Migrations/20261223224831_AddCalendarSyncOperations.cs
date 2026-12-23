using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarSyncOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GuestCount",
                table: "CalendarEvents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CalendarSyncNotices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CalendarId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DismissedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarSyncNotices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalendarSyncNotices_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CalendarSyncOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CalendarId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExternalEventId = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    AfterExternalEventId = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Fields = table.Column<int>(type: "integer", nullable: false),
                    OriginalStartLocal = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    Etag = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    EventTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RequestedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarSyncOperations", x => x.Id);
                    table.CheckConstraint("CK_CalendarSyncOperations_Kind", "\"Kind\" IN ('Create', 'Update', 'Delete', 'InstanceUpdate', 'InstanceDelete')");
                    table.CheckConstraint("CK_CalendarSyncOperations_State", "\"State\" IN ('Pending', 'Done', 'Failed', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_CalendarSyncOperations_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalendarSyncOperations_CalendarAccounts_OwnerId_AccountId",
                        columns: x => new { x.OwnerId, x.AccountId },
                        principalTable: "CalendarAccounts",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalendarSyncOperations_Calendars_OwnerId_CalendarId",
                        columns: x => new { x.OwnerId, x.CalendarId },
                        principalTable: "Calendars",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSyncNotices_OwnerId_CreatedUtc",
                table: "CalendarSyncNotices",
                columns: new[] { "OwnerId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSyncOperations_OwnerId_AccountId_State_RequestedUtc",
                table: "CalendarSyncOperations",
                columns: new[] { "OwnerId", "AccountId", "State", "RequestedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSyncOperations_OwnerId_CalendarId",
                table: "CalendarSyncOperations",
                columns: new[] { "OwnerId", "CalendarId" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSyncOperations_OwnerId_ExternalEventId",
                table: "CalendarSyncOperations",
                columns: new[] { "OwnerId", "ExternalEventId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CalendarSyncNotices");

            migrationBuilder.DropTable(
                name: "CalendarSyncOperations");

            migrationBuilder.DropColumn(
                name: "GuestCount",
                table: "CalendarEvents");
        }
    }
}
