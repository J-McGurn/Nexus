using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NoteFolders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentFolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    ProjectMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoteFolders", x => x.Id);
                    table.UniqueConstraint("AK_NoteFolders_OwnerId_Id", x => new { x.OwnerId, x.Id });
                    table.CheckConstraint("CK_NoteFolders_Name_NotBlank", "char_length(btrim(\"Name\")) > 0");
                    table.CheckConstraint("CK_NoteFolders_ParentFolderId", "\"ParentFolderId\" <> \"Id\"");
                    table.CheckConstraint("CK_NoteFolders_Position", "\"Position\" >= 0");
                    table.CheckConstraint("CK_NoteFolders_ProjectId", "(\"ProjectMode\" = 'Project') = (\"ProjectId\" IS NOT NULL)");
                    table.CheckConstraint("CK_NoteFolders_ProjectMode", "\"ProjectMode\" IN ('Inherit', 'Project', 'None')");
                    table.ForeignKey(
                        name: "FK_NoteFolders_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NoteFolders_NoteFolders_OwnerId_ParentFolderId",
                        columns: x => new { x.OwnerId, x.ParentFolderId },
                        principalTable: "NoteFolders",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NoteFolders_Projects_OwnerId_ProjectId",
                        columns: x => new { x.OwnerId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Notes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    FolderId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Content = table.Column<string>(type: "jsonb", nullable: false),
                    PlainText = table.Column<string>(type: "text", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    ProjectMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notes", x => x.Id);
                    table.UniqueConstraint("AK_Notes_OwnerId_Id", x => new { x.OwnerId, x.Id });
                    table.CheckConstraint("CK_Notes_Position", "\"Position\" >= 0");
                    table.CheckConstraint("CK_Notes_ProjectId", "(\"ProjectMode\" = 'Project') = (\"ProjectId\" IS NOT NULL)");
                    table.CheckConstraint("CK_Notes_ProjectMode", "\"ProjectMode\" IN ('Inherit', 'Project', 'None')");
                    table.CheckConstraint("CK_Notes_Title_NotBlank", "char_length(btrim(\"Title\")) > 0");
                    table.ForeignKey(
                        name: "FK_Notes_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Notes_NoteFolders_OwnerId_FolderId",
                        columns: x => new { x.OwnerId, x.FolderId },
                        principalTable: "NoteFolders",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Notes_Projects_OwnerId_ProjectId",
                        columns: x => new { x.OwnerId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NoteFolders_OwnerId_ParentFolderId_Position",
                table: "NoteFolders",
                columns: new[] { "OwnerId", "ParentFolderId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_NoteFolders_OwnerId_ProjectId",
                table: "NoteFolders",
                columns: new[] { "OwnerId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_Notes_OwnerId_FolderId_Position",
                table: "Notes",
                columns: new[] { "OwnerId", "FolderId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_Notes_OwnerId_ProjectId",
                table: "Notes",
                columns: new[] { "OwnerId", "ProjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Notes");

            migrationBuilder.DropTable(
                name: "NoteFolders");
        }
    }
}
