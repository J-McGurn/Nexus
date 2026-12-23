using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGoogleCalendarAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Calendars_OwnerId_Kind",
                table: "Calendars");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Calendars_Kind",
                table: "Calendars");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CalendarEvents_Schedule",
                table: "CalendarEvents");

            migrationBuilder.AddColumn<string>(
                name: "AccessRole",
                table: "Calendars",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AccountId",
                table: "Calendars",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanModify",
                table: "Calendars",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ExternalCalendarId",
                table: "Calendars",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsSelected",
                table: "Calendars",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ExternalEtag",
                table: "CalendarEvents",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalEventId",
                table: "CalendarEvents",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExternalUpdatedUtc",
                table: "CalendarEvents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalWebLink",
                table: "CalendarEvents",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecurrenceExtra",
                table: "CalendarEvents",
                type: "text",
                nullable: true);

            // The calendars that already exist are NEXUS calendars, which are always shown. Only the personal one holds
            // events that can be changed.
            migrationBuilder.Sql("""UPDATE "Calendars" SET "IsSelected" = TRUE, "CanModify" = ("Kind" = 'Personal')""");

            migrationBuilder.CreateTable(
                name: "CalendarAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AccountLabel = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    GrantedScopes = table.Column<List<string>>(type: "text[]", nullable: false),
                    RefreshTokenCiphertext = table.Column<byte[]>(type: "bytea", nullable: false),
                    RefreshTokenNonce = table.Column<byte[]>(type: "bytea", nullable: false),
                    TokenKeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ConnectedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSuccessfulSyncUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastErrorUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextSyncUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarAccounts", x => x.Id);
                    table.UniqueConstraint("AK_CalendarAccounts_OwnerId_Id", x => new { x.OwnerId, x.Id });
                    table.CheckConstraint("CK_CalendarAccounts_Provider", "\"Provider\" IN ('Google')");
                    table.CheckConstraint("CK_CalendarAccounts_Status", "\"Status\" IN ('Connected', 'NeedsReconnection')");
                    table.ForeignKey(
                        name: "FK_CalendarAccounts_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CalendarAuthorisations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    StateHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    CodeVerifierCiphertext = table.Column<byte[]>(type: "bytea", nullable: false),
                    CodeVerifierNonce = table.Column<byte[]>(type: "bytea", nullable: false),
                    TokenKeyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarAuthorisations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalendarAuthorisations_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExternalCalendarSyncStates",
                columns: table => new
                {
                    CalendarId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    SyncToken = table.Column<string>(type: "text", nullable: true),
                    LastFullSyncUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSuccessfulSyncUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LastErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastErrorUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalCalendarSyncStates", x => x.CalendarId);
                    table.CheckConstraint("CK_ExternalCalendarSyncStates_Status", "\"Status\" IN ('Ok', 'Retrying', 'Failed', 'Unavailable')");
                    table.ForeignKey(
                        name: "FK_ExternalCalendarSyncStates_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExternalCalendarSyncStates_Calendars_OwnerId_CalendarId",
                        columns: x => new { x.OwnerId, x.CalendarId },
                        principalTable: "Calendars",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Calendars_OwnerId_AccountId_ExternalCalendarId",
                table: "Calendars",
                columns: new[] { "OwnerId", "AccountId", "ExternalCalendarId" },
                unique: true,
                filter: "\"ExternalCalendarId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Calendars_OwnerId_Kind",
                table: "Calendars",
                columns: new[] { "OwnerId", "Kind" },
                unique: true,
                filter: "\"Kind\" <> 'Google'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Calendars_Account",
                table: "Calendars",
                sql: "(\"Kind\" = 'Google') = (\"AccountId\" IS NOT NULL) AND (\"Kind\" = 'Google') = (\"ExternalCalendarId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Calendars_CanModify",
                table: "Calendars",
                sql: "NOT (\"CanModify\" AND \"AccessRole\" IS NOT NULL AND \"AccessRole\" IN ('reader', 'freeBusyReader'))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Calendars_Kind",
                table: "Calendars",
                sql: "\"Kind\" IN ('Personal', 'Tasks', 'Projects', 'Google')");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_CalendarId_ExternalEventId",
                table: "CalendarEvents",
                columns: new[] { "CalendarId", "ExternalEventId" },
                unique: true,
                filter: "\"ExternalEventId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CalendarEvents_External",
                table: "CalendarEvents",
                sql: "(\"Origin\" = 'Google') = (\"ExternalEventId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CalendarEvents_Schedule",
                table: "CalendarEvents",
                sql: "(\"IsAllDay\" AND \"StartDate\" IS NOT NULL AND \"EndDate\" IS NOT NULL AND \"EndDate\" > \"StartDate\" AND \"StartLocal\" IS NULL AND \"EndLocal\" IS NULL AND \"TimeZoneId\" IS NULL AND \"StartUtc\" IS NULL AND \"EndUtc\" IS NULL) OR (NOT \"IsAllDay\" AND \"StartDate\" IS NULL AND \"EndDate\" IS NULL AND \"StartLocal\" IS NOT NULL AND \"EndLocal\" IS NOT NULL AND \"TimeZoneId\" IS NOT NULL AND \"StartUtc\" IS NOT NULL AND \"EndUtc\" IS NOT NULL AND (\"EndUtc\" > \"StartUtc\" OR (\"Origin\" = 'Google' AND \"EndUtc\" = \"StartUtc\")))");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarAccounts_OwnerId_Provider",
                table: "CalendarAccounts",
                columns: new[] { "OwnerId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CalendarAccounts_Status_NextSyncUtc",
                table: "CalendarAccounts",
                columns: new[] { "Status", "NextSyncUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarAuthorisations_OwnerId",
                table: "CalendarAuthorisations",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarAuthorisations_StateHash",
                table: "CalendarAuthorisations",
                column: "StateHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalCalendarSyncStates_OwnerId_CalendarId",
                table: "ExternalCalendarSyncStates",
                columns: new[] { "OwnerId", "CalendarId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Calendars_CalendarAccounts_OwnerId_AccountId",
                table: "Calendars",
                columns: new[] { "OwnerId", "AccountId" },
                principalTable: "CalendarAccounts",
                principalColumns: new[] { "OwnerId", "Id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Mirrored calendars and their events are copies of what the provider holds, and the earlier schema has no
            // place for them.
            migrationBuilder.Sql("""DELETE FROM "Calendars" WHERE "Kind" = 'Google'""");

            migrationBuilder.DropForeignKey(
                name: "FK_Calendars_CalendarAccounts_OwnerId_AccountId",
                table: "Calendars");

            migrationBuilder.DropTable(
                name: "CalendarAccounts");

            migrationBuilder.DropTable(
                name: "CalendarAuthorisations");

            migrationBuilder.DropTable(
                name: "ExternalCalendarSyncStates");

            migrationBuilder.DropIndex(
                name: "IX_Calendars_OwnerId_AccountId_ExternalCalendarId",
                table: "Calendars");

            migrationBuilder.DropIndex(
                name: "IX_Calendars_OwnerId_Kind",
                table: "Calendars");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Calendars_Account",
                table: "Calendars");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Calendars_CanModify",
                table: "Calendars");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Calendars_Kind",
                table: "Calendars");

            migrationBuilder.DropIndex(
                name: "IX_CalendarEvents_CalendarId_ExternalEventId",
                table: "CalendarEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CalendarEvents_External",
                table: "CalendarEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CalendarEvents_Schedule",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "AccessRole",
                table: "Calendars");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "Calendars");

            migrationBuilder.DropColumn(
                name: "CanModify",
                table: "Calendars");

            migrationBuilder.DropColumn(
                name: "ExternalCalendarId",
                table: "Calendars");

            migrationBuilder.DropColumn(
                name: "IsSelected",
                table: "Calendars");

            migrationBuilder.DropColumn(
                name: "ExternalEtag",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "ExternalEventId",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "ExternalUpdatedUtc",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "ExternalWebLink",
                table: "CalendarEvents");

            migrationBuilder.DropColumn(
                name: "RecurrenceExtra",
                table: "CalendarEvents");

            migrationBuilder.CreateIndex(
                name: "IX_Calendars_OwnerId_Kind",
                table: "Calendars",
                columns: new[] { "OwnerId", "Kind" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Calendars_Kind",
                table: "Calendars",
                sql: "\"Kind\" IN ('Personal', 'Tasks', 'Projects')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CalendarEvents_Schedule",
                table: "CalendarEvents",
                sql: "(\"IsAllDay\" AND \"StartDate\" IS NOT NULL AND \"EndDate\" IS NOT NULL AND \"EndDate\" > \"StartDate\" AND \"StartLocal\" IS NULL AND \"EndLocal\" IS NULL AND \"TimeZoneId\" IS NULL AND \"StartUtc\" IS NULL AND \"EndUtc\" IS NULL) OR (NOT \"IsAllDay\" AND \"StartDate\" IS NULL AND \"EndDate\" IS NULL AND \"StartLocal\" IS NOT NULL AND \"EndLocal\" IS NOT NULL AND \"TimeZoneId\" IS NOT NULL AND \"StartUtc\" IS NOT NULL AND \"EndUtc\" IS NOT NULL AND \"EndUtc\" > \"StartUtc\")");
        }
    }
}
