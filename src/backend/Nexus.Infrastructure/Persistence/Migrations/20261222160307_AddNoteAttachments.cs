using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNoteAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NoteAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    NoteId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UnreferencedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoteAttachments", x => x.Id);
                    table.UniqueConstraint("AK_NoteAttachments_OwnerId_Id", x => new { x.OwnerId, x.Id });
                    table.CheckConstraint("CK_NoteAttachments_Kind", "\"Kind\" IN ('Image', 'File')");
                    table.CheckConstraint("CK_NoteAttachments_SizeBytes", "\"SizeBytes\" > 0");
                    table.ForeignKey(
                        name: "FK_NoteAttachments_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NoteAttachments_Notes_OwnerId_NoteId",
                        columns: x => new { x.OwnerId, x.NoteId },
                        principalTable: "Notes",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NoteAttachmentContents",
                columns: table => new
                {
                    AttachmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Data = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoteAttachmentContents", x => x.AttachmentId);
                    table.ForeignKey(
                        name: "FK_NoteAttachmentContents_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NoteAttachmentContents_NoteAttachments_OwnerId_AttachmentId",
                        columns: x => new { x.OwnerId, x.AttachmentId },
                        principalTable: "NoteAttachments",
                        principalColumns: new[] { "OwnerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NoteAttachmentContents_OwnerId_AttachmentId",
                table: "NoteAttachmentContents",
                columns: new[] { "OwnerId", "AttachmentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NoteAttachments_OwnerId_NoteId",
                table: "NoteAttachments",
                columns: new[] { "OwnerId", "NoteId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NoteAttachmentContents");

            migrationBuilder.DropTable(
                name: "NoteAttachments");
        }
    }
}
