using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskAndProjectDateIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Tasks_OwnerId_DueDate",
                table: "Tasks",
                columns: new[] { "OwnerId", "DueDate" },
                filter: "\"DueDate\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_OwnerId_TargetDate",
                table: "Projects",
                columns: new[] { "OwnerId", "TargetDate" },
                filter: "\"TargetDate\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_OwnerId_DueDate",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Projects_OwnerId_TargetDate",
                table: "Projects");
        }
    }
}
