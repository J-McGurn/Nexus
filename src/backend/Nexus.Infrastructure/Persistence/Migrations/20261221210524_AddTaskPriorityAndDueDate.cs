using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskPriorityAndDueDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DueDate",
                table: "Tasks",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "Priority",
                table: "Tasks",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_OwnerId_Status_DueDate",
                table: "Tasks",
                columns: new[] { "OwnerId", "Status", "DueDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_DueDate_Range",
                table: "Tasks",
                sql: "\"DueDate\" IS NULL OR \"DueDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks",
                sql: "\"Priority\" BETWEEN 0 AND 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_OwnerId_Status_DueDate",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_DueDate_Range",
                table: "Tasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tasks_Priority",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "Tasks");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "Tasks");
        }
    }
}
