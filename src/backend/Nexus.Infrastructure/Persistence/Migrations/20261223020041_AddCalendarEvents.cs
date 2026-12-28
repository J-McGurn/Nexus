using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CalendarEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CalendarId = table.Column<Guid>(type: "uuid", nullable: false),
                    Origin = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Location = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    IsAllDay = table.Column<bool>(type: "boolean", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    StartLocal = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    EndLocal = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    TimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StartUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarEvents", x => x.Id);
                    table.CheckConstraint("CK_CalendarEvents_Origin", "\"Origin\" IN ('Nexus', 'Google')");
                    table.CheckConstraint("CK_CalendarEvents_Schedule", "(\"IsAllDay\" AND \"StartDate\" IS NOT NULL AND \"EndDate\" IS NOT NULL AND \"EndDate\" > \"StartDate\" AND \"StartLocal\" IS NULL AND \"EndLocal\" IS NULL AND \"TimeZoneId\" IS NULL AND \"StartUtc\" IS NULL AND \"EndUtc\" IS NULL) OR (NOT \"IsAllDay\" AND \"StartDate\" IS NULL AND \"EndDate\" IS NULL AND \"StartLocal\" IS NOT NULL AND \"EndLocal\" IS NOT NULL AND \"TimeZoneId\" IS NOT NULL AND \"StartUtc\" IS NOT NULL AND \"EndUtc\" IS NOT NULL AND \"EndUtc\" > \"StartUtc\")");
                    table.CheckConstraint("CK_CalendarEvents_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
                    table.ForeignKey(
                        name: "FK_CalendarEvents_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalendarEvents_Calendars_OwnerId_CalendarId",
                        columns: x => new { x.OwnerId, x.CalendarId },
                        principalTable: "Calendars",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_OwnerId_CalendarId_StartUtc_EndUtc",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "CalendarId", "StartUtc", "EndUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarEvents_OwnerId_StartDate_EndDate",
                table: "CalendarEvents",
                columns: new[] { "OwnerId", "StartDate", "EndDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CalendarEvents");
        }
    }
}
