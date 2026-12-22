using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkflowKeysAndHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_CompletedUtc_Status",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_Status",
                table: "Tasks");

            // 'Open' becomes to do (0) and 'Completed' becomes done (3).
            migrationBuilder.Sql(
                """
                ALTER TABLE "Tasks" ALTER COLUMN "Status" TYPE smallint
                USING (CASE "Status" WHEN 'Completed' THEN 3 ELSE 0 END);
                """);

            // None (0) becomes P3, low (1) P4, medium (2) P3 and high (3) P2.
            migrationBuilder.Sql("""UPDATE "Tasks" SET "Priority" = CASE "Priority" WHEN 3 THEN 2 WHEN 1 THEN 4 ELSE 3 END;""");

            migrationBuilder.AlterColumn<short>(
                name: "Priority",
                table: "Tasks",
                type: "smallint",
                nullable: false,
                defaultValue: (short)3,
                oldClrType: typeof(short),
                oldType: "smallint",
                oldDefaultValue: (short)0);

            migrationBuilder.AddColumn<int>(
                name: "KeyNumber",
                table: "Tasks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "KeyPrefix",
                table: "Tasks",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<short>(
                name: "StatusBeforeBlock",
                table: "Tasks",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatusReason",
                table: "Tasks",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeyPrefix",
                table: "Projects",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Tasks_OwnerId_Id",
                table: "Tasks",
                columns: new[] { "OwnerId", "Id" });

            migrationBuilder.CreateTable(
                name: "TaskHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Field = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    OldValue = table.Column<string>(type: "text", nullable: true),
                    NewValue = table.Column<string>(type: "text", nullable: true),
                    Move = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedProjectName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    CreatedPriority = table.Column<int>(type: "integer", nullable: true),
                    OccurredUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaskHistory_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TaskHistory_Tasks_OwnerId_TaskId",
                        columns: x => new { x.OwnerId, x.TaskId },
                        principalTable: "Tasks",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TaskKeySpaces",
                columns: table => new
                {
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Prefix = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    LastNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskKeySpaces", x => new { x.OwnerId, x.Prefix });
                    table.CheckConstraint("CK_TaskKeySpaces_LastNumber", "\"LastNumber\" >= 0");
                    table.CheckConstraint("CK_TaskKeySpaces_Prefix", "\"Prefix\" ~ '^[A-Z][A-Z0-9]{1,9}$'");
                    table.ForeignKey(
                        name: "FK_TaskKeySpaces_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Existing projects get a prefix from the first word of their name, numbered when two would be the same.
            // Existing tasks are numbered in the order they were created, per prefix. Tasks without a project use TASK.
            migrationBuilder.Sql(
                """
                UPDATE "Projects" p SET "KeyPrefix" = k.prefix
                FROM (
                    SELECT "Id", base || CASE WHEN n = 1 THEN '' ELSE n::text END AS prefix
                    FROM (
                        SELECT "Id", base, row_number() OVER (PARTITION BY "OwnerId", base ORDER BY "CreatedUtc", "Id") AS n
                        FROM (
                            SELECT "Id", "OwnerId", "CreatedUtc",
                                CASE WHEN length(word) >= 2 THEN word ELSE 'PRJ' END AS base
                            FROM (
                                SELECT "Id", "OwnerId", "CreatedUtc",
                                    left(upper(regexp_replace(split_part(btrim("Name"), ' ', 1), '[^A-Za-z]', '', 'g')), 3) AS word
                                FROM "Projects") words) bases) numbered) k
                WHERE p."Id" = k."Id";

                UPDATE "Tasks" t SET "KeyPrefix" = k.prefix, "KeyNumber" = k.n
                FROM (
                    SELECT t2."Id", coalesce(p."KeyPrefix", 'TASK') AS prefix,
                        row_number() OVER (
                            PARTITION BY t2."OwnerId", coalesce(p."KeyPrefix", 'TASK') ORDER BY t2."CreatedUtc", t2."Id") AS n
                    FROM "Tasks" t2
                    LEFT JOIN "Projects" p ON p."Id" = t2."ProjectId" AND p."OwnerId" = t2."OwnerId") k
                WHERE t."Id" = k."Id";

                INSERT INTO "TaskKeySpaces" ("OwnerId", "Prefix", "LastNumber")
                SELECT "OwnerId", "KeyPrefix", 0 FROM "Projects"
                UNION
                SELECT "OwnerId", "KeyPrefix", 0 FROM "Tasks";

                UPDATE "TaskKeySpaces" s SET "LastNumber" = coalesce(
                    (SELECT max(t."KeyNumber") FROM "Tasks" t WHERE t."OwnerId" = s."OwnerId" AND t."KeyPrefix" = s."Prefix"), 0);

                ALTER TABLE "Projects" ALTER COLUMN "KeyPrefix" DROP DEFAULT;
                ALTER TABLE "Tasks" ALTER COLUMN "KeyPrefix" DROP DEFAULT;
                ALTER TABLE "Tasks" ALTER COLUMN "KeyNumber" DROP DEFAULT;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_OwnerId_KeyPrefix_KeyNumber",
                table: "Tasks",
                columns: new[] { "OwnerId", "KeyPrefix", "KeyNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_CompletedUtc_Status",
                table: "Tasks",
                sql: "(\"Status\" = 3) = (\"CompletedUtc\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_KeyNumber",
                table: "Tasks",
                sql: "\"KeyNumber\" >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks",
                sql: "\"Priority\" BETWEEN 1 AND 5");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_Status",
                table: "Tasks",
                sql: "\"Status\" BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_StatusBeforeBlock",
                table: "Tasks",
                sql: "(\"Status\" = 2) = (\"StatusBeforeBlock\" IS NOT NULL) AND (\"StatusBeforeBlock\" IS NULL OR \"StatusBeforeBlock\" IN (0, 1))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_StatusReason",
                table: "Tasks",
                sql: "(\"Status\" IN (2, 4)) = (\"StatusReason\" IS NOT NULL) AND (\"StatusReason\" IS NULL OR char_length(btrim(\"StatusReason\")) > 0)");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerId_KeyPrefix",
                table: "Projects",
                columns: new[] { "OwnerId", "KeyPrefix" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaskHistory_OwnerId_TaskId_OccurredUtc",
                table: "TaskHistory",
                columns: new[] { "OwnerId", "TaskId", "OccurredUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_TaskKeySpaces_OwnerId_KeyPrefix",
                table: "Projects",
                columns: new[] { "OwnerId", "KeyPrefix" },
                principalTable: "TaskKeySpaces",
                principalColumns: new[] { "OwnerId", "Prefix" });

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_TaskKeySpaces_OwnerId_KeyPrefix",
                table: "Tasks",
                columns: new[] { "OwnerId", "KeyPrefix" },
                principalTable: "TaskKeySpaces",
                principalColumns: new[] { "OwnerId", "Prefix" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_TaskKeySpaces_OwnerId_KeyPrefix",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_TaskKeySpaces_OwnerId_KeyPrefix",
                table: "Tasks");

            migrationBuilder.DropTable(
                name: "TaskHistory");

            migrationBuilder.DropTable(
                name: "TaskKeySpaces");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Tasks_OwnerId_Id",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_OwnerId_KeyPrefix_KeyNumber",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_CompletedUtc_Status",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_KeyNumber",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_Status",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_StatusBeforeBlock",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_StatusReason",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerId_KeyPrefix",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "KeyNumber",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "KeyPrefix",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "StatusBeforeBlock",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "StatusReason",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "KeyPrefix",
                table: "Projects");

            // Only done maps back to completed. The other four statuses become open.
            migrationBuilder.Sql(
                """
                ALTER TABLE "Tasks" ALTER COLUMN "Status" TYPE character varying(16)
                USING (CASE "Status" WHEN 3 THEN 'Completed' ELSE 'Open' END);
                """);

            // Lossy: there is no way to tell which tasks had no priority.
            migrationBuilder.Sql("""UPDATE "Tasks" SET "Priority" = CASE WHEN "Priority" <= 2 THEN 3 WHEN "Priority" = 3 THEN 2 ELSE 1 END;""");

            migrationBuilder.AlterColumn<short>(
                name: "Priority",
                table: "Tasks",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0,
                oldClrType: typeof(short),
                oldType: "smallint",
                oldDefaultValue: (short)3);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_CompletedUtc_Status",
                table: "Tasks",
                sql: "(\"Status\" = 'Completed') = (\"CompletedUtc\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks",
                sql: "\"Priority\" BETWEEN 0 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_Status",
                table: "Tasks",
                sql: "\"Status\" IN ('Open', 'Completed')");
        }
    }
}
